using System.Collections.ObjectModel;
using LanBeam.Core.Network;
using LanBeam.Core.Transfer;
using LanBeam.Ui.Controls;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;
using LanBeam.Ui.Session;

namespace LanBeam.Ui.ViewModels;

/// <summary>Aktarımın tek bir yoldaki satırı.</summary>
/// <param name="Value">Hız; hat koptuysa bunun yerine <paramref name="IsUp"/> false olur ve uyarı yazılır.</param>
public sealed record LaneRow(LinkKind Kind, bool IsUp, string Name, string Detail, string Value)
{
    public bool IsDown => !IsUp;
}

public sealed class TransferItemViewModel : ObservableObject
{
    /// <summary>Anlık sıçramaları yumuşatan hız ölçümü (üstel kayan ortalama).</summary>
    private sealed class Meter
    {
        private long _last;
        public double Speed { get; private set; }
        public void Reset(long bytes) => (_last, Speed) = (bytes, 0);
        public void Add(long bytes, double seconds)
        {
            double instant = Math.Max(0, bytes - _last) / seconds;
            Speed = Speed <= 0 ? instant : Speed * 0.6 + instant * 0.4;
            _last = bytes;
        }
    }

    private readonly Meter _total = new();
    private readonly Dictionary<(string, string), Meter> _laneMeters = [];
    private DateTimeOffset _lastTick = DateTimeOffset.Now;
    private bool _measuring;

    public TransferItemViewModel(ITransfer transfer)
    {
        Transfer = transfer;
        CancelCommand = new RelayCommand(Transfer.Cancel);
        PauseCommand = new RelayCommand(Transfer.Pause);
        ResumeCommand = new RelayCommand(Transfer.Resume);
        Refresh();
    }

