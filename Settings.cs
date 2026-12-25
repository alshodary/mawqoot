using System.Diagnostics;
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

    /// <summary>Where the method, minutes and Hijri date were chosen. Null means at <see cref="Place"/>.</summary>
    public Place? ChoicesPlace { get; set; }

    /// <summary>What was in use in other places. It comes back when the user returns.</summary>
    public List<SavedChoices> Saved { get; set; } = [];

    /// <summary>What the user still has to decide after moving. Null if nothing.</summary>
    public MoveQuestion? Question { get; set; }

    [JsonIgnore]
    public Choices Choices
    {
        get => new(Method, HijriDaysAdded, MinutesAdded);
        // A copy, so that a later change does not reach what was saved.
        private set => (Method, HijriDaysAdded, MinutesAdded) = (value.Method, value.HijriDaysAdded, new(value.MinutesAdded));
    }

    public AlertMode ModeOf(Moment moment) => Modes.TryGetValue(moment, out var mode) ? mode : moment.IsPrayer() ? AlertMode.All : AlertMode.Quiet;

    /// <summary>The user's own place changed. Brings back what they used there before, or else asks what to do with their choices.</summary>
    /// <returns>Whether there is something new to ask.</returns>
    public bool MoveTo(Place place)
    {
        var chosenAt = ChoicesPlace ?? Place;
        (Place, DeclinedPlace) = (place, null);
        if (chosenAt is null || PlaceWatch.IsSameArea(chosenAt, place))
        {
            ChoicesPlace = chosenAt ?? place;
            return false;
        }

        var used = Choices;
        // A question without an answer moves along, and places on the way are not worth saving.
        var from = Question is { } open && open.IsUntouched(used) ? open.From : new SavedChoices(chosenAt, used);
        Saved.RemoveAll(saved => PlaceWatch.IsSameArea(saved.Place, from.Place));
        Saved.Add(from);
        ChoicesPlace = place;

        if (Saved.Find(saved => PlaceWatch.IsSameArea(saved.Place, place)) is { } known)
        {
            Choices = known.Choices;
            Question = known.Choices.IsDefault || known.Choices.IsSameAs(used) ? null : new(MoveQuestionKind.Restored, known);
        }
        else
        {
            var isAbroad = from.Place.CountryCode != place.CountryCode;
            Choices = isAbroad ? Choices.Default : from.Choices;
            Question = from.Choices.IsDefault ? null : new(isAbroad ? MoveQuestionKind.UseHere : MoveQuestionKind.StillFits, from);
        }

        return Question is not null;
    }

    /// <param name="use">Whether to use the choices that the question is about, or the default ones. Null leaves the settings as they are.</param>
    public void Answer(bool? use)
    {
        if (Question is not { } question) return;
        if (use is { } previous) Choices = previous ? question.From.Choices : Choices.Default;
        Question = null;
    }

    /// <summary>The same choices for another city, to look at its times. Not for saving.</summary>
    public Settings ForCity(Place place)
    {
        var settings = (Settings)MemberwiseClone();
        settings.Place = place;
        // The user's own minutes are for their own mosque, and their own method is for their own country.
        settings.MinutesAdded = [];
        if (place.CountryCode != Place?.CountryCode) settings.Method = null;
        return settings;
    }

    /// <exception cref="Exception">The file is damaged or unreadable.</exception>
    public static Settings Load()
    {
        if (!File.Exists(s_path)) return new();
        var settings = JsonSerializer.Deserialize(File.ReadAllText(s_path), SettingsJson.Default.Settings) ?? throw new JsonException("The file is empty.");
        if (settings.Place is { } place && !(Math.Abs(place.Latitude) <= 90 && Math.Abs(place.Longitude) <= 180)) throw new JsonException("The coordinates are invalid.");
        settings.ReminderMinutes = Math.Clamp(settings.ReminderMinutes, 1, 60);
        settings.Choices = settings.Choices.Clamped();
        settings.Saved = [.. settings.Saved.Select(saved => saved.Clamped())];
        if (settings.Question is { } question) settings.Question = question with { From = question.From.Clamped() };
        return settings;
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        // In two steps, so a crash or power cut cannot leave half a file.
        File.WriteAllText(s_path + ".new", JsonSerializer.Serialize(this, SettingsJson.Default.Settings));
        File.Move(s_path + ".new", s_path, overwrite: true);
    }

    [Conditional("DEBUG")]
    public static void SelfCheck()
    {
        Place cairo = new("Cairo", "EG", 30.06, 31.25), giza = new("Giza", "EG", 30.01, 31.21), alexandria = new("Alexandria", "EG", 31.2, 29.92), istanbul = new("Istanbul", "TR", 41.01, 28.95), athens = new("Athens", "GR", 37.98, 23.73);
        var settings = new Settings();
        Debug.Assert(!settings.MoveTo(cairo) && !settings.MoveTo(istanbul) && !settings.MoveTo(cairo), "Nothing to ask with the usual settings");

        settings = new() { Place = cairo, Method = CalculationMethod.Karachi, HijriDaysAdded = 1, HanafiAsr = true, MinutesAdded = { [Moment.Dhuhr] = 5 } };
        bool IsOwn() => settings is { Method: CalculationMethod.Karachi, HijriDaysAdded: 1 } && settings.MinutesAdded[Moment.Dhuhr] == 5;
        Debug.Assert(!settings.MoveTo(giza) && settings.Question is null && IsOwn(), "Does not ask within the same area");
        Debug.Assert(settings.MoveTo(alexandria) && settings.Question is { Kind: MoveQuestionKind.StillFits, From.Place.Name: "Cairo" } && IsOwn(), "Another city keeps them, but asks");
        Debug.Assert(!settings.MoveTo(cairo) && settings.Question is null && IsOwn(), "Going back changes nothing, so there is nothing to ask");

        Debug.Assert(settings.MoveTo(istanbul) && settings is { Question.Kind: MoveQuestionKind.UseHere, HanafiAsr: true } && settings.Choices.IsDefault, "Another country starts afresh and asks");
        Debug.Assert(settings.MoveTo(athens) && settings.Question is { Kind: MoveQuestionKind.UseHere, From.Place.Name: "Cairo" } && settings.Saved.Count == 1, "An open question moves along");
        Debug.Assert(settings.MoveTo(alexandria) && settings.Question is { Kind: MoveQuestionKind.StillFits } && IsOwn(), "Also back to the same country");
        settings.Answer(false);
        Debug.Assert(settings.Question is null && settings.Choices.IsDefault, "The usual settings instead");
        Debug.Assert(settings.MoveTo(cairo) && settings.Question is { Kind: MoveQuestionKind.Restored } && IsOwn(), "They come back, and it says so");
        settings.Answer(true);
        Debug.Assert(IsOwn() && !settings.MoveTo(alexandria) && settings.Choices.IsDefault, "Every place keeps its own");

        settings.MoveTo(cairo);
        settings.MoveTo(istanbul);
        settings.Answer(true);
        settings.MinutesAdded[Moment.Dhuhr] = 7;
        Debug.Assert(settings.MoveTo(cairo) && IsOwn() && settings.MoveTo(istanbul) && settings.MinutesAdded[Moment.Dhuhr] == 7, "Using them elsewhere makes a copy");
        settings.MinutesAdded[Moment.Dhuhr] = 9;
        settings.Answer(true);
        Debug.Assert(settings.MinutesAdded[Moment.Dhuhr] == 7, "Previous means previous, also after an edit");
        settings.Question = new(MoveQuestionKind.Restored, new(istanbul, settings.Choices));
        settings.Answer(false);
        settings.MoveTo(cairo);
        settings.Answer(true);
        Debug.Assert(!settings.MoveTo(istanbul) && settings.Choices.IsDefault, "Asks only once for a place");
    }
}

