using Avalonia;
using LanBeam.Ui.Services.Windows;
using LanBeam.Ui.Session;

namespace LanBeam.Ui;

/// <summary>Komut satırı: --datadir, --send (tekrarlanabilir), --tray, --demo [senaryo], --lang.</summary>
public sealed record LaunchOptions(string? DataDir, string[] SendPaths, bool Tray, string? Demo, string? Language)
{
    public static LaunchOptions Parse(string[] args)
    {
        string? dataDir = null, demo = null, language = null;
        var send = new List<string>();
        bool tray = false;
        for (int i = 0; i < args.Length; i++)
        {
            bool hasValue = i + 1 < args.Length;
            switch (args[i])
            {
                case "--datadir" when hasValue: dataDir = args[++i]; break;
                case "--send" when hasValue:
                    // Göreli yol, iletildiği çalışan kopyanın klasöründe aranmasın.
                    if (args[++i].Length > 0) send.Add(Path.GetFullPath(args[i]));
                    break;
                case "--tray": tray = true; break;
                case "--lang" when hasValue: language = args[++i]; break;
                case "--demo":
                    demo = hasValue && !args[i + 1].StartsWith("--") ? args[++i] : DemoSession.Scenarios[0];
                    break;
            }
        }
        return new LaunchOptions(dataDir, [.. send], tray, demo, language);
    }
}

internal static class Program
{
    internal static LaunchOptions Options { get; private set; } = LaunchOptions.Parse([]);
    internal static IDisposable? Instance { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        Options = LaunchOptions.Parse(args);
        if (OperatingSystem.IsWindows() && Options.Demo is null)
        {
            string dataDir = Options.DataDir ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LanBeam");
            var instance = new SingleInstance(dataDir);
            if (!instance.IsFirstInstance)
            {
                // İkinci kopya: yolları çalışan örneğe ilet. Yol yoksa bile ilet ki
                // çalışan örnek penceresini öne getirsin (kısayola tekrar tıklama davranışı).
                instance.ForwardToRunningInstance(Options.SendPaths);
                instance.Dispose();
                return;
            }
            Instance = instance;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        Instance?.Dispose();
    }

    // Görsel tasarımcı da bunu kullanır; kaldırma.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
