using System.Collections.ObjectModel;
using Avalonia.Media;
using LanBeam.Core.Network;
using LanBeam.Core.Transfer;
using LanBeam.Ui.Controls;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
using LanBeam.Ui.Session;

namespace LanBeam.Ui.ViewModels;

/// <summary>Işının altındaki tek bir yol: tür, arayüz, hız ve durumu.</summary>
public sealed record PathRow(LinkKind Kind, string Name, string Adapter, string Speed, string State, bool IsActive, bool IsBroken)
{
    public BeamLane Sample => new(Kind, IsActive, IsBroken);
    public bool IsDimmed => !IsActive;
}

/// <summary>Ana ekrandaki ışın hattı: seçili cihaz, kullanılan yollar ve varsa süren aktarım.</summary>
public sealed class StageViewModel(MainViewModel main) : ObservableObject
{
    public DeviceItemViewModel? Device { get; private set; }
    public bool HasDevice => Device is not null;
    public bool IsEmpty => Device is null;

    public IReadOnlyList<BeamLane> Lanes { get; private set; } = [];
    public BeamFlow Flow { get; private set; }
    public LinkKind MainKind { get; private set; }
    /// <summary>Işığın vurduğu cihaz halkaları.</summary>
    public IBrush NodeBrush => LinkPalette.BrushOf(MainKind);
    public string Headline { get; private set; } = "";
    public string Subline { get; private set; } = "";
    public string Detail { get; private set; } = "";
    public bool HasDetail => Detail.Length > 0;
    public string DropText { get; private set; } = "";
    public ObservableCollection<PathRow> Paths { get; } = [];

    public void Refresh()
    {
        Device = main.SelectedDevice;
        if (Device is null)
        {
            (Lanes, Flow, Headline, Subline, Detail, DropText, MainKind) = ([], BeamFlow.None, "", "", "", "", LinkKind.Unknown);
            Paths.Clear();
            RaiseAll();
            return;
        }

        TransferItemViewModel? transfer = main.Transfers.FirstOrDefault(t => t.IsMoving && main.DeviceOf(t.Transfer) == Device)
            ?? main.Transfers.FirstOrDefault(t => t.IsActive && main.DeviceOf(t.Transfer) == Device);
        IReadOnlyList<LaneShare> shares = transfer?.Transfer.Lanes ?? [];

        List<PathRow> rows;
        if (shares.Count > 0)
        {
            rows = [.. shares.Select(l => Row(l.Path, l.IsUp,
                !l.IsUp ? Loc.Get("Str_PathDown")
                : transfer!.LaneSpeed(l) is > 0 and var speed ? Format.Speed(speed)
                : Loc.Get("Str_PathInUse"), broken: !l.IsUp))];
            // Aktarımın dışında kalan canlı yollar yedekte görünür.
            rows.AddRange(Device.Paths
                .Where(p => shares.All(l => l.Path.Local.InterfaceId != p.Local.InterfaceId)).DistinctBy(p => p.Local.InterfaceId)
                .Select(p => Row(p, false, Loc.Get("Str_PathStandby"))));
        }
        else
        {
            IReadOnlyList<DevicePath> planned = PathSelector.Select(Device.Paths, main.PathMode);
            rows = [.. planned.Select(p => Row(p, true, Loc.Get("Str_PathWillUse")))];
            rows.AddRange(Device.Paths
                .Where(p => planned.All(u => u.Local.InterfaceId != p.Local.InterfaceId)).DistinctBy(p => p.Local.InterfaceId)
                .Select(p => Row(p, false, Loc.Get("Str_PathStandby"))));
        }
        Paths.ReplaceWith(rows);

        List<PathRow> active = [.. rows.Where(r => r.IsActive)];
        // Yol bilgisi yoksa (eski sürüm ya da henüz ölçülmemiş) türü bilinmeyen tek hat çizilir.
        List<BeamLane> lanes = [.. rows.Where(r => r.IsActive || r.IsBroken).Select(r => r.Sample)];
        if (lanes.Count == 0) lanes.Add(new BeamLane(LinkKind.Unknown));
        if (!lanes.SequenceEqual(Lanes)) Lanes = lanes;
        MainKind = active.Count > 0 ? active[0].Kind : LinkKind.Unknown;

        string names = active.Count switch
        {
            0 => Format.LinkName(LinkKind.Unknown),
            1 => active[0].Name,
            _ => string.Join(" + ", active.Select(r => Format.LinkShort(r.Kind))),
        };

        bool moving = transfer?.IsMoving == true;
        Flow = !moving ? BeamFlow.None : transfer!.IsSend ? BeamFlow.Out : BeamFlow.In;
        if (moving && transfer!.SpeedText.Length > 0)
        {
            Headline = transfer.SpeedText;
            Subline = names;
            Detail = $"{transfer.Title}  ·  {transfer.PercentText}  ·  {transfer.EtaText}";
        }
        else
        {
            Headline = names;
            string speed = active.Count == 1 ? active[0].Speed : "";
            string via = Loc.Get(active.Count > 1 ? "Str_ViaBoth" : MainKind == LinkKind.Usb4 ? "Str_ViaDirect" : "Str_ViaNetwork");
            Subline = speed.Length > 0 ? $"{speed}  ·  {via}" : via;
            Detail = transfer is null ? "" : $"{transfer.Title}  ·  {transfer.StateText}";
        }
        DropText = Loc.Format("Str_DropHereFormat", Device.Name);
        RaiseAll();
    }

    private static PathRow Row(DevicePath path, bool active, string state, bool broken = false) =>
        new(path.Local.Kind, Format.LinkName(path.Local.Kind), path.Local.Name,
            Format.LinkSpeed(path.Local.SpeedBitsPerSecond), state, active, broken);
}
