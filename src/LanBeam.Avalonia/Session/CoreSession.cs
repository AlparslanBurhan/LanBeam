using LanBeam.Core;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Transfer;
using LanBeam.Ui.Services;

namespace LanBeam.Ui.Session;

public sealed class CoreSession : ILanSession
{
    /// <summary>TransferAdded, Node.Send dönmeden aynı iş parçacığında gelir; hedefi buradan öğrenir.</summary>
    [ThreadStatic] private static string? _sendingTo;

    public CoreSession(LanBeamNode node)
    {
        Node = node;
        node.LinksChanged += () => LinksChanged?.Invoke();
        node.Discovery.DeviceUpdated += d => DeviceUpdated?.Invoke(d);
        node.Discovery.DeviceLost += id => DeviceLost?.Invoke(id);
        node.TransferAdded += h => TransferAdded?.Invoke(new CoreTransfer(h, _sendingTo));
        node.Listener.PairingStarted += p => PairingStarted?.Invoke(p);
        node.Listener.OfferReceived += o => OfferReceived?.Invoke(o);
    }

    public LanBeamNode Node { get; }
    public bool IsDemo => false;
    public IReadOnlyList<LocalLink> Links => Node.Links;

    public event Action? LinksChanged;
    public event Action<DeviceInfo>? DeviceUpdated;
    public event Action<string>? DeviceLost;
    public event Action<ITransfer>? TransferAdded;
    public event Action<PairingPrompt>? PairingStarted;
    public event Action<IncomingOffer>? OfferReceived;

    public void Start() => Node.Start();

    public void Send(DeviceInfo device, IReadOnlyList<string> paths)
    {
        _sendingTo = device.DeviceId;
        try { Node.Send(device, paths, new UiSendInteraction()); }
        finally { _sendingTo = null; }
    }

    public Task<IReadOnlyList<DiagnosticItem>> DiagnoseAsync(CancellationToken ct = default) => Node.DiagnoseAsync(ct);

    public void Dispose() => Node.Dispose();

    private sealed class CoreTransfer : ITransfer
    {
        private readonly TransferHandle _handle;

        public CoreTransfer(TransferHandle handle, string? peerDeviceId)
        {
            _handle = handle;
            PeerDeviceId = peerDeviceId;
            handle.Changed += _ => Changed?.Invoke();
        }

        public event Action? Changed;

        public TransferDirection Direction => _handle.Direction;
        public string DisplayName => _handle.DisplayName;
        public string PeerName => _handle.PeerName;
        public string? PeerDeviceId { get; }
        public string? ContentKey => _handle.ContentKey;
        public long TotalBytes => _handle.TotalBytes;
        public int FileCount => _handle.FileCount;
        public long BytesTransferred => _handle.BytesTransferred;
        public TransferState State => _handle.State;
        public string? FailureReason => _handle.FailureReason;
        public IReadOnlyList<LaneShare> Lanes =>
            [.. _handle.Lanes.Select(l => new LaneShare(l.Path, l.BytesTransferred, l.IsUp))];
        public bool CanPause => _handle.CanPause;
        public bool CanResume => _handle.CanResume;
        public bool CanCancel => _handle.CanCancel;
        public void Pause() => _handle.Pause();
        public void Resume() => _handle.Resume();
        public void Cancel() => _handle.Cancel();
    }
}
