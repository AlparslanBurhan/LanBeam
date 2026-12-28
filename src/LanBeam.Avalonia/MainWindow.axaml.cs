using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LanBeam.Ui.Scene;
using LanBeam.Ui.Services;
using LanBeam.Ui.Session;

namespace LanBeam.Ui;

public enum Section { Send, Transfers, Links, Settings }

public partial class MainWindow : Window
{
    private Section _section = Section.Send;

    public MainWindow()
    {
        InitializeComponent();
        Icon = App.LoadIcon();
        DataContext = App.MainVm;
        // Sistem düğmeleri Windows'ta sağda (menünün yanında), macOS'ta solda (adın yerinde) durur.
        if (OperatingSystem.IsMacOS()) Wordmark.Margin = new Thickness(84, 0, 18, 0);
        NavList.Margin = new Thickness(0, 0, OperatingSystem.IsWindows() ? 148 : 11, 0);

        TitleBar.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2)
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            else
                BeginMoveDrag(e);
        };

        Stage.Attach(Scene);
        Scene.Frame += OnFrame;
        Look.Changed += ApplyLook;
        ApplyLook();
        Activated += (_, _) => Look.Apply();
        Opened += (_, _) =>
        {
            // Küçült/kapat düğmeleri pencerenin stil ağacında değil: üst çubuğun değişen rengine elle bağlanır.
            if (this.GetVisualDescendants().OfType<CaptionButtons>().FirstOrDefault() is { } buttons)
                buttons.Foreground = (IBrush)Resources["HeaderInk"]!;
        };
        NavList.SelectedIndex = 0;
        if (App.Session is DemoSession { Instant: false } demo) BuildDemoBar(demo);
    }

    private void ApplyLook()
    {
        Scene.Palette = Look.Palette;
        Scene.Update((timeline, now) => timeline.SetCalm(!Look.IsMotionOn, now));
    }

    private void OnFrame(double t)
    {
        double page = Scene.Timeline.PageOpacity[t];
        Pages.IsVisible = page > 0;
        Pages.Opacity = page;

        // Kara, üst çubuğun altına kamera yolun üçte ikisini inince gelir.
        double land = Math.Clamp((Scene.Timeline.Tilt[t] - 0.62) / 0.15, 0, 1);
        SetHeader("HeaderInk", Scene.Palette.Ink, ScenePalette.Dusk.Ink, land);
        SetHeader("HeaderDim", Scene.Palette.InkDim, ScenePalette.Dusk.InkDim, land);
    }

    private void SetHeader(string key, Color sky, Color ground, double land)
    {
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * land);
        ((SolidColorBrush)Resources[key]!).Color = Color.FromRgb(Mix(sky.R, ground.R), Mix(sky.G, ground.G), Mix(sky.B, ground.B));
    }

    private void Nav_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        var next = (Section)NavList.SelectedIndex;
        if (NavList.SelectedIndex < 0 || next == _section) return;
        bool wasPage = _section != Section.Send;
        _section = next;
        if (next != Section.Send)
        {
            TransfersSection.IsVisible = next == Section.Transfers;
            LinksSection.IsVisible = next == Section.Links;
            SettingsSection.IsVisible = next == Section.Settings;
        }
        Pages.IsHitTestVisible = next != Section.Send;
        Scene.Update((timeline, now) => timeline.GoToPage(next != Section.Send, wasPage, now));
    }

    public void Show(Section section) => NavList.SelectedIndex = (int)section;

    private void BuildDemoBar(DemoSession demo)
    {
        DemoBar.IsVisible = true;
        void Add(string text, Action action)
        {
            var button = new Button { Content = text, Classes = { "bare" }, FontSize = 11, MinHeight = 24, MinWidth = 0, Padding = new Thickness(7, 2), Background = Brushes.Black, Opacity = 0.65 };
            button.Click += (_, _) => action();
            DemoBar.Children.Add(button);
        }
        foreach (string scenario in DemoSession.Scenarios) Add(scenario, () => { Show(Section.Send); demo.Show(scenario); });
        Add("offer", demo.RaiseOffer);
        Add("pin", demo.RaisePairing);
        Add("pin?", () => _ = new UiSendInteraction().RequestPinAsync("Studio", 2, default));

        // Kare sayısı pencere adında (görev çubuğu): ölçüm kendisi kare çizdirmesin.
        int last = SceneView.FrameCount;
        DispatcherTimer.Run(() =>
        {
            Title = $"LanBeam demo, {SceneView.FrameCount - last} kare/sn";
            last = SceneView.FrameCount;
            return true;
        }, TimeSpan.FromSeconds(1));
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
