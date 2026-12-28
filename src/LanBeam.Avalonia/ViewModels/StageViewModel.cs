using LanBeam.Core.Network;
using LanBeam.Core.Transfer;
using LanBeam.Ui.Controls;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Scene;
using LanBeam.Ui.Services;
using LanBeam.Ui.Session;

namespace LanBeam.Ui.ViewModels;

/// <summary>Altlıktaki tek bir hat: türü ve hızı ya da "Koptu".</summary>
public sealed record StageLane(LinkKind Kind, string Name, string Value, bool IsBroken)
{
    public bool IsFine => !IsBroken;
}

/// <summary>
/// Gönder ekranı. Sahnenin varacağı durumu (<see cref="Scene"/>) ve altlıktaki metinleri üretir. Altlık
/// animasyonu beklemez: cihaz görülür görülmez düğmeler çalışır.
/// </summary>
public sealed class StageViewModel(MainViewModel main) : ObservableObject
{
    private TransferItemViewModel? _last, _dismissed;
    private TransferItemViewModel? _transfer;

    public SceneState Scene { get; private set; } = new();
    public event Action? SceneChanged;

    public bool IsEmpty { get; private set; } = true;
    public bool IsReady { get; private set; }
    public bool IsSilent { get; private set; }
    /// <summary>Cihaz görünmüyor, bu bilgisayarda USB4 kablosu takılı ve kablodan başka cihaz da gelmiyor.</summary>
    public bool HasCableHint { get; private set; }
    public string SilentHint { get; private set; } = "";

    public TransferItemViewModel? Transfer { get => _transfer; private set => Set(ref _transfer, value); }
    public bool HasTransfer => Transfer is not null;
    /// <summary>Aktarım bitti; sonucu, kullanıcı geçene ya da yenisi başlayana kadar durur.</summary>
    public bool IsOver { get; private set; }
    /// <summary>Durdurulabilecek bir şey kalmadı: sonuç kapatılıp yeni gönderime geçilebilir.</summary>
    public bool CanDismiss => Transfer is { IsActive: false };
    public bool IsFailed => IsOver && Transfer?.IsFailed == true;
    public bool HasBar => !IsFailed;
    public string ResultText { get; private set; } = "";
    /// <summary>Aktarımın neden durduğu; varsa hat satırının yerine tam genişlikte yazılır.</summary>
    public string Reason { get; private set; } = "";
    public bool HasReason => Reason.Length > 0;
    public IReadOnlyList<StageLane> Lanes { get; private set; } = [];

    /// <summary>Uzak tepelere sığmayan cihaz sayısı ("+2").</summary>
    public string MoreText { get; private set; } = "";
    public bool HasMore => MoreText.Length > 0;
    public bool HasChoices => main.Devices.Count > 1 || main.HasAbsent;

    /// <summary>Biten aktarımın sonucunu kapatır.</summary>
    public void Dismiss()
    {
        _dismissed = _last;
        Refresh();
    }

    public void Refresh()
    {
        DeviceItemViewModel? device = main.SelectedDevice;
        TransferItemViewModel? live = device is null ? null
            : main.Transfers.Where(t => (t.IsActive || IsPausedByPeer(t)) && t != _dismissed && t.Transfer.PeerDeviceId == device.DeviceId).OrderByDescending(t => t.IsMoving).FirstOrDefault();
        if (live is not null) _last = live;
        bool keepsResult = live is null && _last is not null && _last != _dismissed && _last.Transfer.PeerDeviceId == device?.DeviceId &&
                           _last.Transfer.State != TransferState.Cancelled && main.Transfers.Contains(_last);
        TransferItemViewModel? shown = live ?? (keepsResult ? _last : null);

        IsOver = keepsResult;
        IsEmpty = device is null;
        IsSilent = device is { IsOnline: false } && shown is null;
        IsReady = device is { IsOnline: true } && shown is null;
        HasCableHint = IsSilent && main.Session.Links.Any(l => l.Kind == LinkKind.Usb4) &&
                       !main.Devices.Any(d => d.Paths.Any(p => p.Local.Kind == LinkKind.Usb4));
        SilentHint = Loc.Get(HasCableHint ? "Str_SilentCableTitle" : "Str_SilentTitle");
        ResultText = shown is null ? "" : Loc.Get(shown.IsCompleted ? "Str_StateCompleted"
            : shown.Transfer.State == TransferState.Rejected ? "Str_StateRejected" : "Str_NotCompleted");
        Reason = shown is null ? "" : IsPausedByPeer(shown) ? shown.StateText
            : shown.Transfer.Failure is { } failure && shown.Transfer.State is not (TransferState.Transferring or TransferState.Completed)
                ? Loc.Describe(failure) : "";
        Lanes = shown is null ? [] : [.. shown.Transfer.Lanes.Select(l => new StageLane(l.Path.Local.Kind, Format.LinkShort(l.Path.Local.Kind),
            IsBroken(shown, l) ? Loc.Get("Str_PathDown") : shown.LaneSpeed(l) is > 0 and var speed ? Format.Speed(speed) : Format.Bytes(l.Bytes), IsBroken(shown, l)))];

        DeviceItemViewModel[] far = [.. main.Devices.Where(d => d != device)];
        MoreText = far.Length > 3 ? $"+{far.Length - 3}" : "";

        Transfer = shown;
        Scene = new SceneState
        {
            Peer = device is null ? null : new ScenePeer(device.DeviceId, device.Name),
            IsLit = device is not null && (device.IsOnline || live?.IsMoving == true),
            Lanes = device is null ? [] : SceneLanes(device, live),
            Flow = live?.IsMoving != true ? 0 : live.IsSend ? 1 : -1,
            Sun = live is not null ? live.Progress : shown?.IsCompleted == true ? 1 : 0,
            Done = keepsResult && _last!.IsCompleted ? _last : null,
            Far = [.. far.Take(3).Select(d => new ScenePeer(d.DeviceId, d.Name))],
            Head = HeadOf(device, live, shown),
        };
        RaiseAll();
        SceneChanged?.Invoke();
    }

