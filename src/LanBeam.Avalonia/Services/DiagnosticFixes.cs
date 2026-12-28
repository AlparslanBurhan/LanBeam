using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using LanBeam.Core.Network;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services.Windows;
using LanBeam.Ui.Views;

namespace LanBeam.Ui.Services;

/// <summary>Sorun gider bölümündeki düzeltme düğmeleri. Tanı yalnız okur; değişikliği kullanıcı buradan başlatır.</summary>
public static class DiagnosticFixes
{
    public static async Task ApplyAsync(DiagnosticItem item)
    {
        if (App.Session.IsDemo)
        {
            await MessageWindow.ShowAsync(Loc.Get($"Str_Fix_{item.Fix}"), Loc.Get("Str_DemoOnly"));
            return;
        }

        bool ok = true;
        switch (item.Fix)
        {
            case DiagnosticFix.OpenNetworkSettings:
                ok = Open(OperatingSystem.IsMacOS()
                    ? "x-apple.systempreferences:com.apple.Network-Settings.extension" : "ms-settings:network-status");
                break;
            case DiagnosticFix.OpenPrivacySettings:
                ok = Open(OperatingSystem.IsMacOS()
                    ? "x-apple.systempreferences:com.apple.settings.PrivacySecurity.extension" : "ms-settings:privacy");
                break;
            case DiagnosticFix.SetNetworkPrivate when OperatingSystem.IsWindows():
                ok = await SetPrivateAsync(item.InterfaceId);
                break;
            case DiagnosticFix.AddFirewallRule when OperatingSystem.IsWindows():
                ok = await AddFirewallRuleAsync();
                break;
            case DiagnosticFix.FixCableAddress when OperatingSystem.IsMacOS():
                ok = await FixCableAddressAsync(item.InterfaceId);
                break;
        }

        if (!ok) await MessageWindow.ShowAsync(Loc.Get($"Str_Fix_{item.Fix}"), Loc.Get("Str_FixFailed"));
        await App.MainVm.Links.CheckAsync();
    }

    [SupportedOSPlatform("windows")]
    public static async Task<bool> AddFirewallRuleAsync()
    {
        bool ok = await Task.Run(() => FirewallHelper.EnsureRule(App.ExePath));
        if (ok)
        {
            App.Node.Settings.Current.FirewallConfigured = true;
            App.Node.Settings.Save();
        }
        return ok;
    }

    private static bool Open(string uri)
    {
        try
        {
            using Process? p = OperatingSystem.IsMacOS()
                ? Process.Start("/usr/bin/open", [uri])
                : Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Kablonun şu anki kendi seçtiği adresini kalıcı yapar; macOS sonraki takılışlarda adres dağıtılmasını beklemez.</summary>
    private static Task<bool> FixCableAddressAsync(string? interfaceId) => Task.Run(() =>
    {
        if (App.Session.Links.FirstOrDefault(l => l.InterfaceId == interfaceId && l.Kind == LinkKind.Usb4) is not { } link ||
            !link.Address.StartsWith("169.254.", StringComparison.Ordinal)) return false; // kablo bu arada çıktı
        try
        {
            using Process? p = Process.Start("/usr/sbin/networksetup", ["-setmanual", link.Name, link.Address, "255.255.0.0"]);
            return p is not null && p.WaitForExit(20000) && p.ExitCode == 0;
        }
        catch (Exception)
        {
            return false;
        }
    });

    /// <summary>Tek bir ağı "Özel" yapar (UAC ister). Yükseltilmiş komuta yalnız sayısal arayüz sırası girer.</summary>
    [SupportedOSPlatform("windows")]
    private static Task<bool> SetPrivateAsync(string? interfaceId) => Task.Run(() =>
    {
        try
        {
            NetworkInterface? nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.Id == interfaceId);
            if (nic?.GetIPProperties().GetIPv4Properties()?.Index is not { } index) return false;
            using Process? p = Process.Start(new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments = "-NoProfile -NonInteractive -Command \"$ErrorActionPreference='Stop'; " +
                            $"Set-NetConnectionProfile -InterfaceIndex {index} -NetworkCategory Private\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            return p is not null && p.WaitForExit(20000) && p.ExitCode == 0;
        }
        catch (Exception)
        {
            return false; // kullanıcı UAC'yi reddetti ya da ağ bu arada gitti
        }
    });
}
