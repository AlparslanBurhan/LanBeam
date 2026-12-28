using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using LanBeam.Core.Network;
using LanBeam.Ui.Scene;

namespace LanBeam.Ui.Controls;

/// <summary>İlerlemenin bir bağlantıdan geçen bölümü (toplama oranı, 0-1).</summary>
public readonly record struct Segment(LinkKind Kind, double Fraction);

/// <summary>Yol başına payı gösteren ilerleme çubuğu: her bağlantı kendi rengiyle dolar.</summary>
public sealed class SegmentBar : Control
{
    public static readonly StyledProperty<IReadOnlyList<Segment>?> SegmentsProperty =
        AvaloniaProperty.Register<SegmentBar, IReadOnlyList<Segment>?>(nameof(Segments));
    public static readonly StyledProperty<IBrush?> TrackProperty =
        AvaloniaProperty.Register<SegmentBar, IBrush?>(nameof(Track));

    static SegmentBar() => AffectsRender<SegmentBar>(SegmentsProperty, TrackProperty);

    public IReadOnlyList<Segment>? Segments { get => GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var shape = new RoundedRect(bounds, bounds.Height / 2);
        context.DrawRectangle(Track, null, shape);
        using (context.PushClip(shape))
        {
            double x = 0;
            foreach (Segment s in Segments ?? [])
            {
                double width = s.Fraction * bounds.Width;
                if (width <= 0) continue;
                context.FillRectangle(new ImmutableSolidColorBrush(ScenePalette.Dusk.LinkColor(s.Kind)), new Rect(x, 0, width, bounds.Height));
                x += width;
                // Bitişik iki yolun sınırı renk ayırt etmeden de görünsün.
                context.FillRectangle(Track ?? Brushes.Black, new Rect(x - 1, 0, 1, bounds.Height));
            }
        }
    }
}
