using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using LanBeam.Core.Network;
using LanBeam.Ui.Services;

namespace LanBeam.Ui.Controls;

/// <summary>Işındaki tek bir hat. Etkin olmayan hat yedektedir; kopuk hat ortasından ayrık çizilir.</summary>
public readonly record struct BeamLane(LinkKind Kind, bool IsActive = true, bool IsBroken = false);

public enum BeamFlow { None, Out, In }

/// <summary>Bağlantı türlerinin rengi. Arayüzde renk yalnız bunu anlatır; düğmeler ve metin nötrdür.</summary>
public static class LinkPalette
{
    public static Color ColorOf(LinkKind kind) => kind switch
    {
        LinkKind.Usb4 => Color.FromRgb(0xFF, 0xCB, 0x3D),
        LinkKind.UsbNetwork => Color.FromRgb(0xA9, 0xD8, 0x4A),
        LinkKind.Ethernet => Color.FromRgb(0x46, 0xD7, 0xAE),
        LinkKind.WiFi => Color.FromRgb(0x8E, 0xA8, 0xFF),
        _ => Color.FromRgb(0x8C, 0xA0, 0xAD),
    };

    public static IBrush BrushOf(LinkKind kind) => new ImmutableSolidColorBrush(ColorOf(kind));
}

/// <summary>
/// Işın hattı. Biçim bağlantı türünü renkten bağımsız da anlatır: USB4 kalın ışın, Ethernet düz ince hat,
/// USB ağ adaptörü çift ince hat, Wi-Fi dalga. Hareket yalnız veri akarken vardır; boşta tek kare çizilir.
/// </summary>
public sealed class BeamView : Control
{
    public static readonly StyledProperty<IReadOnlyList<BeamLane>?> LanesProperty =
        AvaloniaProperty.Register<BeamView, IReadOnlyList<BeamLane>?>(nameof(Lanes));
    public static readonly StyledProperty<BeamFlow> FlowProperty =
        AvaloniaProperty.Register<BeamView, BeamFlow>(nameof(Flow));
    /// <summary>Satır içi küçük örnek: hale ve animasyon yok.</summary>
    public static readonly StyledProperty<bool> IsSampleProperty =
        AvaloniaProperty.Register<BeamView, bool>(nameof(IsSample));
    /// <summary>Cihaz aranıyor: ışın sağa doğru sönerek biter.</summary>
    public static readonly StyledProperty<bool> IsSearchingProperty =
        AvaloniaProperty.Register<BeamView, bool>(nameof(IsSearching));

    /// <summary>Görüntü üretirken sabit faz; animasyonu kapatır.</summary>
    public static double? FixedPhase { get; set; }

    private const double IntroSeconds = 0.6;
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(33), Hidden = TimeSpan.FromMilliseconds(500);

    private readonly DispatcherTimer _timer;
    private DateTime _last;
    private double _phase, _intro = 1;
    private Window? _window;

    static BeamView() => AffectsRender<BeamView>(LanesProperty, FlowProperty, IsSampleProperty, IsSearchingProperty);

    public BeamView()
    {
        ClipToBounds = false;
        IsHitTestVisible = false;
        _timer = new DispatcherTimer(Frame, DispatcherPriority.Render, (_, _) => Step());
        _timer.Stop();
    }

    public IReadOnlyList<BeamLane>? Lanes { get => GetValue(LanesProperty); set => SetValue(LanesProperty, value); }
    public BeamFlow Flow { get => GetValue(FlowProperty); set => SetValue(FlowProperty, value); }
    public bool IsSample { get => GetValue(IsSampleProperty); set => SetValue(IsSampleProperty, value); }
    public bool IsSearching { get => GetValue(IsSearchingProperty); set => SetValue(IsSearchingProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        _window = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LanesProperty && !IsSample)
        {
            // Yol değişince (kablo takıldı, hat koptu) yeni ışın soldan sağa yanar.
            bool same = (change.OldValue as IReadOnlyList<BeamLane>)?.SequenceEqual(Lanes ?? []) == true;
            if (!same && FixedPhase is null && !SystemMotion.IsReduced) _intro = 0;
            UpdateTimer();
        }
        else if (change.Property == FlowProperty)
            UpdateTimer();
    }

    private void UpdateTimer()
    {
        bool needed = _window is not null && !IsSample && FixedPhase is null && !SystemMotion.IsReduced &&
                      (Flow != BeamFlow.None || _intro < 1);
        if (needed && !_timer.IsEnabled)
        {
            _last = DateTime.UtcNow;
            _timer.Interval = Frame;
            _timer.Start();
        }
        else if (!needed)
        {
            _timer.Stop();
            _intro = 1;
        }
    }

