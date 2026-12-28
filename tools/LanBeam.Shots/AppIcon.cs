using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

/// <summary>Uygulama simgesi: akşam göğünde fener ve ışını. lanbeam.png (512) ve çok boyutlu lanbeam.ico yazar.</summary>
internal static class AppIcon
{
    public static void Write(string folder)
    {
        File.WriteAllBytes(Path.Combine(folder, "lanbeam.png"), Render(512));

        int[] sizes = [16, 20, 24, 32, 48, 64, 256];
        byte[][] images = [.. sizes.Select(Render)];
        using var ico = new BinaryWriter(File.Create(Path.Combine(folder, "lanbeam.ico")));
        ico.Write((ushort)0);
        ico.Write((ushort)1);
        ico.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            ico.Write((byte)(sizes[i] % 256)); // 256 pikselin kodu 0
            ico.Write((byte)(sizes[i] % 256));
            ico.Write((ushort)0);
            ico.Write((ushort)1);
            ico.Write((ushort)32);
            ico.Write(images[i].Length);
            ico.Write(offset);
            offset += images[i].Length;
        }
        foreach (byte[] image in images) ico.Write(image);
    }

    private static byte[] Render(int size)
    {
        using var target = new RenderTargetBitmap(new PixelSize(size, size));
        using (DrawingContext g = target.CreateDrawingContext())
        {
            // 32 birimlik tuval. Küçük boyutta hale, kapak ve şerit bulanıklaşır: yalnız kule ve ışın kalır.
            bool small = size < 32;
            var ground = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#0D2436"), 0), new GradientStop(Color.Parse("#24506A"), 0.6), new GradientStop(Color.Parse("#7D6478"), 1) },
            };
            Color gold = Color.Parse("#FFC04D"), light = Color.Parse("#FFFBE9");
            IBrush cream = new SolidColorBrush(Color.Parse("#F4E6CF")), cap = new SolidColorBrush(Color.Parse("#0A1D29"));
            using (g.PushTransform(Matrix.CreateScale(size / 32.0, size / 32.0)))
            using (g.PushClip(new RoundedRect(new Rect(0, 0, 32, 32), 7)))
            {
                g.FillRectangle(ground, new Rect(0, 0, 32, 32));
                g.DrawGeometry(cap, null, Geometry.Parse("M0 28C8 26 20 26 32 29V32H0Z"));
                if (small)
                {
                    g.DrawGeometry(new SolidColorBrush(gold), null, Geometry.Parse("M12 9L32 4V18L12 13Z"));
                    g.DrawGeometry(cream, null, Geometry.Parse("M8 14H14L16 28H6Z"));
                    g.FillRectangle(new SolidColorBrush(light), new Rect(8, 8, 6, 6));
                    g.DrawGeometry(cream, null, Geometry.Parse("M6 8L11 3L16 8Z"));
                }
                else
                {
                    g.DrawEllipse(new RadialGradientBrush { GradientStops = { new GradientStop(new Color(170, gold.R, gold.G, gold.B), 0), new GradientStop(new Color(0, gold.R, gold.G, gold.B), 1) } },
                        null, new Point(11, 10.5), 11, 11);
                    g.DrawGeometry(new SolidColorBrush(gold), null, Geometry.Parse("M12 9.2L32 5V16L12 11.8Z"));
                    g.DrawGeometry(new SolidColorBrush(light), null, Geometry.Parse("M12 9.9L32 8.6V12.4L12 11.1Z"));
                    g.DrawGeometry(cream, null, Geometry.Parse("M8.3 14H13.7L15.4 28H6.6Z"));
                    g.DrawGeometry(new SolidColorBrush(Color.Parse("#D9603F")), null, Geometry.Parse("M7.8 18H14.2L14.7 22H7.3Z"));
                    g.DrawRectangle(cap, null, new Rect(6.6, 12.8, 8.8, 1.4), 0.6, 0.6);
                    g.FillRectangle(new SolidColorBrush(light), new Rect(8.6, 8, 4.8, 4.8));
                    g.DrawGeometry(cap, null, Geometry.Parse("M7 8.2L11 4L15 8.2Z"));
                }
            }
        }
        using var stream = new MemoryStream();
        target.Save(stream);
        return stream.ToArray();
    }
}