/// <summary>What fits the mosques of one place. The other settings belong to the user, wherever they are.</summary>
internal sealed record Choices(CalculationMethod? Method, int HijriDaysAdded, Dictionary<Moment, int> MinutesAdded)
{
    public static Choices Default => new(null, 0, []);

    [JsonIgnore]
    public bool IsDefault => IsSameAs(Default);

    public bool IsSameAs(Choices other) => Method == other.Method && HijriDaysAdded == other.HijriDaysAdded
        && Enum.GetValues<Moment>().All(moment => MinutesAdded.GetValueOrDefault(moment) == other.MinutesAdded.GetValueOrDefault(moment));

    public Choices Clamped() => new(Method, Math.Clamp(HijriDaysAdded, -2, 2), MinutesAdded.ToDictionary(pair => pair.Key, pair => Math.Clamp(pair.Value, -60, 60)));
}

internal sealed record SavedChoices(Place Place, Choices Choices)
{
    public SavedChoices Clamped() => this with { Choices = Choices.Clamped() };
}

/// <summary>UseHere: another country, where the usual settings are in use for now. StillFits: another city, where the user's own stay in use. Restored: back where the user was before.</summary>
internal enum MoveQuestionKind { UseHere, StillFits, Restored }

/// <param name="From">The choices it is about, and where they were made.</param>
internal sealed record MoveQuestion(MoveQuestionKind Kind, SavedChoices From)
{
    /// <summary>The user has neither answered nor changed the settings since.</summary>
    public bool IsUntouched(Choices current) => Kind == MoveQuestionKind.UseHere ? current.IsDefault : current.IsSameAs(From.Choices);
}

internal sealed record Place(string Name, string CountryCode, double Latitude, double Longitude);

// Generated code, because reflection does not survive trimming in release builds.
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(Settings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
