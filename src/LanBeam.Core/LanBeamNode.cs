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

    /// <summary>Bu cihazın yayınlanan avatar etiketi ("preset:N" ya da "img:HASH8").</summary>
    public string AvatarTag { get; private set; } = "";

    /// <summary>Özel avatar fotoğrafının yolu (%APPDATA%\LanBeam\avatar.png).</summary>
    public string CustomAvatarPath => Path.Combine(Settings.DataDirectory, "avatar.png");

    private byte[]? _customAvatarPng;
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

        RefreshAvatar();
        _links.Changed += () => LinksChanged?.Invoke();

        Discovery = new DiscoveryService(s.DeviceId, () => Settings.Current.DeviceName,
            s.TcpPort, s.UdpPort, s.MulticastAddress, CertFingerprint, () => AvatarTag, _links);

        Listener = new TransferListener(_certificate, CertFingerprint, TrustedDevices,
            s.DeviceId, () => Settings.Current.DeviceName, () => Settings.Current.StreamCount,
            Path.Combine(Settings.DataDirectory, "partials"), _links)
        {
            AvatarProvider = () => (AvatarTag, _customAvatarPng),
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
    /// Avatar seçimini ayarlardan ve avatar.png'den yeniden yükler. Yeni etiket bir sonraki
    /// announce ile (≤5 sn) diğer cihazlara yayılır.
    /// </summary>
    public void RefreshAvatar()
    {
        string? id = Settings.Current.AvatarId;

        if (id == "custom" && File.Exists(CustomAvatarPath))
        {
            try
            {
                byte[] png = File.ReadAllBytes(CustomAvatarPath);
                if (png.Length <= AvatarTags.MaxImageBytes)
                {
                    _customAvatarPng = png;
                    AvatarTag = AvatarTags.ForImageBytes(png);
                    return;
                }
            }
            catch (Exception) { }
        }

        _customAvatarPng = null;
        AvatarTag = AvatarTags.TryGetPreset(id, out int preset)
            ? $"preset:{preset}"
            : AvatarTags.DefaultFor(Settings.Current.DeviceId);
    }

    /// <summary>Karşı cihazın özel avatar fotoğrafını çeker (preset kullanıyorsa null).</summary>
    public Task<byte[]?> FetchAvatarAsync(DeviceInfo target, CancellationToken ct = default) =>
        _sender.FetchAvatarAsync(target, ct);

    /// <summary>
    /// Gönderimi başlatır ve izleme kolu döndürür. Dosya taraması ve tüm ağ işi arka planda yürür.
    /// </summary>
    public TransferHandle Send(DeviceInfo target, IReadOnlyList<string> paths, ISendInteraction interaction)
    {
        // Aynı içerik aynı cihaza zaten gidiyorsa ikinci kopya açma: iki gönderim alıcıda
        // birbirinin oturumunu kapatıp durur.
        TransferHandle handle;
        lock (_sends)
        {
            _sends.RemoveAll(x => x.Handle.IsFinished);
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
            await _sender.RunAsync(Current, tree, interaction, handle).ConfigureAwait(false);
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
