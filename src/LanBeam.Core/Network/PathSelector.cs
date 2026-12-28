namespace LanBeam.Core.Network;

/// <summary>Bir cihaza giden yolları sıralar ve aktarımda kullanılacakları seçer.</summary>
public static class PathSelector
{
    /// <summary>
    /// USB4 için en düşük varsayılan hız. macOS köprüde hız bildirmez, bazı sürücüler de düşük
    /// bildirir; o zaman 1 Gb/s'lik bir yol %10 eşiğini geçip hatta yük olurdu.
    /// </summary>
    private const long Usb4FloorSpeed = 20_000_000_000;

    /// <summary>En iyisi başta: USB4, sonra hıza göre diğerleri, en sonda sanal bağdaştırıcılar.</summary>
    public static List<DevicePath> Rank(IEnumerable<DevicePath> paths) => paths
        .OrderBy(p => p.Local.Kind switch { LinkKind.Usb4 => 0, LinkKind.Virtual => 2, _ => 1 })
        .ThenByDescending(Speed)
        .ThenBy(p => p.Local.Address, StringComparer.Ordinal)
        .ThenBy(p => p.RemoteAddress, StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// Aynı arayüzü ya da karşı tarafta aynı adresi paylaşan yollar ayrı hat değildir (iki uç da aynı
    /// LAN'a hem kabloyla hem Wi-Fi'yla bağlıysa dört bileşim görünür); her uç bir kez kullanılır.
    /// </summary>
    public static List<DevicePath> Select(IEnumerable<DevicePath> paths, PathMode mode)
    {
        var chosen = new List<DevicePath>();
        foreach (DevicePath path in Rank(paths))
        {
            if (chosen.Count > 0)
            {
                if (mode == PathMode.FastestOnly) break;
                if (mode == PathMode.Auto && !IsWorthAdding(path, chosen[0])) continue;
                if (chosen.Any(c => c.Local.InterfaceId == path.Local.InterfaceId || c.RemoteAddress == path.RemoteAddress)) continue;
            }
            chosen.Add(path);
        }
        return chosen;
    }

    private static bool IsWorthAdding(DevicePath path, DevicePath best) =>
        path.Local.Kind != LinkKind.Virtual && Speed(path) > 0 && Speed(path) >= Speed(best) / 10;

    /// <summary>Yolun beklenen hızı (bit/sn): iki ucun yavaş olanı. Bilinmiyorsa 0.</summary>
    internal static long Speed(DevicePath path)
    {
        if (path.Local.Kind == LinkKind.Usb4) return Math.Max(Usb4FloorSpeed, path.Local.SpeedBitsPerSecond);
        long local = path.Local.SpeedBitsPerSecond, remote = path.RemoteSpeedBitsPerSecond;
        return local > 0 && remote > 0 ? Math.Min(local, remote) : local;
    }
}
