using System.Runtime.InteropServices;

namespace LanBeam.Ui.Services;

/// <summary>İşletim sistemindeki "hareketi azalt" tercihi (Windows: animasyon efektleri kapalı).</summary>
public static class SystemMotion
{
    public static bool IsReduced { get; private set; } = Read();

    /// <summary>Tercih uygulama açıkken değişebilir; pencere öne gelince yeniden okunur.</summary>
    public static void Refresh() => IsReduced = Read();

    private static bool Read()
    {
        try
        {
            if (OperatingSystem.IsWindows())
                return SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, out int enabled, 0) && enabled == 0;
            if (OperatingSystem.IsMacOS())
            {
                IntPtr workspace = Send(objc_getClass("NSWorkspace"), sel_registerName("sharedWorkspace"));
                return SendBool(workspace, sel_registerName("accessibilityDisplayShouldReduceMotion")) != 0;
            }
        }
        catch (Exception) { } // tercih okunamıyorsa varsayılan: hareket açık
        return false;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint param, out int value, uint flags);

    private const string ObjC = "/usr/lib/libobjc.dylib";
    [DllImport(ObjC)] private static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] private static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern IntPtr Send(IntPtr receiver, IntPtr selector);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern byte SendBool(IntPtr receiver, IntPtr selector);
}
