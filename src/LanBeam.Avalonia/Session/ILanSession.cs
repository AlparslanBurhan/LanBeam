using LanBeam.Core;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Transfer;

namespace LanBeam.Ui.Session;

/// <summary>Aktarımın bir yol üzerindeki payı (okunduğu andaki değer).</summary>
public readonly record struct LaneShare(DevicePath Path, long Bytes, bool IsUp);

/// <summary>Arayüzün gördüğü aktarım; Core'da <see cref="TransferHandle"/>, --demo'da sahte.</summary>
public interface ITransfer
{
    TransferDirection Direction { get; }
    string DisplayName { get; }
    string PeerName { get; }
    /// <summary>Gönderimde hedef cihaz; alımda Core bildirmediği için null.</summary>
    string? PeerDeviceId { get; }
    string? ContentKey { get; }
    long TotalBytes { get; }
    int FileCount { get; }
    long BytesTransferred { get; }
    TransferState State { get; }
    string? FailureReason { get; }
    IReadOnlyList<LaneShare> Lanes { get; }
    bool CanPause { get; }
    bool CanResume { get; }
    bool CanCancel { get; }

    void Pause();
    void Resume();
    void Cancel();

    /// <summary>Herhangi bir iş parçacığından, sık tetiklenebilir.</summary>
    event Action? Changed;
}

/// <summary>Arayüz ile çekirdek arasındaki sınır; --demo ağa dokunmadan bunun yerine geçer.</summary>
public interface ILanSession : IDisposable
{
    /// <summary>Ayarlar, güven listesi ve avatar için. Demo'da başlatılmamış, geçici klasörlü bir düğümdür.</summary>
    LanBeamNode Node { get; }
    bool IsDemo { get; }
    IReadOnlyList<LocalLink> Links { get; }

    event Action? LinksChanged;
    event Action<DeviceInfo>? DeviceUpdated;
    event Action<string>? DeviceLost;
    event Action<ITransfer>? TransferAdded;
    event Action<PairingPrompt>? PairingStarted;
    event Action<IncomingOffer>? OfferReceived;

    void Start();
    void Send(DeviceInfo device, IReadOnlyList<string> paths);
    Task<IReadOnlyList<DiagnosticItem>> DiagnoseAsync(CancellationToken ct = default);
}
