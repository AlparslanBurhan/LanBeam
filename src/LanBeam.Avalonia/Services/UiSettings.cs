using System.Text.Json;
using System.Text.Json.Serialization;

namespace LanBeam.Ui.Services;

public enum MotionMode { System, On, Off }
public enum ThemeMode { System, Dusk, Day }

/// <summary>Yalnız arayüzü ilgilendiren tercihler: veri klasöründeki ui.json (Core ayarlarından ayrı).</summary>
public sealed class UiSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private string? _path;

    public MotionMode Motion { get; set; }
    public ThemeMode Theme { get; set; }

    public static UiSettings Load(string directory)
    {
        string path = Path.Combine(directory, "ui.json");
        UiSettings settings = new();
        try
        {
            if (File.Exists(path)) settings = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(path), Json) ?? settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { } // okunamayan görünüm tercihi: varsayılan
        settings._path = path;
        return settings;
    }

    public void Save()
    {
        if (_path is null) return;
        try { File.WriteAllText(_path, JsonSerializer.Serialize(this, Json)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // tercih bu oturumda yine geçerli
    }
}
