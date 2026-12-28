using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace LanBeam.Ui.Controls;

/// <summary>Harflerine yapışık ince konturu olan metin: ufkun ya da bir hattın üstünde zemin eklemeden okunur.</summary>
public sealed class OutlinedText : TextBlock
{
    public static readonly StyledProperty<IBrush?> OutlineProperty = AvaloniaProperty.Register<OutlinedText, IBrush?>(nameof(Outline));

    static OutlinedText() => AffectsRender<OutlinedText>(OutlineProperty);

    public IBrush? Outline { get => GetValue(OutlineProperty); set => SetValue(OutlineProperty, value); }
    protected override Type StyleKeyOverride => typeof(TextBlock);

    protected override void RenderTextLayout(DrawingContext context, Point origin)
    {
        if (Outline is not null && !string.IsNullOrEmpty(Text))
        {
            var letters = new FormattedText(Text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection,
                new Typeface(FontFamily, FontStyle, FontWeight), FontSize, Brushes.Black)
            {
                MaxLineCount = 1, MaxTextWidth = Math.Max(1, Bounds.Width + 0.5), Trimming = TextTrimming,
            };
            if (letters.BuildGeometry(origin) is { } shape)
                context.DrawGeometry(null, new Pen(Outline, 3, lineJoin: PenLineJoin.Round), shape);
        }
        base.RenderTextLayout(context, origin);
    }
}
