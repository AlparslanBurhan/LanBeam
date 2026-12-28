using System.Net.NetworkInformation;

namespace LanBeam.Core.Network;

/// <summary>Ağ arayüzünün türünü işletim sisteminin verdiği kimlikten çıkarır.</summary>
public static class LinkClassifier
{
    private static readonly string[] VirtualWords =
        ["virtual", "vpn", "tunnel", "tap-", "tailscale", "wireguard", "hyper-v", "vmware", "virtualbox"];

    private static readonly string[] MacVirtualPrefixes =
        ["utun", "ipsec", "ppp", "bridge", "vmnet", "vmenet", "feth", "awdl", "llw", "ap", "gif", "stf"];

    /// <param name="pnpId">Aygıt örneği kimliği (ör. "USB4\VEN_0A27..."); yerelleştirilmediği için addan güvenilirdir.</param>
    public static LinkKind Windows(NetworkInterfaceType type, string description, string? pnpId)
    {
        pnpId ??= "";
        if (pnpId.StartsWith(@"USB4\", StringComparison.OrdinalIgnoreCase) ||
            Has(description, "USB4") && Has(description, "P2P") ||
            Has(description, "Thunderbolt") && Has(description, "Networking"))
            return LinkKind.Usb4;

        if (type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp ||
            pnpId.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) ||
            pnpId.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase) ||
            VirtualWords.Any(w => Has(description, w)))
            return LinkKind.Virtual;

        if (type == NetworkInterfaceType.Wireless80211)
            return LinkKind.WiFi;
        if (pnpId.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase))
            return LinkKind.UsbNetwork;
        if (pnpId.StartsWith(@"BTH\", StringComparison.OrdinalIgnoreCase))
            return LinkKind.Unknown;
        return IsEthernet(type) ? LinkKind.Ethernet : LinkKind.Unknown;
    }

    /// <param name="hardwarePort"><c>networksetup -listallhardwareports</c> çıktısındaki ad; listede yoksa null.</param>
    public static LinkKind Mac(NetworkInterfaceType type, string device, string? hardwarePort)
    {
        if (hardwarePort is not null)
        {
            // "Thunderbolt Bridge", "Thunderbolt 1" iki bilgisayar arasıdır; "Thunderbolt Ethernet" bir ağ kartıdır.
            if (Has(hardwarePort, "Thunderbolt") && !Has(hardwarePort, "Ethernet")) return LinkKind.Usb4;
            if (type == NetworkInterfaceType.Wireless80211 || Has(hardwarePort, "Wi-Fi")) return LinkKind.WiFi;
            if (Has(hardwarePort, "USB")) return LinkKind.UsbNetwork;
        }
        else if (MacVirtualPrefixes.Any(p => device.StartsWith(p, StringComparison.Ordinal)))
            return LinkKind.Virtual;

        if (type == NetworkInterfaceType.Wireless80211) return LinkKind.WiFi;
        return IsEthernet(type) ? LinkKind.Ethernet : LinkKind.Unknown;
    }

    /// <summary>Aygıt adı ("bridge0") → donanım bağlantı noktası adı ("Thunderbolt Bridge").</summary>
    public static Dictionary<string, string> ParseMacHardwarePorts(string output)
    {
        var ports = new Dictionary<string, string>();
        string? port = null;
        foreach (string line in output.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("Hardware Port: ", StringComparison.Ordinal)) port = line[15..];
            else if (line.StartsWith("Device: ", StringComparison.Ordinal) && port is not null) ports[line[8..]] = port;
        }
        return ports;
    }

    private static bool IsEthernet(NetworkInterfaceType type) => type is NetworkInterfaceType.Ethernet
        or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx;

    private static bool Has(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);
}
