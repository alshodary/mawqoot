using System.Diagnostics;
using System.Globalization;

namespace mawqoot;

internal enum Moment { Fajr, Sunrise, Dhuhr, Asr, Maghrib, Isha, FirstThird, Midnight, LastThird }

internal static class MomentExtensions
{
    public static bool IsPrayer(this Moment moment) => moment is <= Moment.Isha and not Moment.Sunrise;

    /// <summary>The optional times that divide the night.</summary>
    public static bool IsPartOfNight(this Moment moment) => moment > Moment.Isha;
}

/// <summary>How to limit Fajr and Isha where the summer twilight lasts very long or never ends.</summary>
internal enum FarNorthRule { AngleBased, OneSeventh, MiddleOfNight }

internal enum CalculationMethod
{
    MuslimWorldLeague, NorthAmerica, Egypt, Makkah, Karachi, Tehran, Jafari, Gulf, Kuwait, Qatar, Singapore, France,
    Turkey, Russia, Moonsighting, Dubai, Malaysia, Tunisia, Algeria, Indonesia, Morocco, Portugal, Jordan,
}

/// <summary>Calculates prayer times on this PC, with the formula and method values that the AlAdhan API publishes.</summary>
internal static class PrayerTimes
{
    // Sun angles below the horizon in degrees, or minutes after sunset (Maghrib) and after Maghrib (Isha).
    private readonly record struct Values(double Fajr, double Isha = 0, double IshaMinutes = 0, double Maghrib = 0, double MaghribMinutes = 0);

    private static Values GetValues(CalculationMethod method) => method switch
    {
        CalculationMethod.NorthAmerica => new(15, 15),
        CalculationMethod.Egypt => new(19.5, 17.5),
        CalculationMethod.Makkah => new(18.5, IshaMinutes: 90),
        CalculationMethod.Karachi or CalculationMethod.Tunisia => new(18, 18),
        CalculationMethod.Tehran => new(17.7, 14, Maghrib: 4.5),
        CalculationMethod.Jafari => new(16, 14, Maghrib: 4),
        CalculationMethod.Gulf => new(19.5, IshaMinutes: 90),
        CalculationMethod.Kuwait => new(18, 17.5),
        CalculationMethod.Qatar => new(18, IshaMinutes: 90),
        CalculationMethod.Singapore or CalculationMethod.Malaysia or CalculationMethod.Indonesia => new(20, 18),
        CalculationMethod.France => new(12, 12),
        CalculationMethod.Russia => new(16, 15),
        CalculationMethod.Dubai => new(18.2, 18.2),
        CalculationMethod.Morocco => new(19, 17),
        CalculationMethod.Portugal => new(18, IshaMinutes: 77, MaghribMinutes: 3),
        CalculationMethod.Jordan => new(18, 18, MaghribMinutes: 5),
        _ => new(18, 17), // Muslim World League, Turkey, Algeria. Moonsighting replaces both.
    };

    // Minutes that some authorities add on top of the astronomical time, to be safe. Fajr to Isha.
    private static int[] GetSafetyMinutes(CalculationMethod method) => method switch
    {
        CalculationMethod.Turkey => [0, -7, 5, 4, 7, 0],
        CalculationMethod.Portugal => [0, 0, 5, 0, 0, 0],
        CalculationMethod.Dubai => [0, 0, 3, 0, 3, 0],
        CalculationMethod.Morocco => [0, 0, 5, 0, 5, 0],
        _ => [0, 0, 0, 0, 0, 0],
    };

    public static CalculationMethod MethodFor(string country) => country switch
    {
        "US" or "CA" => CalculationMethod.NorthAmerica,
        "EG" or "SD" or "LY" => CalculationMethod.Egypt,
        "SA" or "YE" => CalculationMethod.Makkah,
        "PK" or "IN" or "BD" or "AF" => CalculationMethod.Karachi,
        "IR" => CalculationMethod.Tehran,
        "OM" or "BH" => CalculationMethod.Gulf,
        "KW" => CalculationMethod.Kuwait,
        "QA" => CalculationMethod.Qatar,
        "SG" => CalculationMethod.Singapore,
        "FR" => CalculationMethod.France,
        "TR" => CalculationMethod.Turkey,
        "RU" => CalculationMethod.Russia,
        "GB" or "IE" => CalculationMethod.Moonsighting,
        "AE" => CalculationMethod.Dubai,
        "MY" or "BN" => CalculationMethod.Malaysia,
        "TN" => CalculationMethod.Tunisia,
        "DZ" => CalculationMethod.Algeria,
        "ID" => CalculationMethod.Indonesia,
        "MA" => CalculationMethod.Morocco,
        "PT" => CalculationMethod.Portugal,
        "JO" => CalculationMethod.Jordan,
        _ => CalculationMethod.MuslimWorldLeague,
    };

