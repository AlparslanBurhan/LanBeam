using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using LanBeam.Core.Models;
using LanBeam.Core.Network;

namespace LanBeam.Core.Discovery;

/// <summary>UDP multicast/broadcast üzerinden cihaz keşfi (LocalSend'in hibrit modeline benzer).</summary>
public sealed class DiscoveryService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly TimeSpan AnnounceInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PathTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Keşif paketleri doğrulanmaz: sahte adresler listeyi büyütemesin. Arayüz başına sınır, bir
    /// ağdaki sahte paketlerin öbür arayüzdeki (ör. USB4) gerçek yolu dışarıda bırakmasını da önler.
    /// </summary>
    private const int MaxPathsPerDevice = 8, MaxPathsPerInterface = 3;

    /// <summary>Cihazın görüldüğü tek bir yol. Local null: geliş arayüzü belirlenemedi.</summary>
    private sealed class SeenPath
    {
        public required LocalLink? Local { get; set; }
        public required string Remote { get; init; }
        public DateTimeOffset LastSeen { get; set; }
        public long RemoteSpeed { get; set; }
    }

    private sealed class Peer(DeviceInfo info)
    {
        public DeviceInfo Info { get; } = info;
        public List<SeenPath> Seen { get; } = [];
    }

    private readonly string _deviceId;
    private readonly Func<string> _deviceName;
    private readonly int _tcpPort;
    private readonly int _udpPort;
    private readonly IPAddress _multicastAddress;
    private readonly string _certFingerprint;
    private readonly Func<string>? _avatarTag;
    private readonly LinkMonitor _links;
    private readonly bool _ownsLinks;

    private readonly Dictionary<string, Peer> _devices = new();
    private readonly object _gate = new();

    private UdpClient? _listener;
    private CancellationTokenSource? _cts;
    private readonly List<Task> _loops = [];
    private readonly SemaphoreSlim _announceNow = new(0, 1);

    /// <summary>Cihaz eklendi ya da güncellendi.</summary>
    public event Action<DeviceInfo>? DeviceUpdated;

    /// <summary>Cihaz zaman aşımıyla ya da veda paketiyle düştü.</summary>
    public event Action<string>? DeviceLost;

    public DiscoveryService(string deviceId, Func<string> deviceName, int tcpPort, int udpPort,
        string multicastAddress, string certFingerprint, Func<string>? avatarTag = null, LinkMonitor? links = null)
    {
        _deviceId = deviceId;
        _deviceName = deviceName;
        _tcpPort = tcpPort;
        _udpPort = udpPort;
        _multicastAddress = IPAddress.Parse(multicastAddress);
        _certFingerprint = certFingerprint;
        _avatarTag = avatarTag;
        _links = links ?? new LinkMonitor();
        _ownsLinks = links is null;
    }

    public IReadOnlyList<DeviceInfo> Devices
    {
        get { lock (_gate) return _devices.Values.Select(p => p.Info.Clone()).ToList(); }
    }

    public void Start()
    {
        if (_cts is not null) return;
        _links.Start();

        var listener = new UdpClient(AddressFamily.InterNetwork);
        listener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Client.Bind(new IPEndPoint(IPAddress.Any, _udpPort));
        // Paketin hangi arayüzden geldiği adresten çıkmaz: 169.254/16 birden çok arayüzde olabilir.
        listener.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
        JoinMulticastOnAllInterfaces(listener);
        listener.EnableBroadcast = true;
        _listener = listener;
        _cts = new CancellationTokenSource();
        _links.Changed += OnLinksChanged;

        _loops.Add(Task.Run(() => ReceiveLoopAsync(_cts.Token)));
        _loops.Add(Task.Run(() => AnnounceLoopAsync(_cts.Token)));
        _loops.Add(Task.Run(() => SweepLoopAsync(_cts.Token)));
    }

    private void JoinMulticastOnAllInterfaces(UdpClient client)
    {
        bool joinedAny = false;
        foreach (LocalLink link in _links.Links)
        {
            try
            {
                client.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                    new MulticastOption(_multicastAddress, IPAddress.Parse(link.Address)));
                joinedAny = true;
            }
            catch (SocketException) { }
        }

        if (!joinedAny)
        {
            try { client.JoinMulticastGroup(_multicastAddress); }
            catch (SocketException) { }
        }
    }

    /// <summary>Kablo takıldı ya da çekildi: ölü yolları hemen düşür, yeni arayüzden hemen duyur.</summary>
    private void OnLinksChanged()
    {
        Expire(DateTimeOffset.Now);
        lock (_announceNow)
            if (_announceNow.CurrentCount == 0) _announceNow.Release();
    }

    private async Task AnnounceLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Wi-Fi sonradan bağlanınca, uykudan uyanınca ya da IP değişince o arayüzde üyelik
                // yoktur; her turda yenilenir (zaten üyeyse çağrı yalnızca hata döndürür).
                _links.Refresh();
                if (_listener is { } listener) JoinMulticastOnAllInterfaces(listener);
                await BroadcastAsync(isBye: false).ConfigureAwait(false);
            }
            catch (Exception) { }

            try { await _announceNow.WaitAsync(AnnounceInterval, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <param name="via">Paketin çıkacağı arayüz; hızı karşı tarafa yolu sıralaması için bildirilir.</param>
    private byte[] BuildPacket(bool isReply, bool isBye, LocalLink? via) =>
        JsonSerializer.SerializeToUtf8Bytes(new DiscoveryPacket(
            App: "lanbeam",
            V: Protocol.ProtocolConstants.ProtocolVersion,
            Id: _deviceId,
            Name: _deviceName(),
            Port: _tcpPort,
            Fp: _certFingerprint,
            Reply: isReply,
            Bye: isBye,
            Av: _avatarTag?.Invoke(),
            Sp: via?.SpeedBitsPerSecond ?? 0), JsonOptions);

    /// <summary>Doğrudan yanıt (unicast): multicast alamayan cihaz da bizi görür.</summary>
    private async Task ReplyAsync(IPAddress target, LocalLink? via)
    {
        try
        {
            using var sender = new UdpClient(AddressFamily.InterNetwork);
            if (via is not null) PathSocket.Bind(sender.Client, via);
            await sender.SendAsync(BuildPacket(isReply: true, isBye: false, via), new IPEndPoint(target, _udpPort))
                .ConfigureAwait(false);
        }
        catch (SocketException) { }
    }

    /// <summary>Her arayüzden hem multicast hem broadcast gönderir (çok NIC'li makineler için).</summary>
    private async Task BroadcastAsync(bool isBye)
    {
        foreach (LocalLink link in _links.Links)
        {
            try
            {
                byte[] bytes = BuildPacket(isReply: false, isBye, link);
                using var sender = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
                PathSocket.Bind(sender.Client, link);
                sender.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface,
                    IPAddress.Parse(link.Address).GetAddressBytes());
                await sender.SendAsync(bytes, new IPEndPoint(_multicastAddress, _udpPort)).ConfigureAwait(false);
                await sender.SendAsync(bytes, new IPEndPoint(IPAddress.Broadcast, _udpPort)).ConfigureAwait(false);
            }
            catch (SocketException) { }
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        byte[] buffer = new byte[64 * 1024];
        var any = new IPEndPoint(IPAddress.Any, 0);
        while (!ct.IsCancellationRequested && _listener is { } listener)
        {
            SocketReceiveMessageFromResult result;
            try
            {
                result = await listener.Client.ReceiveMessageFromAsync(buffer, SocketFlags.None, any, ct)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
            catch (ObjectDisposedException) { break; }

            try
            {
                IPAddress remote = ((IPEndPoint)result.RemoteEndPoint).Address;
                HandlePacket(buffer.AsSpan(0, result.ReceivedBytes), remote,
                    _links.Find(result.PacketInformation.Interface, remote), DateTimeOffset.Now);
            }
            catch (Exception) { }
        }
    }

    internal void HandlePacket(ReadOnlySpan<byte> bytes, IPAddress remote, LocalLink? via, DateTimeOffset now)
    {
        DiscoveryPacket? packet = JsonSerializer.Deserialize<DiscoveryPacket>(bytes, JsonOptions);
        if (packet is null || packet.App != "lanbeam" || packet.Id == _deviceId)
            return;

        string address = remote.ToString();
        DeviceInfo? updated = null;
        lock (_gate)
        {
            _devices.TryGetValue(packet.Id, out Peer? peer);
            // Aynı kimlikle başka sertifika: görünen cihazın yollarına karışmasın. Gerçekten yeniden
            // kurulduysa eski yolları zaman aşımına uğrayınca kabul edilir.
            if (peer is not null && peer.Info.CertFingerprint != packet.Fp) return;

            if (packet.Bye)
            {
                if (peer is null || peer.Seen.RemoveAll(p => IsSame(p, address, via)) == 0) return;
                if (peer.Seen.Count > 0) updated = Publish(peer);
                else _devices.Remove(packet.Id);
            }
            else
            {
                if (peer is null)
                {
                    peer = new Peer(new DeviceInfo
                    {
                        DeviceId = packet.Id, Name = packet.Name, Address = address, Port = packet.Port,
                        CertFingerprint = packet.Fp,
                    });
                    _devices[packet.Id] = peer;
                }
                peer.Info.Name = packet.Name;
                peer.Info.Port = packet.Port;
                peer.Info.AvatarTag = packet.Av;

                SeenPath? path = peer.Seen.Find(p => IsSame(p, address, via));
                if (path is null && peer.Seen.Count < MaxPathsPerDevice &&
                    peer.Seen.Count(p => p.Local?.InterfaceId == via?.InterfaceId) < MaxPathsPerInterface)
                    peer.Seen.Add(path = new SeenPath { Local = via, Remote = address });
                if (path is not null)
                {
                    path.LastSeen = peer.Info.LastSeen = now;
                    path.RemoteSpeed = Math.Max(0, packet.Sp);
                }
                updated = Publish(peer);
            }
        }

        if (updated is null) DeviceLost?.Invoke(packet.Id);
        else DeviceUpdated?.Invoke(updated);

        // Announce'a unicast yanıt ver ki karşı taraf da bizi hemen görsün (yanıt döngüsünü önle).
        if (!packet.Reply && !packet.Bye)
            _ = ReplyAsync(remote, via);
    }

    private static bool IsSame(SeenPath path, string remote, LocalLink? via) =>
        path.Remote == remote && path.Local?.InterfaceId == via?.InterfaceId && path.Local?.Address == via?.Address;

    /// <summary>Görülen yollardan cihazın genel bilgisini kurar; _gate altında çağrılır.</summary>
    private static DeviceInfo Publish(Peer peer)
    {
        List<DevicePath> all = peer.Seen.Where(p => p.Local is not null)
            .Select(p => new DevicePath(p.Local!, p.Remote, p.LastSeen) { RemoteSpeedBitsPerSecond = p.RemoteSpeed }).ToList();
        // macOS, 255.255.255.255 duyurusunu başka arayüzün kaynak adresiyle yollayabilir: alt ağa
        // uymayan adres ancak başka yol yoksa denenir.
        List<DevicePath> onLink = all.Where(p => LinkMonitor.IsOnLink(p.Local, IPAddress.Parse(p.RemoteAddress))).ToList();
        peer.Info.Paths = PathSelector.Rank(onLink.Count > 0 ? onLink : all);
        peer.Info.Address = peer.Info.Paths.Count > 0 ? peer.Info.Paths[0].RemoteAddress : peer.Seen[0].Remote;
        return peer.Info.Clone();
    }

    private async Task SweepLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            Expire(DateTimeOffset.Now);
        }
    }

    /// <summary>Süresi dolan ya da yerel arayüzü kaybolan yolları düşürür; yolu kalmayan cihaz kaybolur.</summary>
    internal void Expire(DateTimeOffset now)
    {
        List<string> lost = [];
        List<DeviceInfo> updated = [];
        IReadOnlyList<LocalLink> links = _links.Links;
        lock (_gate)
        {
            foreach ((string id, Peer peer) in _devices.ToList())
            {
                bool changed = peer.Seen.RemoveAll(p => p.LastSeen < now - PathTimeout) > 0;
                foreach (SeenPath path in peer.Seen.Where(p => p.Local is not null && !links.Contains(p.Local)).ToList())
                {
                    changed = true;
                    // Aynı arayüz yeni hızıyla sürüyorsa yol yaşar, yalnız bilgisi tazelenir.
                    LocalLink? current = links.FirstOrDefault(l => l.InterfaceId == path.Local!.InterfaceId && l.Address == path.Local.Address);
                    if (current is null) peer.Seen.Remove(path);
                    else path.Local = current;
                }
                if (peer.Seen.Count == 0)
                {
                    _devices.Remove(id);
                    lost.Add(id);
                }
                else if (changed) updated.Add(Publish(peer));
            }
        }
        foreach (string id in lost) DeviceLost?.Invoke(id);
        foreach (DeviceInfo device in updated) DeviceUpdated?.Invoke(device);
    }

    public void Dispose()
    {
        try { BroadcastAsync(isBye: true).Wait(TimeSpan.FromSeconds(1)); }
        catch (Exception) { }

        _links.Changed -= OnLinksChanged;
        _cts?.Cancel();
        _listener?.Dispose();
        _cts?.Dispose();
        _cts = null;
        _listener = null;
        if (_ownsLinks) _links.Dispose();
    }

    /// <param name="Sp">Paketin çıktığı arayüzün hızı (bit/sn); 0.4.1 ve öncesinde yok.</param>
    private sealed record DiscoveryPacket(string App, int V, string Id, string Name, int Port,
        string Fp, bool Reply, bool Bye, string? Av = null, long Sp = 0);
}