    private void Step()
    {
        DateTime now = DateTime.UtcNow;
        double dt = Math.Min(0.1, (now - _last).TotalSeconds);
        _last = now;

        // Gizli ya da küçültülmüş pencerede çizim yok; yalnız geri dönüşü fark edecek kadar uyanır.
        bool visible = _window is { IsVisible: true } w && w.WindowState != WindowState.Minimized && IsEffectivelyVisible;
        TimeSpan interval = visible ? Frame : Hidden;
        if (_timer.Interval != interval) _timer.Interval = interval;
        if (!visible) return;

        _phase += dt;
        _intro = Math.Min(1, _intro + dt / IntroSeconds);
        InvalidateVisual();
        if (_intro >= 1 && Flow == BeamFlow.None) UpdateTimer();
    }

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w < 4 || h < 4) return;

        if (IsSearching)
        {
            DrawSearching(context, w, h / 2);
            return;
        }

        IReadOnlyList<BeamLane> lanes = Lanes ?? [];
        double phase = FixedPhase ?? _phase;
        if (IsSample)
        {
            foreach (BeamLane lane in lanes) DrawSample(context, lane, w, h / 2);
            return;
        }

        double[] offsets = Offsets(lanes);
        double eased = 1 - Math.Pow(1 - _intro, 3);
        using (context.PushClip(new Rect(0, -h, w * eased, h * 3)))
            for (int i = 0; i < lanes.Count; i++)
                DrawLane(context, lanes[i], w, h / 2, offsets[i], phase);
    }

    /// <summary>Hatların orta çizgiden uzaklığı; kalın USB4 hattı ince komşusundan daha az kayar.</summary>
    private static double[] Offsets(IReadOnlyList<BeamLane> lanes)
    {
        static double Half(BeamLane l) => l is { Kind: LinkKind.Usb4, IsBroken: false } ? 17 : 9;
        const double gap = 14;
        double total = lanes.Sum(l => Half(l) * 2) + gap * Math.Max(0, lanes.Count - 1);
        var result = new double[lanes.Count];
        double y = -total / 2;
        for (int i = 0; i < lanes.Count; i++)
        {
            result[i] = y + Half(lanes[i]);
            y += Half(lanes[i]) * 2 + gap;
        }
        return result;
    }

    private void DrawLane(DrawingContext context, BeamLane lane, double w, double cy, double offset, double phase)
    {
        Color color = LinkPalette.ColorOf(lane.Kind);
        bool wave = lane.Kind == LinkKind.WiFi;

        // Hatlar cihazlarda birleşir, arada ayrılır.
        double bend = Math.Min(90, w / 4);
        double Y(double x)
        {
            double t = Math.Clamp(Math.Min(x, w - x) / bend, 0, 1);
            double y = cy + offset * t * t * (3 - 2 * t);
            if (wave && !lane.IsBroken)
                y += 9 * Math.Clamp(Math.Min(x, w - x) / 50, 0, 1) * Math.Sin(x / 15 - Direction * phase * 5);
            return y;
        }

        if (lane.IsBroken)
        {
            var pen = new Pen(new ImmutableSolidColorBrush(color, 0.55), 2, new DashStyle([3, 3], 0), PenLineCap.Round);
            double left = w * 0.42, right = w * 0.58;
            context.DrawGeometry(null, pen, Line(Y, 0, left));
            context.DrawGeometry(null, pen, Line(Y, right, w));
            var end = new Pen(new ImmutableSolidColorBrush(color), 2.5, lineCap: PenLineCap.Round);
            foreach ((double x, int dir) in new[] { (left, 1), (right, -1) })
            {
                double y = Y(x);
                context.DrawLine(end, new Point(x + 5 * dir, y - 7), new Point(x + 5 * dir, y + 7));
            }
            return;
        }

        StreamGeometry line = Line(Y, 0, w);
        (double core, double halo, double strength) = lane.Kind switch
        {
            LinkKind.Usb4 => (13.0, 74.0, 0.9),
            LinkKind.Ethernet => (4.0, 26.0, 0.6),
            LinkKind.UsbNetwork => (7.0, 26.0, 0.5),
            LinkKind.WiFi => (2.4, 18.0, 0.45),
            _ => (2.4, 12.0, 0.3),
        };

        // Hale: genişten dara üst üste binen saydam çizgiler (bulanıklık efekti olmadan, ucuz).
        int layers = lane.Kind == LinkKind.Usb4 ? 24 : 9;
        for (int i = 0; i < layers; i++)
        {
            double t = (double)i / layers;
            double width = core + (halo - core) * Math.Pow(1 - t, 1.6);
            context.DrawGeometry(null, new Pen(new ImmutableSolidColorBrush(color, strength * 0.5 / layers * (1 + 2.2 * t)),
                width, lineJoin: PenLineJoin.Round), line);
        }

        context.DrawGeometry(null, new Pen(new ImmutableSolidColorBrush(color), core, lineJoin: PenLineJoin.Round), line);
        if (lane.Kind == LinkKind.Usb4)
        {
            // Sıcak çekirdek: kalın ışının ortası beyaza döner.
            Color hot = Color.FromRgb(0xFF, 0xF6, 0xDC);
            context.DrawGeometry(null, new Pen(new ImmutableSolidColorBrush(hot, 0.45), 8), line);
            context.DrawGeometry(null, new Pen(new ImmutableSolidColorBrush(hot), 4.5), line);
        }
        else if (lane.Kind == LinkKind.UsbNetwork)
            context.DrawGeometry(null, new Pen(new ImmutableSolidColorBrush(Color.FromRgb(0x12, 0x1C, 0x22)), 2.6), line);

        if (Flow != BeamFlow.None) DrawFlow(context, lane, Y, w, core, phase);
    }

    private int Direction => Flow == BeamFlow.In ? -1 : 1;

    /// <summary>Akan veri: ışın boyunca gönderim yönünde kayan parlak parçalar.</summary>
    private void DrawFlow(DrawingContext context, BeamLane lane, Func<double, double> y, double w, double core, double phase)
    {
        bool thick = lane.Kind == LinkKind.Usb4;
        double spacing = thick ? 120 : 150, length = thick ? 58 : 34, speed = thick ? 330 : 190;
        double shift = phase * speed % spacing;
        for (double x = -spacing; x < w + spacing; x += spacing)
        {
            double head = Direction > 0 ? x + shift : w - x - shift;
            // Kuyruk arkada söner: üç parça, başa doğru parlaklaşır.
            for (int part = 0; part < 3; part++)
            {
                double a = head - Direction * length * (1 - part / 3.0), b = head;
                double from = Math.Clamp(Math.Min(a, b), 0, w), to = Math.Clamp(Math.Max(a, b), 0, w);
                if (to - from < 2) continue;
                var glow = new ImmutableSolidColorBrush(Colors.White, 0.3 + part * 0.2);
                context.DrawGeometry(null, new Pen(glow, thick ? core * 0.75 : core + 1.2, lineCap: PenLineCap.Round), Line(y, from, to));
            }
        }
    }

    private static void DrawSample(DrawingContext context, BeamLane lane, double w, double cy)
    {
        var brush = new ImmutableSolidColorBrush(LinkPalette.ColorOf(lane.Kind), lane.IsActive || lane.IsBroken ? 1 : 0.6);
        if (lane.IsBroken)
        {
            var pen = new Pen(brush, 2, lineCap: PenLineCap.Round);
            context.DrawLine(pen, new Point(1, cy), new Point(w * 0.36, cy));
            context.DrawLine(pen, new Point(w * 0.64, cy), new Point(w - 1, cy));
            context.DrawLine(pen, new Point(w * 0.36, cy - 4), new Point(w * 0.36, cy + 4));
            context.DrawLine(pen, new Point(w * 0.64, cy - 4), new Point(w * 0.64, cy + 4));
            return;
        }
        switch (lane.Kind)
        {
            case LinkKind.Usb4:
                context.DrawLine(new Pen(brush, 8, lineCap: PenLineCap.Round), new Point(4, cy), new Point(w - 4, cy));
                context.DrawLine(new Pen(new ImmutableSolidColorBrush(Color.FromRgb(0xFF, 0xF6, 0xDC), brush.Opacity), 2.5,
                    lineCap: PenLineCap.Round), new Point(4, cy), new Point(w - 4, cy));
                break;
            case LinkKind.UsbNetwork:
                context.DrawLine(new Pen(brush, 2, lineCap: PenLineCap.Round), new Point(1, cy - 2.5), new Point(w - 1, cy - 2.5));
                context.DrawLine(new Pen(brush, 2, lineCap: PenLineCap.Round), new Point(1, cy + 2.5), new Point(w - 1, cy + 2.5));
                break;
            case LinkKind.WiFi:
                context.DrawGeometry(null, new Pen(brush, 2, lineCap: PenLineCap.Round),
                    Line(x => cy + 3.5 * Math.Sin((x - 1) / (w - 2) * Math.PI * 6), 1, w - 1, 1.5));
                break;
            case LinkKind.Ethernet:
                context.DrawLine(new Pen(brush, 3, lineCap: PenLineCap.Round), new Point(1.5, cy), new Point(w - 1.5, cy));
                break;
            default:
                context.DrawLine(new Pen(brush, 2, new DashStyle([1.5, 2.5], 0), PenLineCap.Round), new Point(1, cy), new Point(w - 1, cy));
                break;
        }
    }

    private static void DrawSearching(DrawingContext context, double w, double cy)
    {
        Color color = LinkPalette.ColorOf(LinkKind.Unknown);
        for (double x = 0; x < w; x += 16)
            context.DrawLine(new Pen(new ImmutableSolidColorBrush(color, 0.75 * Math.Pow(1 - x / w, 1.2)), 2.4, lineCap: PenLineCap.Round),
                new Point(x, cy), new Point(Math.Min(w, x + 6), cy));
    }

    private static StreamGeometry Line(Func<double, double> y, double from, double to, double step = 5)
    {
        var geometry = new StreamGeometry();
        using StreamGeometryContext g = geometry.Open();
        g.BeginFigure(new Point(from, y(from)), false);
        for (double x = from + step; x < to; x += step) g.LineTo(new Point(x, y(x)));
        g.LineTo(new Point(to, y(to)));
        return geometry;
    }
}
