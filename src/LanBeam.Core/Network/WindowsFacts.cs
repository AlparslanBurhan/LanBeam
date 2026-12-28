using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace LanBeam.Core.Network;

/// <summary>Windows'ta yönetici yetkisi gerektirmeyen okumalarla tanı bilgisi.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsFacts
{
    private const string PolicyKey = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";

    public static SystemFacts Read()
    {
        List<string>? rules = TryRead(ReadFirewallRules);
        string exe = Environment.ProcessPath ?? "";
        return new SystemFacts
        {
            HasUsb4Controller = TryRead(HasUsb4Controller),
            PublicInterfaceIds = TryRead(PublicInterfaces) ?? [],
            FirewallAllowsPrivate = rules is null ? null : !IsFirewallOn("StandardProfile") || IsAllowed(rules, exe, "Private"),
            FirewallAllowsPublic = rules is null ? null : !IsFirewallOn("PublicProfile") || IsAllowed(rules, exe, "Public"),
            FirewallAllowsPublicCable = rules is null ? null : !IsFirewallOn("PublicProfile") || IsAllowed(rules, exe, "Public", cable: true),
        };
    }

    private static T? TryRead<T>(Func<T> read)
    {
        try { return read(); }
        catch (Exception) { return default; }
    }

    /// <summary>Çalışan bir USB4 (Windows'un kendi sürücüsü) ya da Thunderbolt (Intel sürücüsü) denetleyicisi var mı?</summary>
    private static bool? HasUsb4Controller()
    {
        using RegistryKey? services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        if (services is null) return null;
        foreach (string name in new[] { "Usb4HostRouter", "nhi", "TbtBusDrv" })
        {
            using RegistryKey? devices = services.OpenSubKey(name + @"\Enum");
            if (devices?.GetValue("Count") is int and > 0) return true;
        }
        return false;
    }

    private static List<string> ReadFirewallRules()
    {
        var rules = new List<string>();
        foreach (string path in new[] { PolicyKey + @"\FirewallRules", @"SOFTWARE\Policies\Microsoft\WindowsFirewall\FirewallRules" })
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(path);
            if (key is null) continue;
            rules.AddRange(key.GetValueNames().Select(n => key.GetValue(n) as string).OfType<string>());
        }
        return rules;
    }

    private static bool IsFirewallOn(string profile)
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey($@"{PolicyKey}\{profile}");
        // DefaultInboundAction yoksa varsayılan engellemektir (1).
        return key?.GetValue("EnableFirewall") is not 0 && key?.GetValue("DefaultInboundAction") is not 0;
    }

    /// <summary>Bu programa gelen TCP ve UDP'ye izin var mı? Engelleme kuralı izin kuralını ezer.</summary>
    /// <param name="cable">Doğrudan kablo (169.254/16) soruluyor: yalnız o aralığa açık kurallar da sayılır.</param>
    internal static bool IsAllowed(IEnumerable<string> rules, string exePath, string profile, bool cable = false)
    {
        bool tcp = false, udp = false;
        foreach (string rule in rules)
        {
            string[] fields = rule.Split('|');
            if (!fields.Contains("Active=TRUE") || !fields.Contains("Dir=In")) continue;
            string? app = Value("App=");
            if (app is null || !string.Equals(Environment.ExpandEnvironmentVariables(app), exePath, StringComparison.OrdinalIgnoreCase)) continue;
            List<string> profiles = fields.Where(f => f.StartsWith("Profile=", StringComparison.Ordinal)).ToList();
            if (profiles.Count > 0 && !profiles.Contains("Profile=" + profile)) continue; // profil yazmıyorsa hepsi

            if (!cable && Value("RA4=")?.StartsWith("169.254.", StringComparison.Ordinal) == true) continue;

            string? protocol = Value("Protocol=");
            if (fields.Contains("Action=Block")) return false;
            tcp |= protocol is null or "6";
            udp |= protocol is null or "17";

            string? Value(string name) => fields.FirstOrDefault(f => f.StartsWith(name, StringComparison.OrdinalIgnoreCase))?[name.Length..];
        }
        return tcp && udp;
    }

    /// <summary>Windows'un "Genel" saydığı ağlara bağlı arayüzlerin kimlikleri.</summary>
    private static HashSet<string> PublicInterfaces()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var manager = (INetworkListManager)Activator.CreateInstance(
            Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"), throwOnError: true)!)!;
        IEnumNetworkConnections connections = manager.GetNetworkConnections();
        while (connections.Next(1, out INetworkConnection? connection, out uint fetched) == 0 && fetched == 1)
        {
            if (connection!.GetNetwork().GetCategory() == 0)
                result.Add(connection.GetAdapterId().ToString("B"));
        }
        return result;
    }

    // netlistmgr.h; yalnız kullanılan üyeler anlamlı, ötekiler sırayı (vtable) korur.
    [ComImport, Guid("DCB00000-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkListManager
    {
        void GetNetworks();
        void GetNetwork();
        IEnumNetworkConnections GetNetworkConnections();
    }

    [ComImport, Guid("DCB00006-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IEnumNetworkConnections
    {
        void NewEnum();
        [PreserveSig] int Next(uint count, [MarshalAs(UnmanagedType.Interface)] out INetworkConnection? connection, out uint fetched);
    }

    [ComImport, Guid("DCB00005-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetworkConnection
    {
        INetwork GetNetwork();
        void IsConnectedToInternet();
        void IsConnected();
        void GetConnectivity();
        void GetConnectionId();
        Guid GetAdapterId();
    }

    [ComImport, Guid("DCB00002-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetwork
    {
        void GetName();
        void SetName();
        void GetDescription();
        void SetDescription();
        void GetNetworkId();
        void GetDomainType();
        void GetNetworkConnections();
        void GetTimeCreatedAndConnected();
        void IsConnectedToInternet();
        void IsConnected();
        void GetConnectivity();
        int GetCategory();
    }
}
