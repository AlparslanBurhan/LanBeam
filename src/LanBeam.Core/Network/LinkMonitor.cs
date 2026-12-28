using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;

namespace LanBeam.Core.Network;

/// <summary>Bu bilgisayarın çalışan ağ arayüzlerini izler (IPv4 adresi başına bir <see cref="LocalLink"/>).</summary>
public sealed class LinkMonitor : IDisposable
{
    private readonly object _gate = new();
    private readonly Timer _debounce;
    private volatile IReadOnlyList<LocalLink> _links = [];
    private volatile Dictionary<int, string> _idByIndex = [];
    private Dictionary<string, string> _macPorts = [];
    private string _macPortsKey = "";
    private long _macUsb4Speed;
    private string _macUsb4Key = "";
    private bool _started;

    public IReadOnlyList<LocalLink> Links => _links;

    /// <summary>Arayüz takıldı, çıktı ya da adresi/hızı değişti.</summary>
    public event Action? Changed;

    private readonly Func<List<LocalLink>> _scan;

    public LinkMonitor() : this(null) { }

    /// <param name="scan">Testte arayüz listesinin yerine geçer.</param>
    internal LinkMonitor(Func<List<LocalLink>>? scan)
    {
        _scan = scan ?? Scan;
        _debounce = new Timer(_ => Refresh());
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_started) return;
            _started = true;
        }
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        Refresh();
    }

    // Tek bir kablo olayı art arda birkaç bildirim üretir; hepsi için bir kez taranır.
    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        try { _debounce.Change(200, Timeout.Infinite); } catch (ObjectDisposedException) { }
    }

    public void Refresh()
    {
        lock (_gate)
        {
            List<LocalLink> links;
            try { links = _scan(); }
            catch (NetworkInformationException) { return; }
            if (links.SequenceEqual(_links)) return;
            _links = links;
        }
        Changed?.Invoke();
    }

    /// <summary>Paketin geldiği arayüz; aynı arayüzde birden çok adres varsa karşı adresle aynı alt ağdaki.</summary>
    internal LocalLink? Find(int interfaceIndex, IPAddress remote)
    {
        if (!_idByIndex.TryGetValue(interfaceIndex, out string? id)) return null;
        List<LocalLink> links = _links.Where(l => l.InterfaceId == id).ToList();
        return links.FirstOrDefault(l => IsOnLink(l, remote)) ?? links.FirstOrDefault();
    }

    internal LocalLink? FindByAddress(IPAddress local)
    {
        string text = local.ToString();
        return _links.FirstOrDefault(l => l.Address == text);
    }

    /// <summary>Kurulu bir bağlantının geçtiği yol. Arayüz listede yoksa (ör. loopback) yalnız adresler bilinir.</summary>
    internal DevicePath Describe(Socket socket)
    {
        IPAddress local = ((IPEndPoint)socket.LocalEndPoint!).Address, remote = ((IPEndPoint)socket.RemoteEndPoint!).Address;
        return new DevicePath(FindByAddress(local) ?? new LocalLink("", "", "", LinkKind.Unknown, local.ToString(), 0, 0),
            remote.ToString(), DateTimeOffset.Now);
    }

    internal bool Contains(LocalLink link) =>
        _links.Any(l => l.InterfaceId == link.InterfaceId && l.Address == link.Address);

    internal static bool IsOnLink(LocalLink link, IPAddress remote)
    {
        uint mask = link.PrefixLength <= 0 ? 0 : uint.MaxValue << (32 - Math.Min(32, link.PrefixLength));
        return ((ToUInt(IPAddress.Parse(link.Address)) ^ ToUInt(remote)) & mask) == 0;

        static uint ToUInt(IPAddress a) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes());
    }

    private List<LocalLink> Scan()
    {
        var links = new List<LocalLink>();
        var idByIndex = new Dictionary<int, string>();
        NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .ToArray();
        if (OperatingSystem.IsMacOS()) RefreshMacPorts(nics);

        foreach (NetworkInterface nic in nics)
        {
            IPInterfaceProperties ip = nic.GetIPProperties();
            List<UnicastIPAddressInformation> addresses = ip.UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork).ToList();
            if (addresses.Count == 0) continue;

            try { idByIndex[ip.GetIPv4Properties().Index] = nic.Id; }
            catch (NetworkInformationException) { }

            (string name, string description, LinkKind kind) = Describe(nic);
            // Sanal bağdaştırıcının bildirdiği hız sürücünün yazdığı sabit bir sayıdır (Tailscale: 100 Gb/s), ölçü değildir.
            long speed = kind == LinkKind.Virtual ? 0 : Math.Max(0, nic.Speed);
            foreach (UnicastIPAddressInformation a in addresses)
                links.Add(new LocalLink(nic.Id, name, description, kind, a.Address.ToString(), a.PrefixLength, speed));
        }
        if (OperatingSystem.IsMacOS()) FillMacUsb4Speed(links);
        _idByIndex = idByIndex;
        return links;
    }

    private (string Name, string Description, LinkKind Kind) Describe(NetworkInterface nic)
    {
        if (OperatingSystem.IsWindows())
            return (nic.Name, nic.Description, LinkClassifier.Windows(nic.NetworkInterfaceType, nic.Description, PnpId(nic.Id)));
        if (!OperatingSystem.IsMacOS())
            return (nic.Name, nic.Description, LinkClassifier.Windows(nic.NetworkInterfaceType, nic.Description, null));

        string? port = _macPorts.GetValueOrDefault(nic.Name);
        return (port ?? nic.Name, nic.Name, LinkClassifier.Mac(nic.NetworkInterfaceType, nic.Name, port));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? PnpId(string interfaceId)
    {
        try
        {
            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Control\Network\{{4D36E972-E325-11CE-BFC1-08002BE10318}}\{interfaceId}\Connection");
            return key?.GetValue("PnpInstanceID") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    /// <summary>Bağlantı noktası adları yalnız arayüz listesi değişince sorulur (süreç başlatmak ucuz değil).</summary>
    private void RefreshMacPorts(NetworkInterface[] nics)
    {
        string key = string.Join(',', nics.Select(n => n.Name).Order());
        if (key == _macPortsKey) return;
        if (CommandRunner.TryRun("/usr/sbin/networksetup", ["-listallhardwareports"], TimeSpan.FromSeconds(3)) is not { } output) return;
        _macPorts = LinkClassifier.ParseMacHardwarePorts(output);
        _macPortsKey = key;
    }

    /// <summary>macOS, Thunderbolt köprüsü için ağ arayüzünde hız bildirmez; hattın hızı kablo her takıldığında bir kez okunur.</summary>
    private void FillMacUsb4Speed(List<LocalLink> links)
    {
        string key = string.Join(',', links.Where(l => l.Kind == LinkKind.Usb4).Select(l => $"{l.InterfaceId} {l.Address}"));
        if (key != _macUsb4Key)
        {
            _macUsb4Key = key;
            _macUsb4Speed = key.Length > 0 && CommandRunner.TryRun("/usr/sbin/system_profiler", ["SPThunderboltDataType"], TimeSpan.FromSeconds(3)) is { } output
                ? MacFacts.NegotiatedSpeed(output) : 0;
        }
        for (int i = 0; i < links.Count; i++)
            if (links[i] is { Kind: LinkKind.Usb4, SpeedBitsPerSecond: 0 } link)
                links[i] = link with { SpeedBitsPerSecond = _macUsb4Speed };
    }

    public void Dispose()
    {
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _debounce.Dispose();
    }
}
