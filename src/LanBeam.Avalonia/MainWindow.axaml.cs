using Avalonia.Controls;
using Avalonia.Input;
using LanBeam.Ui.Services;
using LanBeam.Ui.Session;

namespace LanBeam.Ui;

public enum Section { Devices, Transfers, Links, Settings }

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Icon = App.LoadIcon();
        DataContext = App.MainVm;
        // macOS'ta kapat/küçült düğmeleri solda, adın olduğu yerde durur.
        if (OperatingSystem.IsMacOS()) Wordmark.Margin = new Avalonia.Thickness(84, 0, 18, 0);

        TitleBar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2)
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else
                BeginMoveDrag(e);
        };
        Activated += (_, _) => SystemMotion.Refresh();
        NavList.SelectedIndex = 0;
        if (App.Session is DemoSession { Instant: false } demo) BuildDemoBar(demo);
    }

    private void Nav_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DevicesSection is null || NavList.SelectedIndex < 0) return;
        var section = (Section)NavList.SelectedIndex;
        DevicesSection.IsVisible = section == Section.Devices;
        TransfersSection.IsVisible = section == Section.Transfers;
        LinksSection.IsVisible = section == Section.Links;
        SettingsSection.IsVisible = section == Section.Settings;
        if (section == Section.Links) _ = App.MainVm.Links.CheckAsync();
    }

    public void Show(Section section) => NavList.SelectedIndex = (int)section;

    private void BuildDemoBar(DemoSession demo)
    {
        DemoBar.IsVisible = true;
        void Add(string text, Action action)
        {
            var button = new Button { Content = text, FontSize = 11, Padding = new Avalonia.Thickness(8, 3) };
            button.Click += (_, _) => action();
            DemoBar.Children.Add(button);
        }
        foreach (string scenario in DemoSession.Scenarios) Add(scenario, () => demo.Show(scenario));
        Add("offer", demo.RaiseOffer);
        Add("pin", demo.RaisePairing);
        Add("pin?", () => _ = new UiSendInteraction().RequestPinAsync("Studio", 2, default));
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // Cmd+Q ya da oturum kapatma: iptal edilirse uygulama kapanmaz ve sistem yeniden başlatmayı durdurur.
        if (e.CloseReason is not (WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown))
        {
            // Kapatma = tray'e in (ayarlıysa); dosya alabilmek için arka planda çalışmaya devam.
            if (App.Node.Settings.Current.MinimizeToTray)
            {
                e.Cancel = true;
                Hide();
            }
            else App.Instance.ExitApp();
        }
        base.OnClosing(e);
    }
}
