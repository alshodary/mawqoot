using Microsoft.Windows.ApplicationModel.Resources;

namespace mawqoot;

/// <summary>Reads the translatable texts in Strings\(language)\Resources.resw.</summary>
internal static class Text
{
    private static readonly ResourceLoader s_loader = new();

    public static string Get(string key) => s_loader.GetString(key);

    public static string Format(string key, params object[] values) => string.Format(Get(key), values);

    public static string NameOf(Moment moment) => Get("Moment_" + moment);

    public static string NameOf(PrayerEvent e) =>
        e.IsJumuah ? Get("Jumuah") : NameOf(e.Moment);

    /// <summary>For a list, where the time is when the first third of the night is over.</summary>
    public static string RowNameOf(PrayerEvent e) => e.Moment == Moment.FirstThird ? Get("FirstThirdEnds") : NameOf(e);

    public static string ArabicNameOf(PrayerEvent e) => Get("Arabic_" + (e.IsJumuah ? "Jumuah" : e.Moment.ToString()));

    public static string Minutes(int minutes) => minutes == 1 ? Get("OneMinute") : Format("Minutes", minutes);

    public static string Countdown(TimeSpan remaining) => remaining.ToString(remaining.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss");
}
