using Avalonia.Controls;

namespace LanBeam.Ui.Views;

public sealed record LicenseLine(string Text, bool IsTitle);

/// <summary>LanBeam'in ve birlikte dağıtılan bileşenlerin lisans metinleri (derlemeye gömülü).</summary>
public partial class LicensesWindow : DialogWindow
{
    protected override bool ClosesOnEscape => true;

    public LicensesWindow()
    {
        InitializeComponent();
        SizeToContent = SizeToContent.Manual;
        (Width, Height, MinWidth, MinHeight) = (760, 620, 480, 320);
        CanResize = true;
        Topmost = false;
        Lines.ItemsSource = Read("LICENSE").Append(new LicenseLine("", false)).Concat(Read("THIRD-PARTY-NOTICES")).ToList();
        Opened += (_, _) => Page.Focus();
    }

    /// <summary>Bildirim dosyasının başlık ve tablo işaretlerini düz metne çevirir; lisans metinleri (~~~~ arası) olduğu gibi kalır.</summary>
    private static IEnumerable<LicenseLine> Read(string name)
    {
        using var reader = new StreamReader(typeof(LicensesWindow).Assembly.GetManifestResourceStream(name)!);
        bool isLicense = false;
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("~~~~")) isLicense = !isLicense;
            else if (isLicense) yield return new LicenseLine(line, false);
            else if (line.StartsWith('#')) yield return new LicenseLine(line.TrimStart('#', ' '), true);
            else if (line.StartsWith("| ")) yield return new LicenseLine(line.Trim('|', ' ').Replace(" | ", " · "), false);
            else if (!line.StartsWith("|--")) yield return new LicenseLine(line.Replace("[LICENSE](LICENSE)", "LICENSE"), false);
        }
    }
}
