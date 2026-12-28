using Avalonia.Threading;
using LanBeam.Core;
using LanBeam.Core.Models;
using LanBeam.Core.Network;
using LanBeam.Core.Protocol;
using LanBeam.Core.Transfer;
using LanBeam.Ui.Localization;
using LanBeam.Ui.Services;

namespace LanBeam.Ui.Session;

/// <summary>
/// --demo: ağa, kayıt defterine ve kullanıcının ayarlarına dokunmadan bütün durumları gösterir.
/// Düğüm geçici klasörde kurulur ve hiç başlatılmaz.
/// </summary>
public sealed class DemoSession : ILanSession
{
    public static readonly string[] Scenarios =
        ["find", "devices", "switch", "transfer", "drop", "receive", "several", "silent", "lost", "fail", "empty"];

    private const string StudioId = "demo-studio", LaptopId = "demo-laptop", MiniId = "demo-mini", OfficeId = "demo-office";

    private static readonly LocalLink Usb4 = new("demo-usb4", "Ethernet 3", "USB4(TM) P2P Network Adapter",
        LinkKind.Usb4, "169.254.18.7", 16, 20_000_000_000);
    private static readonly LocalLink Lan = new("demo-lan", "Ethernet", "2.5GbE Network Controller",
        LinkKind.Ethernet, "192.168.1.20", 24, 2_500_000_000);
    private static readonly LocalLink UsbNet = new("demo-usbnet", "Ethernet 5", "USB 3.0 to Gigabit Ethernet Adapter",
        LinkKind.UsbNetwork, "192.168.7.2", 24, 1_000_000_000);
    private static readonly LocalLink WiFi = new("demo-wifi", "Wi-Fi", "Wi-Fi 6E 160MHz",
        LinkKind.WiFi, "192.168.1.34", 24, 1_200_000_000);
    private static readonly LocalLink Vpn = new("demo-vpn", "Tailscale", "Tailscale Tunnel",
        LinkKind.Virtual, "100.64.0.5", 32, 0);

    private static string T(string tr, string en) => Loc.CurrentLanguage == "en" ? en : tr;

    private readonly List<string> _deviceIds = [];
    private readonly List<DemoTransfer> _transfers = [];
    private readonly DispatcherTimer _clock;
    /// <summary>Senaryonun sıradaki olayları: başlangıçtan beri geçen saniye ve yapılacak iş.</summary>
    private readonly Queue<(double At, Action Do)> _steps = new();
    private double _elapsed;

    /// <summary>Demo hareketi göstermek içindir: sistemde animasyon kapalı olsa da açık başlar. Diske yazılmaz.</summary>
    public UiSettings Look { get; } = new() { Motion = MotionMode.On };

