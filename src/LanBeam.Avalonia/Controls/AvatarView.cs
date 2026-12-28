using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace LanBeam.Ui.Controls;

/// <summary>Yuvarlak avatar: fotoğraf varsa o, yoksa renkli daire üstünde hazır simge.</summary>
public sealed class AvatarView : Control
{
    public static readonly StyledProperty<Bitmap?> ImageProperty = AvaloniaProperty.Register<AvatarView, Bitmap?>(nameof(Image));
    public static readonly StyledProperty<Geometry?> GlyphProperty = AvaloniaProperty.Register<AvatarView, Geometry?>(nameof(Glyph));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<AvatarView, IBrush?>(nameof(Fill));

    static AvatarView() => AffectsRender<AvatarView>(ImageProperty, GlyphProperty, FillProperty);

    public Bitmap? Image { get => GetValue(ImageProperty); set => SetValue(ImageProperty, value); }
    public Geometry? Glyph { get => GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public override void Render(DrawingContext context)
    {
        double size = Math.Min(Bounds.Width, Bounds.Height);
        var rect = new Rect((Bounds.Width - size) / 2, (Bounds.Height - size) / 2, size, size);
        if (Image is { } image)
        {
            double side = Math.Min(image.Size.Width, image.Size.Height);
            using (context.PushGeometryClip(new EllipseGeometry(rect)))
                context.DrawImage(image, new Rect((image.Size.Width - side) / 2, (image.Size.Height - side) / 2, side, side), rect);
            return;
        }

        context.DrawEllipse(Fill, null, rect.Center, size / 2, size / 2);
        if (Glyph is null) return;
        // Simgeler 24x24 tuvalde tasarlandı.
        double scale = size * 0.52 / 24;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) *
                                     Matrix.CreateTranslation(rect.Center.X - 12 * scale, rect.Center.Y - 12 * scale)))
            context.DrawGeometry(Brushes.White, null, Glyph);
    }
}
