using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using LanBeam.Core.Discovery;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Security;
using LanBeam.Core.Settings;
using LanBeam.Core.Transfer;

namespace LanBeam.Core;

/// <summary>
/// Uygulamanın çekirdeği: ayarlar, kimlik, keşif, dinleyici ve gönderim API'sini bir arada tutar.
/// UI yalnızca bu sınıfla konuşur.
/// </summary>
public sealed class LanBeamNode : IDisposable
{
    public SettingsStore Settings { get; }
    public TrustedDeviceStore TrustedDevices { get; }
    public DiscoveryService Discovery { get; }
    public TransferListener Listener { get; }
    public string CertFingerprint { get; }

    private readonly LinkMonitor _links = new();
    private int? _busyPort;
    private readonly X509Certificate2 _certificate;
    private readonly TransferSender _sender;
    private readonly KeepAwake _keepAwake = new();
    private readonly HashSet<TransferHandle> _busy = [];
    private readonly List<(TransferHandle Handle, string DeviceId, string[] Paths)> _sends = [];

    /// <summary>Yeni bir transfer (gönderim ya da alım) başladı; UI listesine eklenmeli.</summary>
    public event Action<TransferHandle>? TransferAdded;

    /// <summary>Bu bilgisayardaki çalışan arayüzler.</summary>
    public IReadOnlyList<LocalLink> Links => _links.Links;

    /// <summary>Arayüz takıldı, çıktı ya da adresi değişti (herhangi bir iş parçacığından).</summary>
    public event Action? LinksChanged;

    /// <summary>Bağlantı sorunlarını tarar; en önemlisi başta.</summary>
    public async Task<IReadOnlyList<DiagnosticItem>> DiagnoseAsync(CancellationToken ct = default)
    {
        SystemFacts facts = await Task.Run(async () =>
        {
            _links.Refresh();
            return OperatingSystem.IsWindows() ? WindowsFacts.Read()
                : OperatingSystem.IsMacOS() ? await MacFacts.ReadAsync(Links.FirstOrDefault(l => l.Kind == LinkKind.Usb4)?.Name).ConfigureAwait(false)
                : new SystemFacts();
        }, ct).WaitAsync(ct).ConfigureAwait(false);
        return LinkDoctor.Diagnose(Links, Discovery.Devices, facts, _busyPort, OperatingSystem.IsMacOS());
    }

    public LanBeamNode(string? dataDirectory = null) : this(dataDirectory, new TransferTimings()) { }

    internal LanBeamNode(string? dataDirectory, TransferTimings timings)
    {
        Settings = new SettingsStore(dataDirectory);
        AppSettings s = Settings.Current;

        _certificate = CertificateManager.GetOrCreate(Settings.DataDirectory, s.DeviceId);
        CertFingerprint = CertificateManager.GetFingerprint(_certificate);

        TrustedDevices = new TrustedDeviceStore(Settings.DataDirectory);

        _links.Changed += () => LinksChanged?.Invoke();

        Discovery = new DiscoveryService(s.DeviceId, () => Settings.Current.DeviceName,
            s.TcpPort, s.UdpPort, s.MulticastAddress, CertFingerprint, _links);

        Listener = new TransferListener(_certificate, CertFingerprint, TrustedDevices,
            s.DeviceId, () => Settings.Current.DeviceName, () => Settings.Current.StreamCount,
            Path.Combine(Settings.DataDirectory, "partials"), _links)
        {
            Timings = timings,
        };
        Listener.TransferStarted += Track;

        _sender = new TransferSender(_certificate, CertFingerprint, TrustedDevices,
            s.DeviceId, () => Settings.Current.DeviceName, () => Settings.Current.PathMode, _links, timings);
    }

    public void Start()
    {
        int port = Settings.Current.TcpPort;
        try
        {
            Listener.Start(port);
            _busyPort = null;
        }
        catch (SocketException)
        {
            _busyPort = port;
            _links.Start(); // arayüz listesi ve tanı, dinleyici olmadan da çalışsın
            throw;
        }
        Discovery.Start();
    }

    /// <summary>
    /// Gönderimi başlatır ve izleme kolu döndürür. Dosya taraması ve tüm ağ işi arka planda yürür.
    /// </summary>
    public TransferHandle Send(DeviceInfo target, IReadOnlyList<string> paths, ISendInteraction interaction)
    {
        // Aynı içerik aynı cihaza zaten gidiyorsa ikinci kopya açma: iki gönderim alıcıda
        // birbirinin oturumunu kapatıp durur.
        TransferHandle handle;
        bool askAgain;
        lock (_sends)
        {
            // İptal edilenler aynı içerik yeniden gönderilene kadar hatırlanır.
            _sends.RemoveAll(x => x.Handle.IsFinished && x.Handle.State != TransferState.Cancelled);
            askAgain = _sends.RemoveAll(x => x.Handle.IsFinished && x.DeviceId == target.DeviceId && x.Paths.SequenceEqual(paths)) > 0;
            foreach ((TransferHandle active, string deviceId, string[] activePaths) in _sends)
                if (deviceId == target.DeviceId && activePaths.SequenceEqual(paths))
                    return active;

            handle = new TransferHandle
            {
                Direction = TransferDirection.Send,
                DisplayName = FileTreeScanner.DisplayName(paths),
                PeerName = target.Name,
                PeerDeviceId = target.DeviceId,
            };
            _sends.Add((handle, target.DeviceId, paths.ToArray()));
        }
        Track(handle);

        _ = Task.Run(async () =>
        {
            ScannedTree tree;
            try
            {
                tree = FileTreeScanner.Scan(paths);
                handle.TotalBytes = tree.TotalBytes;
                handle.FileCount = tree.Files.Count;
            }
            catch (Exception ex)
            {
                handle.SetState(TransferState.Failed, ex is FileNotFoundException { FileName: { } missing }
                    ? new(TransferFailureCode.SourceMissing, missing) : new(TransferFailureCode.ScanFailed, ex.Message));
                return;
            }

            DeviceInfo Current() => Discovery.Devices.FirstOrDefault(d => d.DeviceId == target.DeviceId) ?? target;
            await _sender.RunAsync(Current, tree, interaction, handle, askAgain).ConfigureAwait(false);
        });

        return handle;
    }

    private void Track(TransferHandle handle)
    {
        handle.Changed += UpdateKeepAwake;
        UpdateKeepAwake(handle);
        TransferAdded?.Invoke(handle);
    }

    /// <summary>Herhangi bir yönde aktif transfer varken uyku engellenir (alıcı uyusa da transfer kopar).</summary>
    private void UpdateKeepAwake(TransferHandle handle)
    {
        lock (_busy)
        {
            bool changed = handle.IsBusy ? _busy.Add(handle) : _busy.Remove(handle);
            if (changed && _busy.Count <= 1)
                _keepAwake.Set(_busy.Count == 1);
        }
    }

    public void Dispose()
    {
        _keepAwake.Dispose();
        Discovery.Dispose();
        Listener.Dispose();
        _links.Dispose();
        _certificate.Dispose();
    }
}
