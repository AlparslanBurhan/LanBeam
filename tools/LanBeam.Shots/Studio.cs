using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LanBeam.Ui;
using LanBeam.Ui.Controls;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Scene;
using LanBeam.Ui.Services;
using LanBeam.Ui.Session;

namespace LanBeam.Shots;

/// <summary>Demo verisiyle pencere açar, görüntü yazar, metinlerin sığdığını ve okunduğunu ölçer.</summary>
internal sealed class Studio(string folder, string? filter)
{
    public string Folder { get; } = Directory.CreateDirectory(folder).FullName;
    public int Problems { get; private set; }
    public bool Skips(string name) => filter is not null && !name.Contains(filter);

    public void Report(string message)
    {
        Problems++;
        Console.WriteLine("SORUN " + message);
    }

    public static DemoSession Attach(string scenario, string language, bool day, bool motion = true)
    {
        SceneView.FixedTime = 0;
        ForgetLastWindow();
        var demo = new DemoSession(scenario, language) { Instant = true };
        demo.Look.Theme = day ? ThemeMode.Day : ThemeMode.Dusk;
        demo.Look.Motion = motion ? MotionMode.On : MotionMode.Off;
        App.Attach(demo);
        return demo;
    }

    /// <summary>
    /// Uygulamada tek pencere vardır ve uygulamayla yaşar; burada yüzlercesi açılır. Kapananlar statik olaylara
    /// abone kalırsa her yeni pencere hepsini birden günceller.
    /// </summary>
    private static void ForgetLastWindow()
    {
        foreach ((Type type, string name) in new[] { (typeof(Look), nameof(Look.Changed)), (typeof(Loc), nameof(Loc.LanguageChanged)) })
            type.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, null);
    }

    public Take Open(string scenario, string language, bool day, Size size, bool motion = true)
    {
        DemoSession demo = Attach(scenario, language, day, motion);
        var window = new MainWindow { Width = size.Width, Height = size.Height };
        window.Show();
        demo.Start();
        Settle();
        return new Take(this, demo, window);
    }

    public void Dialog(string name, string language, bool day, Func<Window> create)
    {
        using DemoSession demo = Attach("devices", language, day);
        demo.Start();
        Window window = create();
        window.Show();
        Settle();
        Save(window, name, check: true);
        window.Hide();
    }

    public static void Settle()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    public void Save(Window window, string name, bool check)
    {
        using (WriteableBitmap? frame = window.CaptureRenderedFrame()) frame?.Save(Path.Combine(Folder, name + ".png"));
        if (!check) return;
        CheckClipping(window, name);
        CheckContrast(window, name);
    }

    /// <summary>Cihaz listesi açıkken altında kalan metinler ölçülmez.</summary>
    private static IEnumerable<TextBlock> Texts(Window window) => (window is MainWindow { Stage.ListLayer: { IsVisible: true } list } ? list : (Visual)window).GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0 && (!string.IsNullOrEmpty(t.Text) || t.Inlines?.Count > 0));

    /// <summary>Metin kendi alanından büyükse ya da pencere dışına taşıyorsa bildirir; bilerek kırpılanlar hariç.</summary>
    private void CheckClipping(Window window, string name)
    {
        foreach (TextBlock text in Texts(window))
        {
            bool cut = text.TextLayout.Height > text.Bounds.Height + 1 ||
                       (text.TextTrimming == TextTrimming.None && text.TextLayout.WidthIncludingTrailingWhitespace > text.Bounds.Width + 6);
            Point? at = text.TranslatePoint(default, window);
            bool scrolls = text.FindAncestorOfType<ScrollViewer>() is not null;
            bool outside = at is { } p && (p.X < -1 || p.X + text.Bounds.Width > window.Bounds.Width + 1 ||
                                           (!scrolls && (p.Y < 0 || p.Y + text.Bounds.Height > window.Bounds.Height + 1)));
            if (cut || outside) Report($"taşma {name}: \"{Content(text)}\" {text.Bounds} yer {at}");
        }
    }

    private static string Content(TextBlock t) => string.IsNullOrEmpty(t.Text) ? t.Inlines?.Text ?? "" : t.Text;

    /// <summary>
    /// Metni gizleyip arkasındaki gerçek pikselleri okur; alanın en kötü yüzde beşinde bile 4,5 (AA) aranır.
    /// </summary>
    private void CheckContrast(Window window, string name)
    {
        TextBlock[] texts = [.. Texts(window)];
        double[] opacity = [.. texts.Select(t => t.Opacity)];
        using WriteableBitmap? full = window.CaptureRenderedFrame();
        IBrush?[] inks = [.. texts.Select(t => t.Foreground)];
        // Konturlu metinde kontur kalır: harfe değen zemin odur.
        foreach (TextBlock t in texts)
            if (t is OutlinedText) t.Foreground = Brushes.Transparent;
            else t.Opacity = 0;
        Settle();
        using WriteableBitmap? frame = window.CaptureRenderedFrame();
        for (int i = 0; i < texts.Length; i++) (texts[i].Opacity, texts[i].Foreground) = (opacity[i], inks[i]);
        Settle();
        if (frame is null || full is null) return;

        using ILockedFramebuffer pixels = frame.Lock(), written = full.Lock();
        foreach (TextBlock text in texts)
        {
            if (text.Foreground is not ISolidColorBrush ink || text.TranslatePoint(default, window) is not { } at) continue;
            // Kaydırılan sayfada görünmeyen satırlar ölçülmez.
            if (text.FindAncestorOfType<ScrollViewer>() is { } scroll && scroll.TranslatePoint(default, window) is { } top &&
                (at.Y < top.Y || at.Y + text.Bounds.Height > top.Y + scroll.Bounds.Height)) continue;
            double ratio = Worst(pixels, text is OutlinedText ? written : null, new Rect(at, text.Bounds.Size), ink.Color);
            if (ratio < 4.5 && text.IsEffectivelyEnabled) Report($"karşıtlık {name}: \"{Content(text)}\" {ratio:0.00}");
        }
    }

    private static unsafe double Worst(ILockedFramebuffer pixels, ILockedFramebuffer? written, Rect area, Color ink)
    {
        static double Linear(double c) => (c /= 255) <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        static double Luminance(double r, double g, double b) => 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
        bool bgra = pixels.Format == PixelFormat.Bgra8888;
        double front = Luminance(ink.R, ink.G, ink.B);
        var ratios = new List<double>();
        for (int y = Math.Max(0, (int)area.Y); y < Math.Min(pixels.Size.Height, area.Bottom); y++)
            for (int x = Math.Max(0, (int)area.X); x < Math.Min(pixels.Size.Width, area.Right); x++)
            {
                byte* p = (byte*)pixels.Address + y * pixels.RowBytes + x * 4;
                if (written is not null)
                {
                    // Yalnız harfin kendi pikselleri: kontur harfin kenarını kaplar.
                    byte* q = (byte*)written.Address + y * written.RowBytes + x * 4;
                    double shown = bgra ? Luminance(q[2], q[1], q[0]) : Luminance(q[0], q[1], q[2]);
                    if (Math.Abs(shown - front) > 0.04) continue;
                }
                double back = bgra ? Luminance(p[2], p[1], p[0]) : Luminance(p[0], p[1], p[2]);
                ratios.Add((Math.Max(front, back) + 0.05) / (Math.Min(front, back) + 0.05));
            }
        ratios.Sort();
        return ratios.Count == 0 ? 21 : ratios[ratios.Count / 20];
    }
}

