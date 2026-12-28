using LanBeam.Core.Network;

namespace LanBeam.Ui.Services;

/// <summary>
/// Aktarım başlamadan hangi yolların kullanılacağını gösterir (Core'daki PathMode kuralının aynısı).
/// Aktarım sırasında gerçek değer ITransfer.Lanes'tir.
/// </summary>
public static class PathPlan
{
    public static IReadOnlyList<DevicePath> InUse(IReadOnlyList<DevicePath> paths, PathMode mode)
    {
        var chosen = new List<DevicePath>();
        foreach (DevicePath path in paths)
        {
            if (chosen.Count > 0)
            {
                if (mode == PathMode.FastestOnly) break;
                // Auto: ikinci yol, en hızlının bildirilen hızının en az %10'uysa katılır.
                long best = chosen[0].Local.SpeedBitsPerSecond, speed = path.Local.SpeedBitsPerSecond;
                if (mode == PathMode.Auto && (path.Local.Kind == LinkKind.Virtual || best <= 0 || speed < best / 10)) continue;
                // Aynı arayüzü ya da karşı adresi paylaşan iki yol ayrı hat değildir.
                if (chosen.Any(c => c.Local.InterfaceId == path.Local.InterfaceId || c.RemoteAddress == path.RemoteAddress)) continue;
            }
            chosen.Add(path);
        }
        return chosen;
    }
}