    /// <summary>Alıcıda duraklatılmış oturum: iptal edilecek bir şeyi yok ama gönderen devam edince sürer.</summary>
    private static bool IsPausedByPeer(TransferItemViewModel t) => !t.IsSend && t.Transfer.State == TransferState.Paused;

    /// <summary>Duraklatınca ve bitince kapanan bağlantılar kopmuş sayılmaz.</summary>
    private static bool IsBroken(TransferItemViewModel t, LaneShare lane) =>
        t.Transfer.State == TransferState.Reconnecting || (t.IsMoving && !lane.IsUp);

    /// <summary>Boşta yalnız en iyi yol; aktarımda kullanılan bütün hatlar.</summary>
    private static IReadOnlyList<SceneLane> SceneLanes(DeviceItemViewModel device, TransferItemViewModel? live)
    {
        SceneLane Of(DevicePath p, bool broken) => new($"{device.DeviceId}|{p.Local.InterfaceId}|{p.RemoteAddress}", p.Local.Kind, broken);

        if (live?.Transfer.Lanes is { Count: > 0 } shares)
            return [.. shares.OrderBy(l => l.Path.Local.Kind == LinkKind.Usb4 ? 0 : 1).Select(l => Of(l.Path, IsBroken(live, l)))];
        bool broken = live?.Transfer.State == TransferState.Reconnecting;
        // Yolu bilinmeyen cihaz (eski sürüm): türü belirsiz tek hat.
        return device.Paths.Count > 0 ? [Of(device.Paths[0], broken)] : [new SceneLane(device.DeviceId, LinkKind.Unknown, broken)];
    }

    private SceneHead HeadOf(DeviceItemViewModel? device, TransferItemViewModel? live, TransferItemViewModel? shown)
    {
        if (device is null) return Text("search", Loc.Get("Str_SearchingDevices"), "");
        if (live is not null)
        {
            if (live.IsMoving && live.BytesPerSecond > 0)
            {
                (string value, string unit) = Format.SpeedParts(live.BytesPerSecond);
                // Hareket kapalıyken akışın yönünü ışın anlatamaz.
                string sub = Look.IsMotionOn ? live.EtaText : $"{Loc.Get(live.IsSend ? "Str_Sending" : "Str_Receiving")} · {live.EtaText}";
                return new SceneHead("speed", value, unit, sub, true);
            }
            // Hız ölçülene kadarki yarım saniyede önceki başlık durur; "Onay bekleniyor" gibi geçmiş bir durum hariç.
            string last = Scene.Peer?.Id == device.DeviceId ? Scene.Head.Key : "state:";
            if (live.IsMoving && (!last.StartsWith("state:") || last == $"state:{TransferState.Connecting}")) return Scene.Head;
            TransferState state = live.IsMoving ? TransferState.Connecting : live.Transfer.State;
            return Text($"state:{state}", Loc.Get($"Str_Stage_{state}"), state switch
            {
                TransferState.WaitingApproval => Loc.Format("Str_Stage_WaitingHintFormat", device.Name),
                TransferState.Pairing => Loc.Format("Str_Stage_PairingHintFormat", device.Name),
                TransferState.Paused => live.BytesText,
                _ => "",
            });
        }
        if (shown?.IsCompleted == true)
            return new SceneHead("done", Format.Bytes(shown.Transfer.TotalBytes), "",
                Loc.Format("Str_TookFormat", Format.Duration(Math.Max(1, (long)Math.Round(shown.Elapsed.TotalSeconds)))), true);
        if (!device.IsOnline)
            return Text($"silent:{device.DeviceId}", Loc.Format("Str_SilentFormat", device.Name), HasCableHint ? Loc.Get("Str_CablePlugged") : "");
        string speed = device.Paths.Count > 0 ? Format.LinkSpeed(PathSpeed(device.Paths[0])) : "";
        return Text($"idle:{device.DeviceId}:{device.BestKind}", Format.LinkName(device.BestKind),
            speed.Length > 0 ? Loc.Format("Str_LineSpeedFormat", speed) : "");
    }

    private static SceneHead Text(string key, string big, string sub) => new(key, big, "", sub, false);

    /// <summary>İki ucun bildirdiği hızın düşüğü; karşı uç bildirmediyse bu ucunki.</summary>
    private static long PathSpeed(DevicePath path) => path.RemoteSpeedBitsPerSecond > 0
        ? Math.Min(path.Local.SpeedBitsPerSecond, path.RemoteSpeedBitsPerSecond) : path.Local.SpeedBitsPerSecond;
}
