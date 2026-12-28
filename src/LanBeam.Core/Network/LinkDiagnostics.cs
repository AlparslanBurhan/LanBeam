namespace LanBeam.Core.Network;

public enum DiagnosticSeverity { Ok, Info, Warning, Problem }

/// <summary>Arayüzün "Düzelt" düğmesiyle yapabileceği iş.</summary>
public enum DiagnosticFix { None, OpenNetworkSettings, SetNetworkPrivate, AddFirewallRule, OpenPrivacySettings, FixCableAddress }

/// <summary>Tek bir tanı sonucu. Metin arayüzde Code ile yerelleştirilir (Str_Diag_{Code}_Title/_Body).</summary>
/// <param name="Args">Metindeki {0}, {1}... yer tutucuları (arayüz adı, adres, hız).</param>
public sealed record DiagnosticItem(
    string Code,
    DiagnosticSeverity Severity,
    IReadOnlyList<string> Args,
    DiagnosticFix Fix = DiagnosticFix.None,
    string? InterfaceId = null);

/// <summary>Tanı kodları; her birinin TR ve EN başlık/gövde metni arayüzde bulunur.</summary>
public static class DiagnosticCodes
{
    /// <summary>USB4 yolu kuruldu ve çalışıyor. {0} arayüz, {1} hız.</summary>
    public const string Usb4Ready = "Usb4Ready";
    /// <summary>USB4 denetleyicisi var, karşıda bilgisayar görünmüyor (kablo takılı değil ya da Mac kilitliyken takılmış).</summary>
    public const string Usb4NoPeer = "Usb4NoPeer";
    /// <summary>macOS aksesuar güvenliği hattı kapalı tutuyor: kilidi açıp kabloyu yeniden tak.</summary>
    public const string Usb4Unauthorized = "Usb4Unauthorized";
    /// <summary>USB4 arayüzü açık ama LanBeam karşı cihazı bu yolda görmüyor. {0} arayüz.</summary>
    public const string Usb4LinkNoDevice = "Usb4LinkNoDevice";
    /// <summary>Windows Güvenlik Duvarı USB4 kablosundan gelen bağlantıyı engelliyor. {0} arayüz.</summary>
    public const string Usb4Blocked = "Usb4Blocked";
    /// <summary>Bu bilgisayarda USB4/Thunderbolt denetleyicisi bulunamadı; düz USB 3 kablosu iki bilgisayarı bağlamaz.</summary>
    public const string Usb4NotSupported = "Usb4NotSupported";
    /// <summary>USB4 beklenenden düşük hızda anlaştı (ör. 20 Gb/s kablo). {0} arayüz, {1} hız.</summary>
    public const string Usb4SlowLink = "Usb4SlowLink";
    /// <summary>macOS, kablo her takıldığında adres için otomatik dağıtım bekliyor (~18 sn). {0} arayüz.</summary>
    public const string Usb4SlowStart = "Usb4SlowStart";
    /// <summary>169.254 aralığını başka bir arayüz de kullanıyor (Tailscale gibi). {0} arayüz. LanBeam sokete bağlanarak aşar.</summary>
    public const string LinkLocalConflict = "LinkLocalConflict";
    /// <summary>Windows bu ağı "Genel" sayıyor. {0} arayüz.</summary>
    public const string NetworkPublic = "NetworkPublic";
    public const string FirewallMissing = "FirewallMissing";
    /// <summary>Dinleme portu açılamadı. {0} port.</summary>
    public const string PortBusy = "PortBusy";
    public const string NoNetwork = "NoNetwork";
    /// <summary>Ağ var, başka LanBeam cihazı görünmüyor.</summary>
    public const string NoDevices = "NoDevices";
    /// <summary>Kablolu ya da kablosuz ağ yolu sağlıklı. {0} arayüz, {1} hız.</summary>
    public const string LinkReady = "LinkReady";
}
