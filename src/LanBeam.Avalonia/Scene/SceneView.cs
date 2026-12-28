using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using LanBeam.Core.Network;

namespace LanBeam.Ui.Scene;

/// <summary>
/// İki yakadaki fenerler. Tepe, deniz ve kara bir kez bitmap'e çizilir; her karede yalnız güneş, kuleler ve
/// ışınlar yeniden çizilir. Kare yalnız çizelgede süren bir hareket varken istenir.
/// </summary>
public sealed class SceneView : Control
{
    /// <summary>Görüntü üretirken sabit an (ms); kare döngüsünü kapatır.</summary>
    public static double? FixedTime { get; set; }

    /// <summary>60 Hz'den hızlı ekranda da kare sayısı 60 dolayında kalır.</summary>
    private const double MinFrame = 13;
    private const double TiltDistance = 0.76;

    private static readonly long Start = Stopwatch.GetTimestamp();
    private static double Now => FixedTime ?? Stopwatch.GetElapsedTime(Start).TotalMilliseconds;

    // 1000x660 tasarımın yolları.
    private static readonly Geometry Hill = Geometry.Parse("M0 372C120 340 210 384 330 398C400 406 440 412 500 412C560 412 610 404 680 396C800 382 880 338 1000 366V416H0Z");
    private static readonly Geometry Land = Geometry.Parse("M0 398C90 402 200 410 268 428C340 448 372 494 500 494C628 494 660 448 732 428C800 410 910 402 1000 398V1200H0Z");
    // Kule, tabanının ortası (0,0) olacak biçimde. Taban toprağın içine uzar: yükselirken hedefi aşınca altı görünmesin.
    private static readonly Geometry Body = Geometry.Parse("M-15 -126H15L24.14 18H-24.14Z");
    private static readonly Geometry Stripe = Geometry.Parse("M-17.3 -90H17.3L19.5 -56H-19.5Z");
    private static readonly Geometry Roof = Geometry.Parse("M-19 -160L0 -180L19 -160Z");

    private readonly DispatcherTimer _wake;
    private Window? _window;
    private bool _requested;
    private double _t, _lastFrame;
    private ScenePalette _palette = ScenePalette.Dusk;
    private Brushes _brushes = new(ScenePalette.Dusk);
    private (Size Size, double Scale, ScenePalette Palette) _cacheKey;
    private Band? _middle, _land;
    /// <summary>Yerine oturmuş hatların hazır çizimi; akışta yalnız kayan parçalar yeniden çizilir.</summary>
    private readonly Dictionary<string, (LanePose Pose, Band Band)> _laneCache = [];

    /// <summary>Bir hattın çizimini belirleyen her şey, akış fazı dışında.</summary>
    private readonly record struct LanePose(LinkKind Kind, double Length, double Offset, double Opacity, double Cut, double Flare, double Flow);

