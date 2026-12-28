namespace LanBeam.Ui.Scene;

public enum Ease { Linear, Out, InOut, Back }

/// <summary>Bir değerin At anında başlayıp Duration ms içinde To'ya gitmesi.</summary>
public readonly record struct Key(double At, double Duration, double To, Ease Ease = Ease.Linear);

/// <summary>
/// Zamanın saf fonksiyonu olan tek bir değer. Yeni hedef, değerin o anki hâlinden başlar ve eski planın
/// yerine geçer: olay animasyonun ortasında gelse de sıçrama olmaz, art arda olaylarda kuyruk birikmez.
/// </summary>
public sealed class Track(double value)
{
    private double _from = value;
    private Key[] _keys = [];

    public double this[double t]
    {
        get
        {
            double v = _from;
            foreach (Key k in _keys)
            {
                if (t < k.At) break;
                v += (k.To - v) * Curve(k.Ease, k.Duration <= 0 ? 1 : Math.Min(1, (t - k.At) / k.Duration));
            }
            return v;
        }
    }

    public double Target => _keys.Length > 0 ? _keys[^1].To : _from;
    public double End => _keys.Length > 0 ? _keys.Max(k => k.At + k.Duration) : double.NegativeInfinity;

    public void Go(double now, params Key[] keys) => (_from, _keys) = (this[now], keys);
    /// <summary>Az önce kurulan planın ardına bir adım ekler.</summary>
    public void Then(params Key[] keys) => _keys = [.. _keys, .. keys];
    public void Set(double v) => (_from, _keys) = (v, []);
    /// <summary>Planı bitmiş sayar.</summary>
    public void Finish() => Set(Target);

    private static double Curve(Ease ease, double x) => ease switch
    {
        Ease.Out => 1 - Math.Pow(1 - x, 3),
        Ease.InOut => x < 0.5 ? 4 * x * x * x : 1 - Math.Pow(2 - 2 * x, 3) / 2,
        // Hedefi yüzde beş aşıp yerine oturur.
        Ease.Back => 1 + 2.2 * Math.Pow(x - 1, 3) + 1.2 * Math.Pow(x - 1, 2),
        _ => x,
    };
}

/// <summary>Belirli bir anda değişen, ara değeri olmayan içerik (kuledeki cihaz, başlık).</summary>
public sealed class Step<T>(T value)
{
    private T _before = value;
    private double _at = double.NegativeInfinity;

    public T Target { get; private set; } = value;
    public double End => _at;
    public T this[double t] => t < _at ? _before : Target;

    public void Go(double now, T next, double at) => (_before, Target, _at) = (this[now], next, at);
    /// <summary>Bekleyen değişimin anını bozmadan hedefin içeriğini tazeler.</summary>
    public void Refresh(T next) => Target = next;
    public void Finish() => _at = double.NegativeInfinity;
}
