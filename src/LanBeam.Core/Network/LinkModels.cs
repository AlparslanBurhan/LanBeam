namespace LanBeam.Core.Network;

public enum LinkKind
{
    Unknown,
    /// <summary>USB4/Thunderbolt kablosuyla iki bilgisayar arasında doğrudan ağ.</summary>
    Usb4,
    /// <summary>USB'ye takılı ağ bağdaştırıcısı (USB-Ethernet dönüştürücü, köprü kablo).</summary>
    UsbNetwork,
    Ethernet,
    WiFi,
    /// <summary>VPN/sanal bağdaştırıcı (Tailscale, Hyper-V...); aktarım yolu olarak tercih edilmez.</summary>
    Virtual,
}

/// <summary>Bu bilgisayardaki çalışan bir ağ arayüzü (IPv4 adresi başına bir kayıt).</summary>
/// <param name="SpeedBitsPerSecond">İşletim sisteminin bildirdiği bağlantı hızı; bilinmiyorsa 0.</param>
public sealed record LocalLink(
    string InterfaceId,
    string Name,
    string Description,
    LinkKind Kind,
    string Address,
    int PrefixLength,
    long SpeedBitsPerSecond);

/// <summary>Karşı cihaza giden tek bir yol: yerel arayüz + karşı tarafın o yoldaki adresi.</summary>
public sealed record DevicePath(LocalLink Local, string RemoteAddress, DateTimeOffset LastSeen)
{
    /// <summary>Karşı arayüzün keşif paketinde bildirdiği hız; 0.4.1 ve öncesi bildirmez (0).</summary>
    public long RemoteSpeedBitsPerSecond { get; init; }
}

public enum PathMode
{
    /// <summary>En hızlı yol; ikinci yol anlamlı katkı verecekse ikisi birden.</summary>
    Auto,
    FastestOnly,
    /// <summary>Kullanılabilir bütün yollar birden.</summary>
    Combined,
}

/// <summary>Süren aktarımın bir yol üzerindeki payı.</summary>
public sealed class TransferLane(DevicePath path)
{
    private long _bytes;
    private volatile bool _isUp = true;

    public DevicePath Path { get; } = path;
    public long BytesTransferred => Interlocked.Read(ref _bytes);
    /// <summary>false: yol aktarım sırasında koptu, kalan iş öbür yollara geçti.</summary>
    public bool IsUp { get => _isUp; internal set => _isUp = value; }

    internal void AddBytes(long count) => Interlocked.Add(ref _bytes, count);

    internal void SetBytes(long count) => Interlocked.Exchange(ref _bytes, count);
}
