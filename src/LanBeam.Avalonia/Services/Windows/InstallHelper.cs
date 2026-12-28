using System.Runtime.Versioning;
using System.Runtime.InteropServices;

namespace LanBeam.Ui.Services.Windows;

/// <summary>
/// "Kur" adımı: uygulamayı %LOCALAPPDATA%\LanBeam altına sabit bir konuma kopyalar,
/// masaüstü kısayolu oluşturur ve sağ tık menüsü + otomatik başlatmayı bu sabit konuma
/// yönlendirir. Böylece exe elle taşınsa bile kısayol/menü bozulmaz.
/// </summary>
[SupportedOSPlatform("windows")]
public static class InstallHelper
{
    public static string InstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LanBeam");

    public static string InstalledExePath => Path.Combine(InstallDir, "LanBeam.App.exe");

    public static string DesktopShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "LanBeam.lnk");

    /// <summary>Uygulama sabit kurulum konumundan mı çalışıyor?</summary>
    public static bool IsRunningFromInstallDir() =>
        string.Equals(Environment.ProcessPath, InstalledExePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Tam kurulum: kopyala + kısayol + sağ tık menüsü + (etkinse) otomatik başlatma → sabit konum.
    /// Kurulan exe yolunu döndürür.
    /// </summary>
    public static string Install(bool contextMenuEnabled, bool autoStartEnabled)
    {
        Directory.CreateDirectory(InstallDir);

        string current = Environment.ProcessPath
            ?? throw new InvalidOperationException("Çalışan exe yolu belirlenemedi.");

        // Zaten kurulum konumundan çalışmıyorsak kopyala (çalışan exe okunabilir → kopyalanabilir).
        if (!IsRunningFromInstallDir())
            File.Copy(current, InstalledExePath, overwrite: true);

        CreateShortcut(DesktopShortcutPath, InstalledExePath, InstallDir, "LanBeam — LAN dosya transferi");

        // Menü/otostart kayıtlıysa sabit konuma yeniden yönlendir.
        if (contextMenuEnabled)
            ExplorerIntegration.Install(InstalledExePath);
        if (autoStartEnabled)
            AutoStartHelper.SetEnabled(true, InstalledExePath);

        return InstalledExePath;
    }

    /// <summary>
    /// Bu exe'yi gösteren masaüstü ve görev çubuğu kısayollarını yeniden kaydeder. Yalnız bildirim göndermek
    /// yetmez: Windows simgeyi kısayol dosyası değişince yeniden okur.
    /// </summary>
    public static void RefreshShortcutIcons(string exePath)
    {
        string pinned = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
        object? shell = null;
        try
        {
            if (Type.GetTypeFromProgID("WScript.Shell") is not { } type) return;
            dynamic links = shell = Activator.CreateInstance(type)!;
            foreach (string folder in new[] { pinned, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) })
            {
                if (!Directory.Exists(folder)) continue;
                foreach (string path in Directory.GetFiles(folder, "*.lnk"))
                {
                    try
                    {
                        dynamic link = links.CreateShortcut(path);
                        if (!string.Equals((string)link.TargetPath, exePath, StringComparison.OrdinalIgnoreCase)) continue;
                        link.Save();
                        SHChangeNotify(0x2000 /* SHCNE_UPDATEITEM */, 0x0005 /* SHCNF_PATHW */, path, 0);
                    }
                    catch (Exception) { } // okunamayan ya da salt okunur kısayol: yalnız simgesi eski kalır
                }
            }
        }
        catch (Exception) { }
        finally
        {
            if (shell is not null) Marshal.FinalReleaseComObject(shell);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, string item1, nint item2);

    /// <summary>WScript.Shell COM üzerinden .lnk kısayolu oluşturur (ek bağımlılık gerektirmez).</summary>
    private static void CreateShortcut(string shortcutPath, string target, string workingDir, string description)
    {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
            throw new InvalidOperationException("Kısayol oluşturma bileşeni bulunamadı.");

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null)
            throw new InvalidOperationException("Kısayol oluşturulamadı.");

        try
        {
            dynamic link = shell.CreateShortcut(shortcutPath);
            link.TargetPath = target;
            link.WorkingDirectory = workingDir;
            link.Description = description;
            link.IconLocation = target + ",0";
            link.Save();
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
    }
}
