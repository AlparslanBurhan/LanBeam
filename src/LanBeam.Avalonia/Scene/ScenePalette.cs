using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using LanBeam.Core.Network;

namespace LanBeam.Ui.Scene;

/// <summary>Sahnenin renkleri; toprağın üstündeki arayüzün renkleri Services/Look.cs içindedir.</summary>
public sealed record ScenePalette
{
    public required Color SkyTop { get; init; }
    public required Color SkyMid { get; init; }
    public required Color SkyLow { get; init; }
    public required Color SkyEdge { get; init; }
    public required Color Sun { get; init; }
    public required Color Hill { get; init; }
    public required Color SeaTop { get; init; }
    public required Color SeaDeep { get; init; }
    public required Color Land { get; init; }
    public required Color Ink { get; init; }
    public required Color InkDim { get; init; }
    public required Color Tower { get; init; }
    public Color Band { get; init; } = Color.Parse("#D9603F");
    public required Color Cap { get; init; }
    public required Color Usb { get; init; }
    public required Color UsbNetwork { get; init; }
    public required Color Ethernet { get; init; }
    public required Color WiFi { get; init; }
    public required Color OtherLink { get; init; }
    public required Color Core { get; init; }
    /// <summary>Arayan ışık; açık gökyüzünde beyaz görünmediği için gündüz kehribardır.</summary>
    public required Color Seek { get; init; }

    public Color LinkColor(LinkKind kind) => kind switch
    {
        LinkKind.Usb4 => Usb,
        LinkKind.UsbNetwork => UsbNetwork,
        LinkKind.Ethernet => Ethernet,
        LinkKind.WiFi => WiFi,
        _ => OtherLink,
    };

    /// <summary>Çizilen alanın ortasından kenarına giden gradyan.</summary>
    public static IBrush Radial(IReadOnlyList<ImmutableGradientStop> stops, double opacity = 1)
    {
        var half = new RelativeScalar(0.5, RelativeUnit.Relative);
        return new ImmutableRadialGradientBrush(stops, opacity, radiusX: half, radiusY: half);
    }

    public static readonly ScenePalette Dusk = new()
    {
        SkyTop = Color.Parse("#0D2436"), SkyMid = Color.Parse("#24506A"), SkyLow = Color.Parse("#7D6478"), SkyEdge = Color.Parse("#EDA172"),
        Sun = Color.Parse("#FFD9A0"), Hill = Color.Parse("#1F4358"), SeaTop = Color.Parse("#A8705C"), SeaDeep = Color.Parse("#17384A"),
        Land = Color.Parse("#0A1D29"), Ink = Color.Parse("#FDF3E1"), InkDim = Color.Parse("#D2DEE0"),
        Tower = Color.Parse("#F4E6CF"), Cap = Color.Parse("#132C3A"), Core = Color.Parse("#FFFBE9"), Seek = Color.Parse("#FFFBE9"),
        Usb = Color.Parse("#FFC04D"), UsbNetwork = Color.Parse("#C6E36B"), Ethernet = Color.Parse("#6FE3C2"),
        WiFi = Color.Parse("#A9C0FF"), OtherLink = Color.Parse("#C3D2D6"),
    };

    public static readonly ScenePalette Day = new()
    {
        SkyTop = Color.Parse("#A9D6DC"), SkyMid = Color.Parse("#DFE9D6"), SkyLow = Color.Parse("#F3E3B8"), SkyEdge = Color.Parse("#FFD094"),
        Sun = Color.Parse("#FFF7DD"), Hill = Color.Parse("#D79F7D"), SeaTop = Color.Parse("#F0B98A"), SeaDeep = Color.Parse("#4F8A8F"),
        Land = Color.Parse("#0D2B33"), Ink = Color.Parse("#0D2B33"), InkDim = Color.Parse("#254850"),
        Tower = Color.Parse("#FFF3DC"), Cap = Color.Parse("#173D47"), Core = Color.Parse("#FFFDF0"), Seek = Color.Parse("#FFB13B"),
        Usb = Color.Parse("#F29A1F"), UsbNetwork = Color.Parse("#5E8A12"), Ethernet = Color.Parse("#0B8F74"),
        WiFi = Color.Parse("#4A5FD0"), OtherLink = Color.Parse("#4B6870"),
    };
}
