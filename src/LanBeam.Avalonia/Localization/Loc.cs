using System.Globalization;
using Avalonia;

namespace LanBeam.Ui.Localization;

/// <summary>
/// Arayüz dili. Çeviriler C# tablosunda tutulur (Strings.cs, DiagnosticStrings.cs); Apply() bunları
/// Application kaynaklarına yazar, XAML {DynamicResource Str_...} kullanır ve dil canlı değişir.
/// "_Mac" son ekli anahtar varsa macOS'ta asıl anahtarın yerine geçer.
/// </summary>
public static partial class Loc
{
    public static string CurrentLanguage { get; private set; } = "tr";
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("tr-TR");
    public static event Action? LanguageChanged;

    public static string Resolve(string? setting)
    {
        if (setting is "tr" or "en") return setting;
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
    }

    public static void Apply(string language)
    {
        CurrentLanguage = language is "tr" or "en" ? language : "en";
        Culture = CultureInfo.GetCultureInfo(CurrentLanguage == "en" ? "en-US" : "tr-TR");
        var res = Application.Current!.Resources;
        foreach (string key in Strings.Keys.Concat(DiagnosticStrings.Keys))
            res[key] = Get(key);
        LanguageChanged?.Invoke();
    }

    public static bool Has(string key) => Strings.ContainsKey(key) || DiagnosticStrings.ContainsKey(key);

    public static string Get(string key)
    {
        if (OperatingSystem.IsMacOS() && Has(key + "_Mac")) key += "_Mac";
        if (!Strings.TryGetValue(key, out (string Tr, string En) v) && !DiagnosticStrings.TryGetValue(key, out v))
            return key;
        return CurrentLanguage == "en" ? v.En : v.Tr;
    }

    public static string Format(string key, params object[] args) => string.Format(Culture, Get(key), args);
}