    public SceneView()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _wake = new DispatcherTimer(DispatcherPriority.Render);
        _wake.Tick += (_, _) => { _wake.Stop(); Advance(); };
        _t = Now;
        Timeline = new SceneTimeline(_t);
    }

    public SceneTimeline Timeline { get; }
    public SceneLayout Layout { get; private set; }

    /// <summary>Yeni kare: üstteki metinler opaklığını ve yerini buna göre alır.</summary>
    public event Action<double>? Frame;
    /// <summary>Çizilen kare sayısı (ölçüm için).</summary>
    public static int FrameCount { get; private set; }

    public ScenePalette Palette
    {
        get => _palette;
        set
        {
            if (_palette == value) return;
            (_palette, _brushes) = (value, new Brushes(value));
            Advance();
        }
    }

    /// <summary>Çizelgeyi değiştirir ve gereken kareleri başlatır.</summary>
    public void Update(Action<SceneTimeline, double> change)
    {
        change(Timeline, Now);
        Advance();
    }

    /// <summary>Şimdiki anı çizer, hareket sürüyorsa sonraki kareyi ister.</summary>
    public void Advance()
    {
        // Gizliyken gelen olay yalnız çizelgeyi değiştirir; pencere dönünce o anki durum çizilir.
        if (_window is not null && !IsShown) return;
        _t = _lastFrame = Now;
        Frame?.Invoke(_t);
        InvalidateVisual();
        Schedule();
    }

    private bool IsShown => _window is { IsVisible: true } w && w.WindowState != WindowState.Minimized;

    private void Schedule()
    {
        _wake.Stop();
        if (_requested || FixedTime is not null || !IsShown || Timeline.NextFrame(_t) is not { } wait) return;
        if (wait > 0)
        {
            _wake.Interval = TimeSpan.FromMilliseconds(wait);
            _wake.Start();
            return;
        }
        _requested = true;
        _window!.RequestAnimationFrame(OnAnimationFrame);
    }

    private void OnAnimationFrame(TimeSpan _)
    {
        _requested = false;
        if (Now - _lastFrame < MinFrame)
        {
            // Hızlı ekranda her tik için uyanmak yerine sistem saatinin bir sonraki adımı (~15,6 ms) beklenir.
            _wake.Interval = TimeSpan.FromMilliseconds(8);
            _wake.Start();
        }
        else if (IsShown) Advance();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is not null) _window.PropertyChanged += Window_PropertyChanged;
        Advance();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _wake.Stop();
        if (_window is not null) _window.PropertyChanged -= Window_PropertyChanged;
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void Window_PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        // Gizliyken kare istenmez; geri gelince o anki durum tek kareyle yetişir.
        if ((e.Property == IsVisibleProperty || e.Property == Window.WindowStateProperty) && IsShown) Advance();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Layout = new SceneLayout(e.NewSize.Width, e.NewSize.Height);
        Advance();
    }

    // ----- Çizim -----

    public override void Render(DrawingContext g)
    {
        FrameCount++;
        SceneLayout at = Layout;
        double w = at.Width, h = at.Height, tilt = Timeline.Tilt[_t];
        if (w < 1 || h < 1) return;
        if (tilt >= 1)
        {
            g.FillRectangle(_brushes.Land, new Rect(0, 0, w, h));
            return;
        }
        BuildCache(at);

        using var _ = g.PushTransform(Matrix.CreateTranslation(0, -tilt * TiltDistance * h));
        g.FillRectangle(_brushes.Sky, new Rect(0, 0, w, at.Horizon + 2));
        DrawSun(g, at);
        foreach (FarTower f in Timeline.Far)
            DrawTower(g, at.FarBase(f.Slot), at.S * SceneLayout.FarScale, f.Rise[_t], f.On[_t], f.Boost[_t]);
        _middle!.Draw(g);
        DrawSweep(g, at);
        foreach (LaneTracks lane in Timeline.Lanes.OrderBy(l => l.Lane.Kind == LinkKind.Usb4 ? 0 : 1)) DrawLane(g, at, lane);
        foreach (string gone in _laneCache.Keys.Where(id => Timeline.Lanes.All(l => l.Lane.Id != id)).ToList())
            if (_laneCache.Remove(gone, out var old)) old.Band.Bitmap.Dispose();
        DrawTower(g, new Point(at.Left, at.Base), at.S, 1, Timeline.Lamp[_t], 0);
        DrawTower(g, new Point(at.Right, at.Base), at.S, Timeline.Rise[_t], Timeline.On[_t], Timeline.Boost[_t]);
        _land!.Draw(g);
        g.FillRectangle(_brushes.Land, new Rect(0, _land.Bottom - 2, w, h * 2));
    }

    private void DrawSun(DrawingContext g, SceneLayout at)
    {
        double y = at.Horizon + (32 - 92 * Timeline.Sun[_t]) * at.S;
        var center = new Point(at.Width / 2, y);
        using (g.PushClip(new Rect(0, 0, at.Width, at.Horizon + 1)))
        {
            g.DrawEllipse(_brushes.Glow, null, center, 190 * at.S, 190 * at.S);
            g.DrawEllipse(_brushes.Sun, null, center, 56 * at.S, 56 * at.S);
        }
    }

    /// <param name="rise">0 toprağın altında, 1 yerinde.</param>
    /// <param name="on">Lambanın parlaklığı.</param>
    private void DrawTower(DrawingContext g, Point foot, double scale, double rise, double on, double boost)
    {
        if (rise <= 0.001) return;
        using var _ = g.PushTransform(Matrix.CreateTranslation(0, (1 - rise) * 205) * Matrix.CreateScale(scale, scale) *
                                      Matrix.CreateTranslation(foot.X, foot.Y));
        if (on > 0)
        {
            double r = 58 * (0.7 + 0.3 * on) * (1 + 0.5 * boost);
            g.DrawEllipse(_brushes.Halo(on), null, new Point(0, -SceneLayout.LampHeight), r, r);
        }
        g.DrawGeometry(_brushes.Tower, null, Body);
        g.DrawGeometry(_brushes.Stripe, null, Stripe);
        g.DrawRectangle(_brushes.Cap, null, new Rect(-23, -131, 46, 6), 2, 2);
        g.FillRectangle(_brushes.Cap, new Rect(-13, -161, 26, 30));
        if (on > 0) g.FillRectangle(_brushes.CoreAt(on), new Rect(-13, -161, 26, 30));
        g.DrawGeometry(_brushes.Cap, null, Roof);
    }

    /// <summary>Arayan ışık: karşı kıyıya dönünce uzar, bize dönünce lambanın çevresi parlar.</summary>
    private void DrawSweep(DrawingContext g, SceneLayout at)
    {
        double alpha = Timeline.Sweep[_t];
        if (alpha <= 0) return;
        double angle = Timeline.Angle(_t), cos = Math.Cos(angle), facing = Math.Max(0, Math.Sin(angle));
        double x = at.Left, y = at.LampY, s = at.S;
        double length = cos * (cos > 0 ? at.Right - at.Left + 20 * s : 260 * s), half = (8 + 44 * Math.Abs(cos)) * s;
        if (Math.Abs(length) > 1)
        {
            var cone = new StreamGeometry();
            using (StreamGeometryContext c = cone.Open())
            {
                c.BeginFigure(new Point(x, y - 5 * s), true);
                c.LineTo(new Point(x + length, y - half));
                c.LineTo(new Point(x + length, y + half));
                c.LineTo(new Point(x, y + 5 * s));
                c.EndFigure(true);
            }
            g.DrawGeometry(_brushes.Seek(alpha, cos > 0), null, cone);
        }
        double r = (40 + 70 * facing) * s;
        g.DrawEllipse(_brushes.Halo(alpha * (0.35 + 0.65 * facing)), null, new Point(x, y), r, r);
    }

    private void DrawLane(DrawingContext g, SceneLayout at, LaneTracks lane)
    {
        LinkKind kind = lane.Lane.Kind;
        var pose = new LanePose(kind, lane.Length[_t], lane.Offset[_t], lane.Opacity[_t], lane.Cut[_t], lane.Flare[_t], Timeline.FlowOpacity[_t]);
        if (pose.Length <= 0.001 || pose.Opacity <= 0.001) return;

        bool settled = kind != LinkKind.WiFi && lane.All.All(x => _t >= x.End) && _t >= Timeline.FlowOpacity.End;
        if (!settled) DrawBeam(g, at, pose);
        else
        {
            if (!_laneCache.TryGetValue(lane.Lane.Id, out var cached) || cached.Pose != pose)
            {
                cached.Band?.Bitmap.Dispose();
                double y = at.LampY + pose.Offset * at.S, reach = (Math.Abs(pose.Offset) + 52) * at.S;
                cached = (pose, new Band(at.Width, y - reach, y + reach, _cacheKey.Scale, band => DrawBeam(band, at, pose)));
                _laneCache[lane.Lane.Id] = cached;
            }
            cached.Band.Draw(g);
        }

        // Dalga akışı kendisi gösterir; düz hatlarda parlak parçalar kayar.
        double flow = pose.Flow * (1 - pose.Cut);
        if (flow <= 0.001 || kind == LinkKind.WiFi) return;
        double left = at.Left, right = at.Right;
        g.DrawGeometry(null, new ImmutablePen(new ImmutableSolidColorBrush(_palette.Core, flow * pose.Opacity), (kind == LinkKind.Usb4 ? 8 : 6) * at.S, lineCap: PenLineCap.Round),
            Pulses(x => at.LampY + pose.Offset * at.S * Bend(Math.Min(x - left, right - x) / at.S), left, left + (right - left) * pose.Length, Timeline.Phase(_t) * at.S, at.S));
    }

    private void DrawBeam(DrawingContext g, SceneLayout at, LanePose pose)
    {
        LinkKind kind = pose.Kind;
        double s = at.S, cut = pose.Cut, opacity = pose.Opacity, live = opacity * (1 - cut), swell = 1 + pose.Flare;
        double flow = pose.Flow * (1 - cut), phase = Timeline.Phase(_t);
        double offset = pose.Offset * s, left = at.Left, right = at.Right, end = left + (right - left) * pose.Length;
        bool usb = kind == LinkKind.Usb4;

        double Y(double x)
        {
            double y = at.LampY + offset * Bend(Math.Min(x - left, right - x) / s);
            if (kind == LinkKind.WiFi) y += 9 * s * (1 - cut) * Math.Sin((x - left) / (right - left) * Math.PI * 14 - phase / 18);
            return y;
        }

        Color color = _palette.LinkColor(kind);
        if (cut > 0)
        {
            // Kopan hat ortasından açılır; uçlarda kısa birer kapak kalır.
            double middle = (left + right) / 2, gap = (8 + 52 * cut) * s, tick = (usb ? 9 : 7) * s;
            var line = new ImmutablePen(new ImmutableSolidColorBrush(color, opacity * (1 - 0.58 * cut)), (usb ? 13 - 5 * cut : 4) * s);
            g.DrawGeometry(null, line, Line(Y, left, Math.Min(end, middle - gap), kind));
            if (end > middle + gap) g.DrawGeometry(null, line, Line(Y, middle + gap, end, kind));
            var cap = new ImmutablePen(new ImmutableSolidColorBrush(color, opacity * Math.Min(1, cut * 2)), 4 * s, lineCap: PenLineCap.Round);
            foreach (double x in new[] { middle - gap + 8 * s, middle + gap - 8 * s })
                g.DrawLine(cap, new Point(x, Y(x) - tick), new Point(x, Y(x) + tick));
        }
        if (live > 0.001)
        {
            if (usb) DrawHalo(g, Y, left, end, right, live, swell, s);
            StreamGeometry line = Line(Y, left, end, kind);
            if (cut <= 0) g.DrawGeometry(null, new ImmutablePen(new ImmutableSolidColorBrush(color, opacity), (usb ? 13 * swell : 4) * s, lineJoin: PenLineJoin.Round), line);
            if (usb) g.DrawGeometry(null, new ImmutablePen(new ImmutableSolidColorBrush(_palette.Core, live), (5 - 2 * flow) * swell * s, lineJoin: PenLineJoin.Round), line);
        }
    }

    /// <summary>
    /// Işının bulanık halesi. Bulanıklık efekti her karede pahalıdır; aynı kesit (44 px bant, 13 px Gauss) üst üste
    /// binen çizgilerle kurulur. Dış çizgiler uçtan biraz taşar, böylece hale uçta da yumuşak biter.
    /// </summary>
    private void DrawHalo(DrawingContext g, Func<double, double> y, double left, double end, double right, double opacity, double swell, double s)
    {
        foreach ((double half, double alpha) in HaloLayers)
        {
            double over = end >= right ? 0 : (half - 22) * s;
            g.DrawGeometry(null, new ImmutablePen(new ImmutableSolidColorBrush(_palette.Usb, alpha * opacity), 2 * half * swell * s, lineJoin: PenLineJoin.Round),
                Line(y, left, Math.Max(left + 1, end + over), LinkKind.Usb4));
        }
    }

    private static readonly (double Half, double Alpha)[] HaloLayers = BuildHalo();

    private static (double, double)[] BuildHalo()
    {
        static double Erf(double x)
        {
            double t = 1 / (1 + 0.3275911 * Math.Abs(x));
            double e = 1 - ((((1.061405429 * t - 1.453152027) * t + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
            return Math.Sign(x) * e;
        }
        static double Profile(double d) => 0.38 * 0.5 * (Erf((22 - d) / (13 * Math.Sqrt(2))) + Erf((22 + d) / (13 * Math.Sqrt(2))));

        const int layers = 16;
        const double reach = 50;
        var result = new (double, double)[layers];
        double covered = 0;
        for (int i = 0; i < layers; i++)
        {
            double half = reach * (layers - i) / layers, target = Profile(half - reach / layers / 2);
            result[i] = (half, 1 - (1 - target) / (1 - covered));
            covered = target;
        }
        return result;
    }

    /// <summary>Hattın fenerden ayrılıp kendi yüksekliğine çıkışı (taslaktaki Bezier): 0 fenerde, 1 düzlükte.</summary>
    private static double Bend(double x)
    {
        if (x <= 0) return 0;
        if (x >= 110) return 1;
        double low = 0, high = 1;
        for (int i = 0; i < 14; i++)
        {
            double u = (low + high) / 2, v = 1 - u;
            if (3 * v * v * u * 50 + 3 * v * u * u * 60 + u * u * u * 110 < x) low = u;
            else high = u;
        }
        double m = (low + high) / 2;
        return m * m * (3 - 2 * m);
    }

    private static StreamGeometry Line(Func<double, double> y, double from, double to, LinkKind kind)
    {
        var geometry = new StreamGeometry();
        using StreamGeometryContext g = geometry.Open();
        AddLine(g, y, from, to, kind == LinkKind.WiFi ? 4 : 6);
        return geometry;
    }

    private static void AddLine(StreamGeometryContext g, Func<double, double> y, double from, double to, double step)
    {
        g.BeginFigure(new Point(from, y(from)), false);
        double last = y(from);
        for (double x = from + step; x < to; x += step)
        {
            // Düzlükte ara nokta gerekmez.
            double next = y(x);
            if (Math.Abs(next - last) > 1e-3 || Math.Abs(y(x + step) - next) > 1e-3) g.LineTo(new Point(x, next));
            last = next;
        }
        g.LineTo(new Point(to, y(to)));
        g.EndFigure(false);
    }

    private static StreamGeometry Pulses(Func<double, double> y, double left, double end, double phase, double s)
    {
        double period = 160 * s, size = 34 * s;
        var geometry = new StreamGeometry();
        using StreamGeometryContext g = geometry.Open();
        for (double x = left + phase - Math.Floor(phase / period) * period - period; x < end; x += period)
        {
            double from = Math.Max(left, x), to = Math.Min(end, x + size);
            if (to - from > 1) AddLine(g, y, from, to, 6);
        }
        return geometry;
    }

    // ----- Durgun katmanlar -----

    private void BuildCache(SceneLayout at)
    {
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var key = (Bounds.Size, scale, _palette);
        if (_middle is not null && _cacheKey == key) return;
        _cacheKey = key;
        foreach ((_, Band band) in _laneCache.Values) band.Bitmap.Dispose();
        _laneCache.Clear();
        _middle?.Bitmap.Dispose();
        _land?.Bitmap.Dispose();
        Matrix stretch = Matrix.CreateScale(at.Sx, at.Sy);

        _middle = new Band(at.Width, 330 * at.Sy, 524 * at.Sy, scale, g =>
        {
            using (g.PushTransform(stretch))
            {
                g.DrawGeometry(_brushes.Hill, null, Hill);
                g.FillRectangle(_brushes.Sea, new Rect(0, 414, 1000, 110));
            }
            var glint = new ImmutablePen(new ImmutableSolidColorBrush(_palette.Sun, 0.6), 3 * at.S, lineCap: PenLineCap.Round);
            foreach ((double y, double half) in new[] { (430.0, 38.0), (446.0, 24.0), (462.0, 13.0) })
                g.DrawLine(glint, new Point(at.Width / 2 - half * at.S, y * at.Sy), new Point(at.Width / 2 + half * at.S, y * at.Sy));
        });
        _land = new Band(at.Width, 396 * at.Sy, 500 * at.Sy, scale, g =>
        {
            using (g.PushTransform(stretch)) g.DrawGeometry(_brushes.Land, null, Land);
        });
    }

    /// <summary>Pencere genişliğinde, piksele oturmuş yatay şerit.</summary>
    private sealed class Band
    {
        private readonly Rect _place;
        public RenderTargetBitmap Bitmap { get; }
        public double Bottom => _place.Bottom;

        public Band(double width, double top, double bottom, double scale, Action<DrawingContext> draw)
        {
            int y0 = (int)Math.Floor(top * scale), y1 = (int)Math.Ceiling(bottom * scale), w = Math.Max(1, (int)Math.Ceiling(width * scale));
            _place = new Rect(0, y0 / scale, w / scale, (y1 - y0) / scale);
            // DrawImage kaynak alanı piksel sayar: bitmap'e ekranın DPI'ı verilirse şerit ekrana ikinci kez büyütülüp basılır.
            Bitmap = new RenderTargetBitmap(new PixelSize(w, y1 - y0));
            using DrawingContext g = Bitmap.CreateDrawingContext();
            using (g.PushTransform(Matrix.CreateTranslation(0, -_place.Y) * Matrix.CreateScale(scale, scale))) draw(g);
        }

        public void Draw(DrawingContext g) => g.DrawImage(Bitmap, _place);
    }

    private sealed class Brushes(ScenePalette p)
    {
        private static ImmutableSolidColorBrush Solid(Color c) => new(c);
        private static ImmutableGradientStop Stop(double at, Color c, double alpha = 1) => new(at, new Color((byte)Math.Round(255 * alpha), c.R, c.G, c.B));
        private static ImmutableLinearGradientBrush Linear(double opacity, bool horizontal, params ImmutableGradientStop[] stops) =>
            new(stops, opacity, startPoint: new RelativePoint(0, 0, RelativeUnit.Relative),
                endPoint: new RelativePoint(horizontal ? 1 : 0, horizontal ? 0 : 1, RelativeUnit.Relative));

        private readonly ImmutableGradientStop[] _halo = [Stop(0, p.Usb, 0.6), Stop(1, p.Usb, 0)];
        private readonly ImmutableGradientStop[] _seek = [Stop(0, p.Seek, 0.6), Stop(1, p.Seek, 0)];
        private readonly ImmutableGradientStop[] _seekBack = [Stop(0, p.Seek, 0), Stop(1, p.Seek, 0.6)];

        public IBrush Sky { get; } = Linear(1, false, Stop(0, p.SkyTop), Stop(0.5, p.SkyMid), Stop(0.76, p.SkyLow), Stop(1, p.SkyEdge));
        public IBrush Sea { get; } = Linear(1, false, Stop(0, p.SeaTop), Stop(1, p.SeaDeep));
        public IBrush Glow { get; } = ScenePalette.Radial([Stop(0, p.Sun, 0.55), Stop(1, p.Sun, 0)]);
        public IBrush Sun { get; } = Solid(p.Sun);
        public IBrush Hill { get; } = Solid(p.Hill);
        public IBrush Land { get; } = Solid(p.Land);
        public IBrush Tower { get; } = Solid(p.Tower);
        public IBrush Stripe { get; } = Solid(p.Band);
        public IBrush Cap { get; } = Solid(p.Cap);
        public IBrush CoreAt(double opacity) => new ImmutableSolidColorBrush(p.Core, opacity);
        public IBrush Halo(double opacity) => ScenePalette.Radial(_halo, opacity);
        public IBrush Seek(double opacity, bool right) => Linear(opacity, true, right ? _seek : _seekBack);
    }
}
