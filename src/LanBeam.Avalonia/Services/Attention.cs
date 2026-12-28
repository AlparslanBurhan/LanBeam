using System.Runtime.InteropServices;

namespace LanBeam.Ui.Services;

/// <summary>Gelen istek ve eşleştirme pencereleri açılırken sistem uyarı sesi (Windows).</summary>
public static class Attention
{
    public static void Play()
    {
        if (OperatingSystem.IsWindows() && !App.Session.IsDemo) MessageBeep(0x30 /* MB_ICONEXCLAMATION */);
    }

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint type);
}
