using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using LanBeam.Ui.Scene;

namespace LanBeam.Ui.Services;

/// <summary>
/// Akşam / gündüz teması ve animasyon tercihi. Arayüz iki temada da koyu toprağın üstünde durduğu için Fluent
/// hep koyu kalır; değişen sahne paleti ve buradaki birkaç renktir.
/// </summary>
public static class Look
{
    // Anahtarlar Theme/Tokens.axaml ile aynı; akşam değerleri orada da varsayılan olarak durur.
    private static readonly (string Key, string Dusk, string Day)[] Colors =
    [
        ("Ground", "#0A1D29", "#0D2B33"),
        ("Surface", "#102B3A", "#133941"),
        ("Raised", "#1D4052", "#1F4B54"),
        ("Track", "#2B4653", "#2F525A"),
        ("Line", "#29424F", "#2C4A52"),
        ("LineStrong", "#6C8793", "#78969B"),
        ("InkDim", "#A4B8BF", "#A9C0C1"),
    ];

    public static UiSettings Settings { get; private set; } = new();
    public static bool IsDay { get; private set; }
    public static ScenePalette Palette => IsDay ? ScenePalette.Day : ScenePalette.Dusk;
    public static bool IsMotionOn => Settings.Motion switch
    {
        MotionMode.On => true,
        MotionMode.Off => false,
        _ => !SystemMotion.IsReduced,
    };

    /// <summary>Tema ya da animasyon tercihi değişti.</summary>
    public static event Action? Changed;

    public static void Attach(UiSettings settings)
    {
        Settings = settings;
        if (Application.Current!.PlatformSettings is { } platform)
        {
            platform.ColorValuesChanged -= Platform_ColorValuesChanged;
            platform.ColorValuesChanged += Platform_ColorValuesChanged;
        }
        Apply();
    }

    private static void Platform_ColorValuesChanged(object? sender, PlatformColorValues e) => Apply();

    /// <summary>Tercihleri yeniden okur; pencere öne gelince de çağrılır, çünkü sistemin animasyon ayarı bildirim göndermez.</summary>
    public static void Apply()
    {
        SystemMotion.Refresh();
        IsDay = Settings.Theme switch
        {
            ThemeMode.Day => true,
            ThemeMode.Dusk => false,
            _ => Application.Current!.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Light,
        };
        var resources = Application.Current!.Resources;
        foreach ((string key, string dusk, string day) in Colors)
        {
            var color = Color.Parse(IsDay ? day : dusk);
            if ((resources.TryGetValue(key, out object? old) ? old as ImmutableSolidColorBrush : null)?.Color != color)
                resources[key] = new ImmutableSolidColorBrush(color);
        }
        Changed?.Invoke();
    }
}
