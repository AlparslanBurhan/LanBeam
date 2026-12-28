using Avalonia;

namespace LanBeam.Ui.Scene;

/// <summary>
/// 1000x660'lık tasarımın pencereye yerleşimi. Manzara iki yönde ayrı gerilir, fener ve ışın oranını korur;
/// metinler de yerini buradan alır, bu yüzden hiçbir en-boy oranında kulenin üstüne binmez.
/// </summary>
public readonly record struct SceneLayout(double Width, double Height)
{
    public const double TowerX = 190, TowerBase = 424, LampHeight = 146, RoofHeight = 180;
    /// <summary>Uzak fenerlerin tasarımdaki yeri; tek cihaz büyük fenere en yakın boş tepede durur.</summary>
    private static readonly (double X, double Y)[] FarSlots = [(640, 410), (722, 402), (560, 415)];
    public const double FarScale = 0.34;

    public double Sx => Width / 1000;
    public double Sy => Height / 660;
    public double S => Math.Min(Sx, Sy);

    public double Left => TowerX * Sx;
    public double Right => (1000 - TowerX) * Sx;
    public double Base => TowerBase * Sy;
    public double LampY => Base - LampHeight * S;
    public double RoofY => Base - RoofHeight * S;
    public double Horizon => 414 * Sy;

    public Point FarBase(int slot) => new(FarSlots[slot].X * Sx, FarSlots[slot].Y * Sy);
    public double FarRoofY(int slot) => FarBase(slot).Y - RoofHeight * FarScale * S;
}