/// <summary>Zamanı elle ilerletilen tek bir pencere.</summary>
internal sealed class Take(Studio studio, DemoSession demo, MainWindow window) : IDisposable
{
    private int _ticks;
    private double _rest;

    public DemoSession Demo => demo;
    public MainWindow Window => window;
    public SceneTimeline Timeline => window.Scene.Timeline;
    public static double Now => SceneView.FixedTime!.Value;

    /// <summary>Senaryoyu, hız ölçümünü ve sahneyi birlikte ilerletir.</summary>
    public void Run(double seconds, Action? eachStep = null)
    {
        const double step = 0.05;
        for (_rest += seconds; _rest > 1e-6;)
        {
            double part = Math.Min(step, _rest);
            _rest -= part;
            SceneView.FixedTime += part * 1000;
            demo.Advance(part);
            if (++_ticks % 10 == 0) App.MainVm.TickAs(0.5);
            window.Scene.Advance();
            eachStep?.Invoke();
        }
        _rest = 0;
        Studio.Settle();
    }

    public void Go(Section section, bool settle = true)
    {
        window.Show(section);
        if (settle) Run(1);
    }

    public void FollowSystemMotion() => ((RadioButton)window.SettingsSection.MotionChoices.Children[0]).IsChecked = true;

    public void OpenList()
    {
        window.Stage.OpenList();
        Studio.Settle();
    }

    public void Troubleshoot()
    {
        _ = App.MainVm.Links.CheckAsync();
        Studio.Settle();
    }

    /// <summary>Pencereyi sayfanın tamamı görünecek kadar uzatır.</summary>
    public void FitPage()
    {
        ScrollViewer page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Classes.Contains("page") && s.IsEffectivelyVisible);
        window.Height = page.Extent.Height + 64;
        Studio.Settle();
    }

    public void Save(string name, bool check = true) => studio.Save(window, name, check);

    public void Dispose()
    {
        App.Node.Settings.Current.MinimizeToTray = true;
        window.Hide();
        demo.Dispose();
    }
}
