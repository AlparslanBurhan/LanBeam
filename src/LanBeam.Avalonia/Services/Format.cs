using LanBeam.Core.Network;
using LanBeam.Ui.Localization;

namespace LanBeam.Ui.Services;

public static class Format
{
    private const double Mb = 1024.0 * 1024, Gb = Mb * 1024;

    private static string Num(double value, string format) => value.ToString(format, Loc.Culture);

    public static string Bytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{Num(bytes / 1024.0, "0.#")} KB",
        < 1024L * 1024 * 1024 => $"{Num(bytes / Mb, "0.#")} MB",
        _ => $"{Num(bytes / Gb, "0.##")} GB",
    };

    public static string Speed(double bytesPerSecond)
    {
        (string value, string unit) = SpeedParts(bytesPerSecond);
        return $"{value} {unit}";
    }

    public static (string Value, string Unit) SpeedParts(double bytesPerSecond) => bytesPerSecond >= 1000 * Mb
        ? (Num(bytesPerSecond / Gb, "0.00"), Loc.Get("Str_SpeedGb"))
        : (Num(bytesPerSecond / Mb, bytesPerSecond >= 100 * Mb ? "0" : "0.#"), Loc.Get("Str_SpeedMb"));

    /// <summary>"USB4, Ethernet ve Wi-Fi"</summary>
    public static string List(IReadOnlyList<string> items) => items.Count < 2
        ? string.Concat(items) : Loc.Format("Str_AndFormat", string.Join(", ", items.SkipLast(1)), items[^1]);

    /// <summary>Bağlantının bildirilen hızı; kabloların ve kutuların üstünde yazdığı birimle. Bilinmiyorsa boş.</summary>
    public static string LinkSpeed(long bitsPerSecond) => bitsPerSecond switch
    {
        <= 0 => "",
        < 1_000_000_000 => $"{Num(bitsPerSecond / 1e6, "0")} Mb/s",
        _ => $"{Num(bitsPerSecond / 1e9, "0.#")} Gb/s",
    };

    public static string Percent(double fraction) =>
        Loc.Format("Str_PercentFormat", Num(Math.Floor(Math.Clamp(fraction, 0, 1) * 100 + 1e-6), "0"));

    public static string LinkName(LinkKind kind) => Loc.Get($"Str_Link_{kind}");
    public static string LinkShort(LinkKind kind) => Loc.Get($"Str_LinkShort_{kind}");

    public static string Eta(long remainingBytes, double bytesPerSecond)
    {
        if (bytesPerSecond < 1) return "—";
        return Duration((long)Math.Round(remainingBytes / bytesPerSecond));
    }

    public static string Duration(long seconds)
    {
        string sec = Loc.Get("Str_Sec"), min = Loc.Get("Str_Min"), hour = Loc.Get("Str_Hour");
        if (seconds < 60) return $"{seconds} {sec}";
        if (seconds < 3600) return $"{seconds / 60} {min} {seconds % 60} {sec}";
        return $"{seconds / 3600} {hour} {seconds % 3600 / 60} {min}";
    }
}
