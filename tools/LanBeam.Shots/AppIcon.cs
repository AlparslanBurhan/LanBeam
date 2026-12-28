using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

/// <summary>Uygulama simgesi: iki cihaz ve aralarındaki ışın. lanbeam.png (512) ve çok boyutlu lanbeam.ico yazar.</summary>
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
            double u = size / 32.0;
            // Küçük boyutta hale ve ince çekirdek bulanıklaşır: yalnız iki nokta ve hat kalır.
            bool small = size < 48;
            var ground = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#22343F"), 0), new GradientStop(Color.Parse("#0F181E"), 1) },
            };
            double inset = small ? 0 : u;
            g.DrawRectangle(ground, null, new Rect(inset, inset, size - 2 * inset, size - 2 * inset), 7 * u, 7 * u);

            Color gold = Color.Parse("#FFCB3D");
            Point left = new(7.5 * u, 16 * u), right = new(24.5 * u, 16 * u);
            if (!small)
                for (int i = 0; i < 24; i++)
                    g.DrawLine(new Pen(new SolidColorBrush(gold, 0.03), (4 + 11 * i / 24.0) * u, lineCap: PenLineCap.Round), left, right);
            g.DrawLine(new Pen(new SolidColorBrush(gold), 4.5 * u), left, right);
            if (!small) g.DrawLine(new Pen(new SolidColorBrush(Color.Parse("#FFF6DC")), 1.6 * u), left, right);
            foreach (Point p in new[] { left, right })
                g.DrawEllipse(Brushes.White, null, p, 4.2 * u, 4.2 * u);
        }
        using var stream = new MemoryStream();
        target.Save(stream);
        return stream.ToArray();
    }
}
