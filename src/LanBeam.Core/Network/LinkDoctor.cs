using System.Globalization;
using LanBeam.Core.Models;

namespace LanBeam.Core.Network;

/// <summary>Tanı için işletim sisteminden okunanlar. null = okunamadı; o konuda sonuç üretilmez.</summary>
internal sealed record SystemFacts
{
    public bool? HasUsb4Controller { get; init; }
    public bool Usb4Unauthorized { get; init; }
    /// <summary>macOS'ta kablo ağı adresini otomatik alıyor: karşıda dağıtan olmadığından her takılışta beklenir.</summary>
    public bool Usb4WaitsForAddress { get; init; }
    /// <summary>
    /// USB4 hattının anlaştığı hız (bit/sn); bilinmiyorsa 0. Ağ arayüzünün bildirdiği hız bunun
    /// yerine geçmez: sürücü sağlam kabloda da daha düşük bir değer bildirebilir.
    /// </summary>
    public long Usb4LinkSpeed { get; init; }
    public IReadOnlySet<string> PublicInterfaceIds { get; init; } = new HashSet<string>();
    public bool? FirewallAllowsPrivate { get; init; }
    public bool? FirewallAllowsPublic { get; init; }
    /// <summary>"Genel" ağda yalnız doğrudan kablonun adres aralığına (169.254/16) izin var mı?</summary>
    public bool? FirewallAllowsPublicCable { get; init; }
}

/// <summary>Bağlantı durumundan tanı sonuçları çıkarır; hiçbir ayarı değiştirmez.</summary>
internal static class LinkDoctor
{
    private const long Usb4FullSpeed = 40_000_000_000;

    /// <param name="busyPort">Dinleyicinin açamadığı port; sorun yoksa null.</param>
    public static List<DiagnosticItem> Diagnose(IReadOnlyList<LocalLink> links, IReadOnlyList<DeviceInfo> devices,
        SystemFacts facts, int? busyPort, bool isMac)
    {
        var items = new List<DiagnosticItem>();
        void Add(string code, DiagnosticSeverity severity, DiagnosticFix fix = DiagnosticFix.None, string? id = null, params string[] args) =>
            items.Add(new DiagnosticItem(code, severity, args, fix, id));

        List<LocalLink> physical = links.Where(l => l.Kind != LinkKind.Virtual).DistinctBy(l => l.InterfaceId).ToList();
        HashSet<string> withDevice = devices.SelectMany(d => d.Paths).Select(p => p.Local.InterfaceId).ToHashSet();

        if (busyPort is { } port)
            Add(DiagnosticCodes.PortBusy, DiagnosticSeverity.Problem, args: port.ToString(CultureInfo.InvariantCulture));
        if (links.Count == 0)
            Add(DiagnosticCodes.NoNetwork, DiagnosticSeverity.Problem, DiagnosticFix.OpenNetworkSettings);

        if (facts.FirewallAllowsPrivate == false)
            Add(DiagnosticCodes.FirewallMissing, DiagnosticSeverity.Problem, isMac ? DiagnosticFix.OpenPrivacySettings : DiagnosticFix.AddFirewallRule);
        foreach (LocalLink link in physical.Where(l => facts.PublicInterfaceIds.Contains(l.InterfaceId) && facts.FirewallAllowsPublic != true))
        {
            // Kabloda ağı "Özel" yapmak kalıcı olmaz: Windows her takılışta yeniden "Genel" sayar.
            if (link.Kind != LinkKind.Usb4 || !IsLinkLocal(link))
                Add(DiagnosticCodes.NetworkPublic, DiagnosticSeverity.Warning, DiagnosticFix.SetNetworkPrivate, link.InterfaceId, link.Name);
            else if (facts.FirewallAllowsPublicCable != true)
                Add(DiagnosticCodes.Usb4Blocked, DiagnosticSeverity.Problem, DiagnosticFix.AddFirewallRule, link.InterfaceId, link.Name);
        }

        List<LocalLink> usb4 = physical.Where(l => l.Kind == LinkKind.Usb4).ToList();
        foreach (LocalLink link in usb4)
        {
            long speed = facts.Usb4LinkSpeed > 0 ? facts.Usb4LinkSpeed : link.SpeedBitsPerSecond;
            if (withDevice.Contains(link.InterfaceId))
                Add(DiagnosticCodes.Usb4Ready, DiagnosticSeverity.Ok, id: link.InterfaceId, args: [link.Name, SpeedText(speed)]);
            else
                Add(DiagnosticCodes.Usb4LinkNoDevice, DiagnosticSeverity.Warning, id: link.InterfaceId, args: link.Name);
            if (facts.Usb4LinkSpeed is > 0 and < Usb4FullSpeed)
                Add(DiagnosticCodes.Usb4SlowLink, DiagnosticSeverity.Info, id: link.InterfaceId, args: [link.Name, SpeedText(speed)]);
            // 169.254 dışındaki adresi biri dağıtmıştır (ör. İnternet Paylaşımı): o düzene dokunulmaz.
            if (facts.Usb4WaitsForAddress && IsLinkLocal(link))
                Add(DiagnosticCodes.Usb4SlowStart, DiagnosticSeverity.Info, DiagnosticFix.FixCableAddress, link.InterfaceId, link.Name);
        }
        if (usb4.Any(IsLinkLocal))
        {
            foreach (LocalLink other in links.Where(l => l.Kind != LinkKind.Usb4 && IsLinkLocal(l)).DistinctBy(l => l.InterfaceId))
                Add(DiagnosticCodes.LinkLocalConflict, DiagnosticSeverity.Info, id: other.InterfaceId, args: other.Name);
        }
        if (usb4.Count == 0)
        {
            if (facts.Usb4Unauthorized) Add(DiagnosticCodes.Usb4Unauthorized, DiagnosticSeverity.Problem);
            else if (facts.HasUsb4Controller == true) Add(DiagnosticCodes.Usb4NoPeer, DiagnosticSeverity.Info);
            else if (facts.HasUsb4Controller == false) Add(DiagnosticCodes.Usb4NotSupported, DiagnosticSeverity.Info);
        }

        foreach (LocalLink link in physical.Where(l => l.Kind != LinkKind.Usb4 && withDevice.Contains(l.InterfaceId)))
            Add(DiagnosticCodes.LinkReady, DiagnosticSeverity.Ok, id: link.InterfaceId, args: [link.Name, SpeedText(link.SpeedBitsPerSecond)]);
        // Karşı cihaz kapalı da olabilir: bu bir bulgu, kesin sorun değil. macOS'ta en sık neden Yerel Ağ izni.
        if (devices.Count == 0 && links.Count > 0)
            Add(DiagnosticCodes.NoDevices, DiagnosticSeverity.Info, isMac ? DiagnosticFix.OpenPrivacySettings : DiagnosticFix.None);

        return items.OrderByDescending(i => i.Severity).ToList();
    }

    private static bool IsLinkLocal(LocalLink link) => link.Address.StartsWith("169.254.", StringComparison.Ordinal);

    private static string SpeedText(long bitsPerSecond) => bitsPerSecond switch
    {
        <= 0 => "?",
        < 1_000_000_000 => $"{bitsPerSecond / 1e6:0} Mb/s",
        _ => $"{bitsPerSecond / 1e9:0.#} Gb/s",
    };
}