    public ITransfer Transfer { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand PauseCommand { get; }
    public RelayCommand ResumeCommand { get; }

    public ObservableCollection<LaneRow> Lanes { get; } = [];
    public IReadOnlyList<Segment> Segments { get; private set; } = [];

    public string Title => Transfer.DisplayName;
    public bool IsSend => Transfer.Direction == TransferDirection.Send;
    public string PeerText => Loc.Format(IsSend ? "Str_ReceiverFormat" : "Str_SenderFormat", Transfer.PeerName);

    public double Progress => Transfer.TotalBytes <= 0 ? 0 : Math.Min(1, (double)Transfer.BytesTransferred / Transfer.TotalBytes);
    public string PercentText => Transfer.TotalBytes > 0 ? Format.Percent(Progress) : "";
    public string BytesText => Transfer.TotalBytes > 0
        ? $"{Format.Bytes(Transfer.BytesTransferred)} / {Format.Bytes(Transfer.TotalBytes)}"
        : Format.Bytes(Transfer.BytesTransferred);

    public bool IsMoving => Transfer.State == TransferState.Transferring;
    /// <summary>
    /// Canlı yolların toplamı: bir yol kopunca eski hızın ortalaması değil, kalan yolların hızı görünür.
    /// Yol bilgisi yoksa toplam sayaç.
    /// </summary>
    public double BytesPerSecond => !IsMoving ? 0 : Transfer.Lanes is { Count: > 0 } lanes ? lanes.Sum(LaneSpeed) : _total.Speed;
    /// <summary>Hız ölçülene kadar "0 MB/sn" yerine boş.</summary>
    public string SpeedText => BytesPerSecond > 0 ? Format.Speed(BytesPerSecond) : "";
    /// <summary>Kalan süre; disk bekletirken hız anlamını yitirdiği için yerine nedeni.</summary>
    public string EtaText => IsMoving && Transfer.IsWaitingForDisk ? Loc.Get(IsSend ? "Str_PeerDiskWait" : "Str_DiskWait")
        : BytesPerSecond > 0
        ? Loc.Format("Str_RemainingFormat", Format.Eta(Transfer.TotalBytes - Transfer.BytesTransferred, BytesPerSecond)) : "";

    public bool IsActive => Transfer.CanCancel;
    public bool IsFinished => !Transfer.CanCancel;
    public bool CanPause => Transfer.CanPause;
    public bool CanResume => Transfer.CanResume;
    public bool IsCompleted => Transfer.State == TransferState.Completed;
    public bool IsFailed => Transfer.State is TransferState.Failed or TransferState.Rejected;

    public string StateText => Transfer.State switch
    {
        TransferState.Connecting => Loc.Get("Str_StateConnecting"),
        TransferState.Pairing => Loc.Get("Str_StatePairing"),
        TransferState.WaitingApproval => Loc.Get("Str_StateWaitingApproval"),
        TransferState.Transferring => Loc.Get("Str_StateTransferring"),
        TransferState.Verifying => Loc.Get("Str_StateVerifying"),
        TransferState.Reconnecting when Transfer.Failure?.Code == TransferFailureCode.ConnectionLost => Loc.Get("Str_StateReconnecting"),
        TransferState.Reconnecting => WithReason("Str_StateReconnecting"),
        TransferState.Paused when !IsSend => Loc.Get("Str_StatePeerPaused"),
        TransferState.Paused => WithReason("Str_StatePaused"),
        TransferState.Completed => Loc.Get("Str_StateCompleted"),
        TransferState.Rejected => WithReason("Str_StateRejected"),
        TransferState.Cancelled => Loc.Get("Str_StateCancelled"),
        TransferState.Failed => Loc.Format("Str_StateFailedFormat", Transfer.Failure is { } f ? Loc.Describe(f) : Loc.Get("Str_Unknown")),
        _ => Transfer.State.ToString(),
    };

    private string WithReason(string key) => Transfer.Failure is { } failure
        ? Loc.Format(key + "Format", Loc.Describe(failure)) : Loc.Get(key);

    /// <summary>Verinin aktığı toplam süre; duraklamalar sayılmaz.</summary>
    public TimeSpan Elapsed { get; private set; }

    /// <summary>Yarım saniyede bir: hız ölçümü ve bağlı özellikler.</summary>
    public void Tick()
    {
        DateTimeOffset now = DateTimeOffset.Now;
        Measure((now - _lastTick).TotalSeconds, () => _lastTick = now);
        Refresh();
    }

    /// <param name="seconds">Son ölçümden bu yana geçen süre.</param>
    internal void Measure(double seconds, Action? measured = null)
    {
        IReadOnlyList<LaneShare> lanes = Transfer.Lanes;
        if (_measuring && (seconds > 0.2 || !IsMoving)) Elapsed += TimeSpan.FromSeconds(seconds);
        if (!IsMoving || !_measuring)
        {
            // Devamda atlanan parçalar sayaca bir anda eklenir: hız sayılmasın, ölçüm buradan başlasın.
            _measuring = IsMoving;
            _total.Reset(Transfer.BytesTransferred);
            foreach (LaneShare lane in lanes) MeterOf(lane).Reset(lane.Bytes);
        }
        else if (seconds > 0.2)
        {
            _total.Add(Transfer.BytesTransferred, seconds);
            foreach (LaneShare lane in lanes)
            {
                // Kopuk yolun ölçümü geri gelince baştan başlar.
                if (lane.IsUp) MeterOf(lane).Add(lane.Bytes, seconds);
                else MeterOf(lane).Reset(lane.Bytes);
            }
        }
        else return;
        measured?.Invoke();
    }

    private Meter MeterOf(LaneShare lane)
    {
        var key = (lane.Path.Local.InterfaceId, lane.Path.RemoteAddress);
        if (_laneMeters.TryGetValue(key, out Meter? meter)) return meter;
        meter = new Meter();
        meter.Reset(lane.Bytes);
        return _laneMeters[key] = meter;
    }

    public double LaneSpeed(LaneShare lane) => IsMoving && lane.IsUp ? MeterOf(lane).Speed : 0;

    internal void Refresh()
    {
        IReadOnlyList<LaneShare> lanes = Transfer.Lanes;
        long viaLanes = lanes.Sum(l => l.Bytes), done = Transfer.BytesTransferred;
        double total = Math.Max(1, Transfer.TotalBytes);

        // Yollardan geçmeyen kısım: önceki oturumda tamamlanıp atlanan parçalar.
        // Yeniden gönderilen parçalar yolların toplamını aktarılandan büyük yapabilir: çubuk taşmasın.
        double scale = viaLanes > done && viaLanes > 0 ? (double)done / viaLanes : 1;
        long earlier = Math.Max(0, done - viaLanes);
        var segments = new List<Segment>();
        if (earlier > 0) segments.Add(new Segment(LinkKind.Unknown, earlier / total));
        segments.AddRange(lanes.Select(l => new Segment(l.Path.Local.Kind, l.Bytes * scale / total)));
        Segments = segments;

        var rows = lanes.Select(l =>
        {
            double speed = LaneSpeed(l);
            string detail = string.Join(" · ", new[]
            {
                viaLanes > 0 ? Loc.Format("Str_ShareFormat", Format.Percent(Math.Round((double)l.Bytes / viaLanes, 2))) : "",
                Format.Bytes(l.Bytes),
            }.Where(s => s.Length > 0));
            // Duraklatınca ve bitince kapanan bağlantı kopmuş sayılmaz.
            bool up = l.IsUp || !(IsMoving || Transfer.State == TransferState.Reconnecting);
            return new LaneRow(l.Path.Local.Kind, up, Format.LinkName(l.Path.Local.Kind), detail,
                !up ? Loc.Get("Str_PathDown") : speed > 0 ? Format.Speed(speed) : "");
        }).ToList();
        if (earlier > total * 0.005 && lanes.Count > 0)
            rows.Add(new LaneRow(LinkKind.Unknown, true, Loc.Get("Str_EarlierPart"), Format.Bytes(earlier), ""));
        Lanes.ReplaceWith(rows);

        RaiseAll();
    }
}