    public DemoSession(string scenario, string? language)
    {
        string dir = Path.Combine(Path.GetTempPath(), "LanBeam-demo");
        Node = new LanBeamNode(dir);
        var s = Node.Settings.Current;
        // Görüntülerde gerçek makine ya da kullanıcı adı geçmesin.
        if (language is not null) s.Language = language;
        Loc.Apply(Loc.Resolve(s.Language));
        s.DeviceName = "Atlas";
        s.DownloadFolder = OperatingSystem.IsWindows() ? T(@"D:\Gelenler", @"D:\Received") : "/Users/Shared/LanBeam";
        s.AlwaysAskDestination = false;
        s.PathMode = PathMode.Auto;
        s.AvatarId = "preset:1";
        Node.Settings.Save();
        Node.RefreshAvatar();
        Node.TrustedDevices.AddOrUpdate(StudioId, T("Stüdyo", "Studio"), new string('A', 64));
        Node.TrustedDevices.AddOrUpdate(LaptopId, T("Dizüstü", "Laptop"), new string('B', 64));
        Node.TrustedDevices.AddOrUpdate(OfficeId, T("Ofis", "Office"), new string('D', 64));
        Node.TrustedDevices.Remove(MiniId);

        Scenario = scenario == "stress" || Scenarios.Contains(scenario) ? scenario : Scenarios[0];
        _clock = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Advance(0.25));
        _clock.Stop(); // bu kurucu zamanlayıcıyı hemen başlatır
    }

    public LanBeamNode Node { get; }
    public bool IsDemo => true;
    public string Scenario { get; private set; }
    public IReadOnlyList<LocalLink> Links { get; private set; } = [];

    public event Action? LinksChanged;
    public event Action<DeviceInfo>? DeviceUpdated;
    public event Action<string>? DeviceLost;
    public event Action<ITransfer>? TransferAdded;
    public event Action<PairingPrompt>? PairingStarted;
    public event Action<IncomingOffer>? OfferReceived;

    public void Start() => Show(Scenario);

    /// <summary>Senaryoyu değiştirir; önceki aktarımlar iptal edilir, cihazlar yeniden kurulur.</summary>
    public void Show(string scenario)
    {
        Scenario = scenario;
        foreach (DemoTransfer t in _transfers) t.Cancel();
        _transfers.Clear();
        foreach (string id in _deviceIds) DeviceLost?.Invoke(id);
        _deviceIds.Clear();
        _steps.Clear();
        _elapsed = 0;

        Links = scenario switch
        {
            "empty" => [Lan],
            "stress" => [Usb4, UsbNet, Lan, WiFi, Vpn],
            _ => [Usb4, Lan, WiFi],
        };
        LinksChanged?.Invoke();

        switch (scenario)
        {
            case "find":
                At(3, AddStudio);
                break;
            case "devices":
                AddAll();
                break;
            case "switch":
                AddAll();
                At(3, () => Pick(LaptopId));
                At(7, () => Pick(StudioId));
                break;
            case "transfer":
                AddStudio();
                DemoTransfer sent = Footage(14.6, 0, TransferState.Connecting);
                At(3, () => Transfer(sent));
                At(3.5, () => sent.Set(TransferState.WaitingApproval));
                At(5, () => sent.Set(TransferState.Transferring));
                break;
            case "drop":
                AddStudio();
                DemoTransfer footage = Footage(240, 0.42);
                Transfer(footage);
                At(4, () =>
                {
                    footage.Drop(0);
                    Add(StudioId, T("Stüdyo", "Studio"), 'A', 3, On(Lan, "192.168.1.41"));
                });
                // Kablo dönünce süren aktarım tek yolda kalır; USB4 aktarım bitince hazır durumda yeniden görünür.
                At(9, AddStudio);
                break;
            case "receive":
                AddStudio();
                Transfer(new DemoTransfer(TransferDirection.Receive, T("Proje arşivi", "Project archive"), T("Stüdyo", "Studio"), StudioId, 240L << 30,
                    [new(On(Usb4, "169.254.10.2"), 1_557L << 20)], 0.4));
                break;
            case "several":
                AddAll();
                DemoTransfer broken = Footage(240, 0.62);
                broken.Drop(0);
                Transfer(new DemoTransfer(TransferDirection.Receive, T("Sunum taslağı.key", "Pitch draft.key"), T("Dizüstü", "Laptop"), LaptopId, 412L << 20,
                    [new(On(WiFi, "192.168.1.52"), 78L << 20)], 1));
                Transfer(new DemoTransfer(TransferDirection.Send, T("Fotoğraflar", "Photos"), T("Dizüstü", "Laptop"), LaptopId, 21L << 30,
                    [new(On(WiFi, "192.168.1.52"), 78L << 20)], 0.31));
                Transfer(broken);
                Pick(StudioId);
                break;
            case "silent":
                AddStudio();
                At(3, () => Lose(StudioId));
                At(11, AddStudio);
                break;
            case "lost":
                AddMini();
                At(3, () => Lose(MiniId));
                break;
            case "fail":
                AddStudio();
                DemoTransfer failing = Footage(240, 0.42);
                Transfer(failing);
                At(4, () => failing.Set(TransferState.Reconnecting, new TransferFailure(TransferFailureCode.ConnectionLost)));
                At(8, () => failing.Set(TransferState.Failed, new TransferFailure(TransferFailureCode.PeerNotResponding)));
                break;
            case "stress":
                // Uzun adlar, çok yol ve çok cihaz: yalnız görüntü üreticide, metinlerin sığdığını denetlemek için.
                string name = T("Muhasebe Departmanı Yedek Bilgisayarı 2", "Accounting Department Backup Computer 2");
                DevicePath[] paths = [On(Usb4, "169.254.10.2"), On(UsbNet, "192.168.7.4"), On(Lan, "192.168.1.41"), On(WiFi, "192.168.1.42")];
                Add(StudioId, name, 'A', 3, paths);
                Add(LaptopId, "PAZARLAMA-DIZUSTU-0123456789", 'B', 4, On(WiFi, "192.168.1.52"));
                Add(MiniId, name, 'C', 5, On(Lan, "192.168.1.60"));
                Add("demo-4", "Toplantı Odası Büyük Ekran", 'E', 1, On(Lan, "192.168.1.61"));
                Add("demo-5", "Kamera 2", 'F', 2, On(WiFi, "192.168.1.62"));
                Add("demo-6", "Yedek", '0', 6, On(WiFi, "192.168.1.63"));
                var many = new DemoTransfer(TransferDirection.Send, "2026-12_cok-uzun-bir-klasor-adi_son-surum_gercekten-son.tar.gz", name, StudioId, 96L << 30,
                    [.. paths.Take(3).Select(p => new DemoLane(p, p.Local.SpeedBitsPerSecond / 13))], 0.4);
                many.Drop(0);
                Transfer(many);
                break;
        }
    }

    private void AddStudio() => Add(StudioId, T("Stüdyo", "Studio"), 'A', 3, On(Usb4, "169.254.10.2"), On(Lan, "192.168.1.41"));
    private void AddMini() => Add(MiniId, T("Salon", "Living room"), 'C', 5, On(Lan, "192.168.1.60"));

    private void AddAll()
    {
        AddStudio();
        Add(LaptopId, T("Dizüstü", "Laptop"), 'B', 4, On(WiFi, "192.168.1.52"));
        AddMini();
    }

    private static DemoTransfer Footage(double gigabytes, double done, TransferState state = TransferState.Transferring) => new(TransferDirection.Send,
        T("Kapadokya çekimleri", "Cappadocia footage"), T("Stüdyo", "Studio"), StudioId, (long)(gigabytes * (1L << 30)),
        [new(On(Usb4, "169.254.10.2"), 1_536L << 20), new(On(Lan, "192.168.1.41"), 246L << 20)], done, state);

    /// <summary>Görüntü üretici: sahnedeki aktarımı istenen duruma getirir.</summary>
    internal void SetTransfer(TransferState state, TransferFailure? failure = null) => _transfers[^1].Set(state, failure);

    internal void WaitForDisk() => _transfers[^1].IsWaitingForDisk = true;

    public void Lose(string id)
    {
        _deviceIds.Remove(id);
        DeviceLost?.Invoke(id);
    }

    private static void Pick(string id)
    {
        if (App.MainVm.Devices.FirstOrDefault(d => d.DeviceId == id) is { } device) App.MainVm.Pick(device);
    }

    private void At(double seconds, Action step)
    {
        _steps.Enqueue((seconds, step));
        if (!Instant) _clock.Start();
    }

    public void Send(DeviceInfo device, IReadOnlyList<string> paths)
    {
        var used = PathSelector.Select(device.Paths, Node.Settings.Current.PathMode);
        Transfer(new DemoTransfer(TransferDirection.Send, Path.GetFileName(paths[0].TrimEnd('\\', '/')), device.Name,
            device.DeviceId, 24L << 30, [.. used.Select(p => new DemoLane(p, p.Local.SpeedBitsPerSecond / 13))], 0));
    }

    public async Task<IReadOnlyList<DiagnosticItem>> DiagnoseAsync(CancellationToken ct = default)
    {
        if (!Instant) await Task.Delay(700, ct);
        return Scenario switch
        {
            "stress" => AllProblems,
            "silent" =>
            [
                new(DiagnosticCodes.NetworkPublic, DiagnosticSeverity.Problem, [Lan.Name], DiagnosticFix.SetNetworkPrivate, Lan.InterfaceId),
                new(DiagnosticCodes.Usb4LinkNoDevice, DiagnosticSeverity.Warning, [Usb4.Name]),
            ],
            not "empty" =>
            [
                new(DiagnosticCodes.Usb4SlowLink, DiagnosticSeverity.Info, [Usb4.Name, "20000000000"]),
                new(DiagnosticCodes.Usb4Ready, DiagnosticSeverity.Ok, [Usb4.Name, "20000000000"]),
            ],
            _ =>
            [
                new(DiagnosticCodes.FirewallMissing, DiagnosticSeverity.Problem, [], DiagnosticFix.AddFirewallRule),
                new(DiagnosticCodes.NoDevices, DiagnosticSeverity.Warning, []),
                new(DiagnosticCodes.Usb4NotSupported, DiagnosticSeverity.Info, []),
            ],
        };
    }

    /// <summary>Bütün tanı kodları bir arada (metinlerin sığdığını görmek için).</summary>
    private static readonly IReadOnlyList<DiagnosticItem> AllProblems =
    [
        new(DiagnosticCodes.PortBusy, DiagnosticSeverity.Problem, ["45655"]),
        new(DiagnosticCodes.NoNetwork, DiagnosticSeverity.Problem, [], DiagnosticFix.OpenNetworkSettings),
        new(DiagnosticCodes.FirewallMissing, DiagnosticSeverity.Problem, [], DiagnosticFix.AddFirewallRule),
        new(DiagnosticCodes.NetworkPublic, DiagnosticSeverity.Problem, [Lan.Name], DiagnosticFix.SetNetworkPrivate, Lan.InterfaceId),
        new(DiagnosticCodes.Usb4Unauthorized, DiagnosticSeverity.Problem, [], DiagnosticFix.OpenPrivacySettings),
        new(DiagnosticCodes.Usb4Blocked, DiagnosticSeverity.Problem, [Usb4.Name], DiagnosticFix.AddFirewallRule, Usb4.InterfaceId),
        new(DiagnosticCodes.Usb4SlowStart, DiagnosticSeverity.Info, ["Thunderbolt Bridge"], DiagnosticFix.FixCableAddress, Usb4.InterfaceId),
        new(DiagnosticCodes.Usb4LinkNoDevice, DiagnosticSeverity.Warning, [Usb4.Name]),
        new(DiagnosticCodes.Usb4NoPeer, DiagnosticSeverity.Warning, []),
        new(DiagnosticCodes.NoDevices, DiagnosticSeverity.Warning, []),
        new(DiagnosticCodes.Usb4SlowLink, DiagnosticSeverity.Info, [Usb4.Name, "20000000000"]),
        new(DiagnosticCodes.LinkLocalConflict, DiagnosticSeverity.Info, [Vpn.Name]),
        new(DiagnosticCodes.Usb4NotSupported, DiagnosticSeverity.Info, []),
        new(DiagnosticCodes.LinkReady, DiagnosticSeverity.Ok, [Lan.Name, "2500000000"]),
        new(DiagnosticCodes.Usb4Ready, DiagnosticSeverity.Ok, [Usb4.Name, "20000000000"]),
    ];

    /// <summary>Görüntü üretirken beklemeyi atlar.</summary>
    public bool Instant { get; init; }

    public static IncomingOffer SampleOffer() => new()
    {
        Offer = new TransferOffer("demo", T("Kapadokya çekimleri", "Cappadocia footage"), 240L << 30, 312, [], []),
        SenderName = T("Stüdyo", "Studio"),
        SenderDeviceId = StudioId,
        SenderFingerprint = new string('A', 64),
    };

    public static PairingPrompt SamplePrompt(bool changed = false) =>
        new() { Pin = "482915", PeerName = T("Salon", "Living room"), FingerprintChanged = changed };

    public void RaiseOffer() => OfferReceived?.Invoke(SampleOffer());
    public void RaisePairing() => PairingStarted?.Invoke(SamplePrompt());

    /// <summary>Senaryoyu ve sahte aktarımları ilerletir; görüntü üretici saniyeyi kendisi verir.</summary>
    public void Advance(double seconds)
    {
        _elapsed += seconds;
        foreach (DemoTransfer t in _transfers.ToList()) t.Advance(seconds);
        while (_steps.TryPeek(out var step) && step.At <= _elapsed)
        {
            _steps.Dequeue();
            step.Do();
        }
        if (_steps.Count == 0 && _transfers.All(t => !t.CanCancel)) _clock.Stop();
    }

    private void Transfer(DemoTransfer transfer)
    {
        _transfers.Add(transfer);
        TransferAdded?.Invoke(transfer);
        if (!Instant) _clock.Start();
    }

    private static DevicePath On(LocalLink local, string remote) => new(local, remote, DateTimeOffset.Now);

    private void Add(string id, string name, char fp, int avatar, params DevicePath[] paths)
    {
        _deviceIds.Add(id);
        DeviceUpdated?.Invoke(new DeviceInfo
        {
            DeviceId = id,
            Name = name,
            Address = paths[0].RemoteAddress,
            Port = ProtocolConstants.DefaultTcpPort,
            CertFingerprint = new string(fp, 64),
            AvatarTag = $"preset:{avatar}",
            Paths = paths,
            LastSeen = DateTimeOffset.Now,
        });
    }

    public void Dispose()
    {
        _clock.Stop();
        Node.Dispose();
    }

    private sealed class DemoLane(DevicePath path, long bytesPerSecond)
    {
        public DevicePath Path => path;
        public long Speed => bytesPerSecond;
        public long Bytes;
        public bool IsUp = true;
    }

    private sealed class DemoTransfer : ITransfer
    {
        private readonly DemoLane[] _lanes;
        private double _wave;

        public DemoTransfer(TransferDirection direction, string name, string peer, string peerId, long total,
            DemoLane[] lanes, double done, TransferState state = TransferState.Transferring)
        {
            (Direction, DisplayName, PeerName, PeerDeviceId, TotalBytes, _lanes) =
                (direction, name, peer, peerId, total, lanes);
            double sum = Math.Max(1, lanes.Sum(l => l.Speed));
            foreach (DemoLane lane in lanes) lane.Bytes = (long)(total * done * lane.Speed / sum);
            State = done >= 1 ? TransferState.Completed : state;
        }

        public event Action? Changed;

        public TransferDirection Direction { get; }
        public string DisplayName { get; }
        public string PeerName { get; }
        public string PeerDeviceId { get; }
        public string? ContentKey => null;
        public long TotalBytes { get; }
        public long BytesTransferred => Math.Min(TotalBytes, _lanes.Sum(l => l.Bytes));
        public TransferState State { get; private set; }
        public TransferFailure? Failure { get; private set; }
        public IReadOnlyList<LaneShare> Lanes => [.. _lanes.Select(l => new LaneShare(l.Path, l.Bytes, l.IsUp))];
        public bool IsWaitingForDisk { get; set; }
        public bool CanPause => Direction == TransferDirection.Send && State == TransferState.Transferring;
        public bool CanResume => Direction == TransferDirection.Send && State == TransferState.Paused;
        public bool CanCancel => State is not (TransferState.Completed or TransferState.Failed or TransferState.Rejected or TransferState.Cancelled) &&
                                 !(Direction == TransferDirection.Receive && State == TransferState.Paused);

        public void Pause() => Set(TransferState.Paused);
        public void Resume() => Set(TransferState.Transferring);
        public void Cancel() { if (CanCancel) Set(TransferState.Cancelled); }
        public void Drop(int lane) => _lanes[lane].IsUp = false;

        public void Advance(double seconds)
        {
            if (State != TransferState.Transferring) return;
            _wave += seconds;
            foreach (DemoLane lane in _lanes)
                if (lane.IsUp) lane.Bytes += (long)(lane.Speed * seconds * (1 + 0.05 * Math.Sin(_wave * 1.7)));
            if (BytesTransferred >= TotalBytes) Set(TransferState.Completed);
        }

        public void Set(TransferState state, TransferFailure? failure = null)
        {
            (State, Failure) = (state, failure);
            Changed?.Invoke();
        }
    }
}
