using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using LanBeam.Core.Network;
using LanBeam.Ui.Scene;

namespace LanBeam.Ui.Controls;

/// <summary>Toprağın üstündeki bağlantı renkleri; iki temada da zemin koyu olduğu için akşam paletidir.</summary>
public static class LinkPalette
{
    public static Color ColorOf(LinkKind kind) => ScenePalette.Dusk.LinkColor(kind);
}

/// <summary>
/// Satır başındaki küçük hat örneği. Biçim türü renkten bağımsız da anlatır: USB4 kalın ışın, Ethernet düz
/// çizgi, USB ağ adaptörü çift çizgi, Wi-Fi dalga, diğerleri kesik çizgi.
/// </summary>
public sealed class LaneGlyph : Control
{
    public static readonly StyledProperty<LinkKind> KindProperty = AvaloniaProperty.Register<LaneGlyph, LinkKind>(nameof(Kind));

    private static readonly Geometry Wave = Geometry.Parse("M1 6q3.5-7 7 0t7 0t7 0t7 0");

    static LaneGlyph()
    {
        AffectsRender<LaneGlyph>(KindProperty);
        WidthProperty.OverrideDefaultValue<LaneGlyph>(30);
        HeightProperty.OverrideDefaultValue<LaneGlyph>(12);
        VerticalAlignmentProperty.OverrideDefaultValue<LaneGlyph>(Avalonia.Layout.VerticalAlignment.Center);
    }

    public LinkKind Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }

    public override void Render(DrawingContext g)
    {
        var brush = new ImmutableSolidColorBrush(LinkPalette.ColorOf(Kind));
        void Stroke(double from, double to, double y, double width, IImmutableBrush? color = null, ImmutableDashStyle? dash = null) =>
            g.DrawLine(new ImmutablePen(color ?? brush, width, dash, PenLineCap.Round), new Point(from, y), new Point(to, y));

        switch (Kind)
        {
            case LinkKind.Usb4:
                Stroke(3.5, 26.5, 6, 7);
                Stroke(4, 26, 6, 2, new ImmutableSolidColorBrush(ScenePalette.Dusk.Core));
                break;
            case LinkKind.Ethernet:
                Stroke(1.5, 28.5, 6, 3);
                break;
            case LinkKind.UsbNetwork:
                Stroke(1, 29, 3.5, 2);
                Stroke(1, 29, 8.5, 2);
                break;
            case LinkKind.WiFi:
                g.DrawGeometry(null, new ImmutablePen(brush, 2.5, lineCap: PenLineCap.Round), Wave);
                break;
            default:
                Stroke(2, 28, 6, 2.5, dash: new ImmutableDashStyle([1.5, 2.6], 0));
                break;
        }
    }
}