    /// <summary>Fajr to Isha, indexed by <see cref="Moment"/> and rounded to the minute.</summary>
    public static DateTimeOffset[] Calculate(DateOnly date, double latitude, double longitude, CalculationMethod method, bool hanafi, FarNorthRule rule)
    {
        // Near the poles the sun may not rise or set. Then use the nearest latitude where it does.
        while (double.IsNaN(AngleTime(0.833, 6, -1)) || double.IsNaN(AngleTime(0.833, 18, 1))) latitude -= Math.Sign(latitude) * 0.5;

        var values = GetValues(method);
        var sunrise = AngleTime(0.833, 6, -1);
        var dhuhr = Noon(12);
        var asr = AngleTime(-Degrees(Math.Atan(1 / ((hanafi ? 2 : 1) + Math.Tan(Radians(Math.Abs(latitude - Sun(13).Declination)))))), 13, 1);
        var sunset = AngleTime(0.833, 18, 1);
        var night = 24 - (sunset - sunrise);

        double fajr, maghrib, isha;
        if (method == CalculationMethod.Moonsighting)
        {
            fajr = sunrise - SeasonalMinutes(date, latitude, 28.65, 19.44, 32.74, 48.10) / 60;
            maghrib = sunset;
            isha = sunset + SeasonalMinutes(date, latitude, 25.60, 2.05, -9.21, 6.14) / 60;
        }
        else
        {
            fajr = sunrise - Limit(sunrise - AngleTime(values.Fajr, 5, -1), values.Fajr);
            maghrib = values.Maghrib > 0 ? sunset + Limit(AngleTime(values.Maghrib, 18, 1) - sunset, values.Maghrib) : sunset + values.MaghribMinutes / 60;
            // Umm al-Qura delays Isha by 30 minutes in Ramadan. The API leaves this out.
            var ramadanMinutes = method == CalculationMethod.Makkah && IsRamadan(date) ? 30 : 0;
            isha = values.IshaMinutes > 0 ? maghrib + (values.IshaMinutes + ramadanMinutes) / 60 : sunset + Limit(AngleTime(values.Isha, 18, 1) - sunset, values.Isha);
        }

        var midnight = new DateTimeOffset(date, TimeOnly.MinValue, TimeSpan.Zero);
        var safety = GetSafetyMinutes(method);
        return [.. new[] { fajr, sunrise, dhuhr, asr, maghrib, isha }.Select((hours, i) => midnight.AddMinutes(Math.Floor((hours - longitude / 15) * 60 + 0.5) + safety[i]))];

        // The longest allowed time between the sun and the horizon event. NaN means the sun never gets that low.
        double Limit(double hours, double angle)
        {
            var longest = night * (rule switch { FarNorthRule.OneSeventh => 1 / 7.0, FarNorthRule.MiddleOfNight => 0.5, _ => angle / 60 });
            return hours <= longest ? hours : longest;
        }

        // Solar hours when the sun is this many degrees below the horizon, before (-1) or after (1) noon.
        double AngleTime(double angle, double guess, int direction)
        {
            var declination = Radians(Sun(guess).Declination);
            var lat = Radians(latitude);
            var cosine = (-Math.Sin(Radians(angle)) - Math.Sin(declination) * Math.Sin(lat)) / (Math.Cos(declination) * Math.Cos(lat));
            return Noon(guess) + direction * Degrees(Math.Acos(cosine)) / 15;
        }

        double Noon(double guess) => 12 - Sun(guess).EquationOfTime;

        (double Declination, double EquationOfTime) Sun(double hour)
        {
            var days = date.DayNumber - new DateOnly(2000, 1, 1).DayNumber - 0.5 + (hour - longitude / 15) / 24;
            var anomaly = Radians(357.529 + 0.98560028 * days);
            var mean = 280.459 + 0.98564736 * days;
            var ecliptic = Radians(mean + 1.915 * Math.Sin(anomaly) + 0.020 * Math.Sin(2 * anomaly));
            var tilt = Radians(23.439 - 0.00000036 * days);
            var ascension = Degrees(Math.Atan2(Math.Cos(tilt) * Math.Sin(ecliptic), Math.Cos(ecliptic)));
            return (Degrees(Math.Asin(Math.Sin(tilt) * Math.Sin(ecliptic))), Math.IEEERemainder(mean - ascension, 360) / 15);
        }
    }

    // moonsighting.com: minutes of twilight, interpolated between six points of the year that starts at the winter solstice.
    private static double SeasonalMinutes(DateOnly date, double latitude, double winter, double equinox, double late, double summer)
    {
        var solstice = latitude >= 0 ? new DateOnly(date.Year, 12, 21) : new DateOnly(date.Year, 6, 21);
        if (date < solstice) solstice = solstice.AddYears(-1);
        var day = date.DayNumber - solstice.DayNumber;

        ReadOnlySpan<(int Day, double Factor)> points = [(0, winter), (91, equinox), (137, late), (183, summer), (229, late), (275, equinox), (366, winter)];
        var i = 1;
        while (day > points[i].Day) i++;
        var (from, to) = (points[i - 1], points[i]);
        var factor = from.Factor + (to.Factor - from.Factor) * (day - from.Day) / (to.Day - from.Day);
        return 75 + factor / 55 * Math.Abs(latitude);
    }

    private static bool IsRamadan(DateOnly date)
    {
        var calendar = new UmAlQuraCalendar();
        var time = date.ToDateTime(TimeOnly.MinValue);
        return time <= calendar.MaxSupportedDateTime && calendar.GetMonth(time) == 9;
    }

    private static double Radians(double degrees) => degrees * Math.PI / 180;

    private static double Degrees(double radians) => radians * 180 / Math.PI;
}
