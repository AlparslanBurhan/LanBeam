using System.Runtime.Versioning;
using System.Diagnostics;

namespace LanBeam.Ui.Services.Windows;

/// <summary>
/// Windows Güvenlik Duvarı'na gelen bağlantı kuralı ekler (UAC istemiyle yükseltilmiş netsh).
/// Kural programa bağlıdır: yalnızca LanBeam.exe'nin dinlediği portlara izin verir.
/// </summary>
[SupportedOSPlatform("windows")]
public static class FirewallHelper
{
    private const string RuleName = "LanBeam";

    /// <summary>Kuralı (yeniden) oluşturur. Kullanıcı UAC istemini reddederse false döner.</summary>
    public static bool EnsureRule(string exePath)
    {
        // Yol doğrulaması: yalnızca gerçek, mevcut bir .exe; tırnak/komut ayracı içeren yolu reddet
        // (komut satırı enjeksiyonuna karşı emniyet — yol saldırgan kontrolünde olmasa da).
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath) ||
            exePath.IndexOfAny(['"', '&', '|', '<', '>', '^', '%']) >= 0)
        {
            return false;
        }

        // Yükseltilen programlar tam yoluyla çağrılır: çalışma klasöründeki aynı adlı bir dosya çalışmasın.
        string netsh = $"\"{Path.Combine(Environment.SystemDirectory, "netsh.exe")}\" advfirewall firewall";
        string add = $"{netsh} add rule name=\"{RuleName}\" dir=in action=allow program=\"{exePath}\"";
        // Windows, USB4 kablosunu her takılışta "Genel" ağ sayar. Orada yalnız doğrudan kablonun adres
        // aralığına izin verilir; modemli "Genel" ağlar (kafe, otel) kapalı kalır.
        const string cable = "profile=public remoteip=169.254.0.0/16";
        string script =
            $"{netsh} delete rule name=\"{RuleName}\" >nul & " +
            $"{add} protocol=TCP profile=private,domain >nul && " +
            $"{add} protocol=UDP profile=private,domain >nul && " +
            $"{add} protocol=TCP {cable} >nul && " +
            $"{add} protocol=UDP {cable} >nul";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                Arguments = $"/d /s /c \"{script}\"",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using Process? p = Process.Start(psi);
            p?.WaitForExit(15000);
            return p?.ExitCode == 0;
        }
        catch (Exception)
        {
            return false; // kullanıcı UAC'yi reddetti ya da başlatılamadı
        }
    }
}
