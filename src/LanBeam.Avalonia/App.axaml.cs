using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using LanBeam.Core;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
using LanBeam.Ui.Services.Windows;
using LanBeam.Ui.Session;
using LanBeam.Ui.ViewModels;
using LanBeam.Ui.Views;

namespace LanBeam.Ui;

public partial class App : Application
{
    private TrayIcon? _tray;
    private MainWindow? _mainWindow;

    public static App Instance => (App)Current!;
    public static ILanSession Session { get; private set; } = null!;
    public static LanBeamNode Node => Session.Node;
    public static MainViewModel MainVm { get; private set; } = null!;
    public static string ExePath => Environment.ProcessPath!;

    /// <summary>Bu cihazın avatarı ayarlardan değişti.</summary>
    public static event Action? AvatarChanged;
    public static void RaiseAvatarChanged() => AvatarChanged?.Invoke();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <summary>Oturumu ve ana modeli kurar; görüntü üretici de bunu çağırır.</summary>
    public static void Attach(ILanSession session)
    {
        Session = session;
        Loc.Apply(Loc.Resolve(session.Node.Settings.Current.Language));
        Look.Attach(session is DemoSession demo ? demo.Look : UiSettings.Load(session.Node.Settings.DataDirectory));
        MainVm = new MainViewModel(session, new AvatarCacheService(session.Node));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted();
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;

        // Pencere kapatılınca uygulama kapanmasın; tray'de dinlemeye devam.
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        StartUp(desktop, Program.Options);
    }

    private async void StartUp(IClassicDesktopStyleApplicationLifetime desktop, LaunchOptions options)
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = true;
            _ = MessageWindow.ShowAsync("LanBeam", Loc.Format("Str_UnexpectedErrorFormat", e.Exception.Message));
        };

        try
        {
            Attach(options.Demo is { } scenario
                ? new DemoSession(scenario, options.Language)
                : new CoreSession(new LanBeamNode(options.DataDir)));
        }
        catch (Exception ex)
        {
            // Ayar/kimlik dosyası okunamıyor: penceresiz ve simgesiz, yeniden açılamayan bir süreç kalmasın.
            Loc.Apply(Loc.Resolve(null));
            await MessageWindow.ShowAsync("LanBeam", Loc.Format("Str_UnexpectedErrorFormat", ex.Message));
            desktop.Shutdown();
            return;
        }

        Session.PairingStarted += prompt => Dispatcher.UIThread.Post(() => new PairingPinWindow(prompt).Show());
        Session.OfferReceived += offer => Dispatcher.UIThread.Post(() => new IncomingOfferWindow(offer).Show());
        desktop.Exit += (_, _) => Session.Dispose();

        if (OperatingSystem.IsWindows() && Program.Instance is SingleInstance instance)
        {
            instance.SendRequested += paths => Dispatcher.UIThread.Post(() =>
            {
                if (paths.Length > 0) OpenSendPicker(paths);
                else ShowMainWindow(); // yolsuz istek = "beni öne getir"
            });
            instance.StartServer();
        }

        string? portError = null;
        try { Session.Start(); }
        catch (SocketException ex) { portError = ex.Message; }

        CreateTray();
        Loc.LanguageChanged += CreateTray;

        // Sağ tık "gönder" ile ya da --tray (otomatik başlatma) ile açıldıysa ana pencere gösterilmez.
        // Port açılamadıysa gösterilir: port Ayarlar'dan değiştirilebilsin.
        if (portError is not null || !(options.Tray || options.SendPaths.Length > 0))
            ShowMainWindow();
        if (options.SendPaths.Length > 0) OpenSendPicker(options.SendPaths);
        if (portError is not null)
            await MessageWindow.ShowAsync(Loc.Get("Str_PortInUseTitle"), Loc.Format("Str_PortInUseFormat",
                Node.Settings.Current.TcpPort, Node.Settings.Current.UdpPort, portError));

        // --datadir deneme kopyasıdır: kurulu uygulamanın kayıt defteri girdilerine dokunmaz.
        if (OperatingSystem.IsWindows() && options.Demo is null && options.DataDir is null)
        {
            HealContextMenuIfMoved();
            await AskFirewallOnFirstRunAsync();
        }
    }

    private void CreateTray()
    {
        var open = new NativeMenuItem(Loc.Get("Str_OpenLanBeam"));
        open.Click += (_, _) => ShowMainWindow();
        var exit = new NativeMenuItem(Loc.Get("Str_Exit"));
        exit.Click += (_, _) => ExitApp();
        var menu = new NativeMenu { Items = { open, new NativeMenuItemSeparator(), exit } };

        if (_tray is null)
        {
            _tray = new TrayIcon { Icon = LoadIcon() };
            _tray.Clicked += (_, _) => ShowMainWindow();
            TrayIcon.SetIcons(this, [_tray]);
        }
        _tray.ToolTipText = Loc.Get("Str_TrayTooltip");
        _tray.Menu = menu;
    }

    public static WindowIcon LoadIcon()
    {
        // Derleme adı Windows'ta LanBeam.App, macOS'ta LanBeam: adres derlemeden alınır.
        string file = OperatingSystem.IsWindows() ? "lanbeam.ico" : "lanbeam.png";
        using Stream s = AssetLoader.Open(new Uri($"avares://{typeof(App).Assembly.GetName().Name}/Assets/{file}"));
        return new WindowIcon(s);
    }

    public void ShowMainWindow(Section? section = null)
    {
        _mainWindow ??= new MainWindow();
        if (section is { } s) _mainWindow.Show(s);
        if (!_mainWindow.IsVisible) _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized) _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    private static void OpenSendPicker(string[] paths)
    {
        string[] existing = [.. paths.Where(p => File.Exists(p) || Directory.Exists(p))];
        if (existing.Length > 0) new SendPickerWindow(existing).Show();
    }

    public void ExitApp()
    {
        _tray?.Dispose();
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }

    /// <summary>Sağ tık menüsü kayıtlıysa ve exe taşınmışsa kaydı bugünkü konuma göre onarır.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void HealContextMenuIfMoved()
    {
        try
        {
            if (ExplorerIntegration.IsInstalled() &&
                !string.Equals(ExplorerIntegration.GetRegisteredExePath(), ExePath, StringComparison.OrdinalIgnoreCase))
                ExplorerIntegration.Install(ExePath); // aynı anahtarların üzerine yazar
        }
        catch (Exception) { }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task AskFirewallOnFirstRunAsync()
    {
        var settings = Node.Settings;
        if (settings.Current.FirewallConfigured || settings.Current.FirewallPromptShown) return;
        settings.Current.FirewallPromptShown = true;
        settings.Save();

        if (await MessageWindow.ShowAsync(Loc.Get("Str_FirewallTitle"), Loc.Get("Str_FirewallPrompt"),
                Loc.Get("Str_FirewallAdd"), Loc.Get("Str_NotNow")))
            await DiagnosticFixes.AddFirewallRuleAsync();
    }
}
