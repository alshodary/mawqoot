using System.Text.Json;
using System.Text.Json.Serialization;

namespace mawqoot;

/// <summary>In the order of the taskbar library's placements.</summary>
internal enum WidgetPosition { Automatic, FarLeft, BesideClock, BesideStart }

internal enum AlertMode { Hidden, Quiet, AtTime, All }

/// <summary>Everything the user can choose, saved as JSON.</summary>
internal sealed class Settings
{
    // Packaged apps get this redirected to %LOCALAPPDATA%\Packages\<package>\LocalCache\Local\mawqoot.
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "mawqoot");
    private static readonly string s_path = Path.Combine(Folder, "settings.json");

    /// <summary>Null until the user finishes the setup.</summary>
    public Place? Place { get; set; }

    /// <summary>Follow the location that Windows reports.</summary>
    public bool DetectPlace { get; set; }

    /// <summary>Check regularly whether the PC moved, also when the user chose a city.</summary>
    public bool WatchPlace { get; set; } = true;

    /// <summary>Ask Open-Meteo for the weather, which tells it the nearest city.</summary>
    public bool ShowWeather { get; set; } = true;

    /// <summary>Where the PC was when the user chose to keep their city.</summary>
    public Place? DeclinedPlace { get; set; }

    /// <summary>Null picks the method of the country.</summary>
    public CalculationMethod? Method { get; set; }
    public bool HanafiAsr { get; set; }
    public FarNorthRule FarNorthRule { get; set; }
    public bool NightEndsAtSunrise { get; set; }
    /// <summary>The month starts when the moon is seen, so countries can be a day or two apart.</summary>
    public int HijriDaysAdded { get; set; }
    public int ReminderMinutes { get; set; } = 10;
    public bool IgnoreDoNotDisturb { get; set; }
    public WidgetPosition Position { get; set; }

    /// <summary>Adds the debug window to the right-click menu.</summary>
    public bool DeveloperMode { get; set; }

    public Dictionary<Moment, AlertMode> Modes { get; set; } = [];
    public Dictionary<Moment, int> MinutesAdded { get; set; } = [];

    public AlertMode ModeOf(Moment moment) => Modes.TryGetValue(moment, out var mode) ? mode : moment.IsPrayer() ? AlertMode.All : AlertMode.Quiet;

    /// <exception cref="Exception">The file is damaged or unreadable.</exception>
    public static Settings Load()
    {
        if (!File.Exists(s_path)) return new();
        var settings = JsonSerializer.Deserialize(File.ReadAllText(s_path), SettingsJson.Default.Settings) ?? throw new JsonException("The file is empty.");
        if (settings.Place is { } place && !(Math.Abs(place.Latitude) <= 90 && Math.Abs(place.Longitude) <= 180)) throw new JsonException("The coordinates are invalid.");
        settings.ReminderMinutes = Math.Clamp(settings.ReminderMinutes, 1, 60);
        settings.HijriDaysAdded = Math.Clamp(settings.HijriDaysAdded, -2, 2);
        settings.MinutesAdded = settings.MinutesAdded.ToDictionary(pair => pair.Key, pair => Math.Clamp(pair.Value, -60, 60));
        return settings;
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        // In two steps, so a crash or power cut cannot leave half a file.
        File.WriteAllText(s_path + ".new", JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
        File.Move(s_path + ".new", s_path, overwrite: true);
    }
}

internal sealed record Place(string Name, string CountryCode, double Latitude, double Longitude);

// Generated code, because reflection does not survive trimming in release builds.
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
