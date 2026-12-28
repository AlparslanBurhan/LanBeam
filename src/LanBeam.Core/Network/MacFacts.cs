using System.Globalization;
using System.Text.RegularExpressions;

namespace LanBeam.Core.Network;

/// <summary>macOS'un salt okunur araçlarından tanı bilgisi.</summary>
internal static class MacFacts
{
    /// <param name="cable">USB4 ağının macOS'taki adı; kablo takılı değilse null.</param>
    public static async Task<SystemFacts> ReadAsync(string? cable)
    {
        Task<string?> address = cable is null ? Task.FromResult<string?>(null) : RunAsync("/usr/sbin/networksetup", "-getinfo", cable);
        Task<string?> port = RunAsync("/usr/sbin/ioreg", "-r", "-c", "IOPortTransportStateCIO", "-w0");
        Task<string?> bus = RunAsync("/usr/sbin/system_profiler", "SPThunderboltDataType");
        Task<string?> firewall = RunAsync("/usr/libexec/ApplicationFirewall/socketfilterfw", "--getglobalstate");
        Task<string?> blocked = RunAsync("/usr/libexec/ApplicationFirewall/socketfilterfw", "--getappblocked", Environment.ProcessPath ?? "");
        await Task.WhenAll(port, bus, firewall, blocked, address).ConfigureAwait(false);

        return new SystemFacts
        {
            Usb4Unauthorized = port.Result is { } p && IsUnauthorized(p),
            HasUsb4Controller = bus.Result is { } b ? HasController(b) : null,
            Usb4WaitsForAddress = address.Result?.StartsWith("DHCP Configuration", StringComparison.Ordinal) == true,
            Usb4LinkSpeed = bus.Result is { } s ? NegotiatedSpeed(s) : 0,
            FirewallAllowsPrivate = AllowsIncoming(firewall.Result, blocked.Result),
        };
    }

    private static Task<string?> RunAsync(string file, params string[] arguments) =>
        Task.Run(() => CommandRunner.TryRun(file, arguments, TimeSpan.FromSeconds(4)));

    /// <summary>Aksesuar güvenliği hattı kapalı tutuyor mu? Birden çok bağlantı noktasından biri yeter.</summary>
    internal static bool IsUnauthorized(string ioreg) =>
        ioreg.Split("+-o ").Any(node =>
            Regex.IsMatch(node, "\"AuthorizationStatusDescription\"\\s*=\\s*\"Unauthorized\"") &&
            Regex.IsMatch(node, "\"TRM_TransportRestricted\"\\s*=\\s*Yes"));

    /// <returns>null: çıktı tanınmadı.</returns>
    internal static bool? HasController(string profiler) =>
        profiler.Contains(" Bus", StringComparison.Ordinal) ? true
        : profiler.Contains("No hardware was found", StringComparison.OrdinalIgnoreCase) ? false : null;

    /// <summary>Kablo takılı bağlantı noktasının hızı; boş olan "Up to 40 Gb/s" yazar ve sayılmaz.</summary>
    internal static long NegotiatedSpeed(string profiler)
    {
        Match m = Regex.Match(profiler, @"Status: Device connected.*?Speed: (?<up>Up to )?(?<gb>\d+) Gb/s", RegexOptions.Singleline);
        return m.Success && !m.Groups["up"].Success
            ? long.Parse(m.Groups["gb"].Value, CultureInfo.InvariantCulture) * 1_000_000_000 : 0;
    }

    /// <summary>Yalnız açıkça engellenen uygulama "engelli" sayılır; listede yoksa macOS ilk bağlantıda sorar.</summary>
    internal static bool? AllowsIncoming(string? globalState, string? appState)
    {
        if (globalState is null) return null;
        if (globalState.Contains("disabled", StringComparison.OrdinalIgnoreCase)) return true;
        return appState is not null && Regex.IsMatch(appState, @"\b(is|are) blocked", RegexOptions.IgnoreCase) ? false : null;
    }
}
