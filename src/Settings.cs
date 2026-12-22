using System.Text.Json;
using System.Text.Json.Serialization;

namespace Noryvi;

public sealed class SavedTab
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
}

public sealed class Settings
{
    public string HomePage { get; set; } = "https://duckduckgo.com/";
    public string SearchEngine { get; set; } = "DuckDuckGo";
    public bool BlockAds { get; set; } = true;

    /// <summary>Engine-level memory flags (low-end-device mode, V8 optimize-for-size). Needs restart.</summary>
    public bool EcoEngine { get; set; } = true;

    /// <summary>
    /// Off by default: software rendering removes the GPU process's 50-120 MB.
    /// Turn on for heavy video, WebGL or games. Needs restart.
    /// </summary>
    public bool GpuAcceleration { get; set; } = false;

    /// <summary>Balanced | Strong | Extreme — how aggressively background tabs are put to sleep.</summary>
    public string MemorySaver { get; set; } = "Strong";

    public bool RestoreSession { get; set; } = true;
    public List<SavedTab> Session { get; set; } = new();
    public int ActiveIndex { get; set; }

    public int WinX { get; set; } = int.MinValue;
    public int WinY { get; set; }
    public int WinW { get; set; }
    public int WinH { get; set; }
    public bool WinMaximized { get; set; }

    [JsonIgnore]
    public (int SleepSeconds, int UnloadMinutes, int MaxAwakeTabs) Saver => MemorySaver switch
    {
        "Balanced" => (60, 30, 6),
        "Extreme" => (5, 1, 1),
        _ => (15, 5, 3),
    };

    public static readonly Dictionary<string, string> Engines = new()
    {
        ["DuckDuckGo"] = "https://duckduckgo.com/?q=",
        ["Google"] = "https://www.google.com/search?q=",
        ["Bing"] = "https://www.bing.com/search?q=",
        ["Brave"] = "https://search.brave.com/search?q=",
    };

    public string SearchUrl(string query) =>
        (Engines.TryGetValue(SearchEngine, out var u) ? u : Engines["DuckDuckGo"]) + Uri.EscapeDataString(query);

    /// <summary>Extra Chromium switches appended to the engine command line (power users).</summary>
    public string ExtraBrowserArgs { get; set; } = "";

    /// <summary>Data folder. Set NORYVI_HOME to use another (e.g. portable) location.</summary>
    public static string DataDir { get; } =
        Environment.GetEnvironmentVariable("NORYVI_HOME") is { Length: > 0 } home ? home :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NORYVI");

    static string FilePath => Path.Combine(DataDir, "settings.json");

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize(File.ReadAllText(FilePath), SettingsJson.Default.Settings) ?? new();
        }
        catch { /* corrupt settings: start fresh */ }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
        }
        catch { /* non-fatal */ }
    }
}

[JsonSerializable(typeof(Settings))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class SettingsJson : JsonSerializerContext { }
