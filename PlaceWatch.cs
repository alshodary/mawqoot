using System.Diagnostics;

namespace mawqoot;

/// <param name="Accuracy">In meters.</param>
/// <param name="IsRough">A guess, for example from the internet connection. A VPN can put it in another country.</param>
internal sealed record Fix(Place Place, double Accuracy, bool IsRough);

internal enum PlaceChange { None, Update, Ask }

/// <summary>Decides what to do when Windows reports where the PC is.</summary>
internal static class PlaceWatch
{
    // 25 km shifts prayer times by 1 to 2 minutes.
    private const double FarMeters = 25_000;

    /// <param name="follows">The user chose "Use my location", not a city.</param>
    /// <param name="asked">Places the user was already asked about.</param>
    public static PlaceChange Decide(Place current, bool follows, Fix fix, params Place?[] asked)
    {
        var distance = Distance(current, fix.Place);
        if (follows && !fix.IsRough) return distance > Math.Max(2_000, fix.Accuracy) ? PlaceChange.Update : PlaceChange.None;
        return distance > FarMeters + fix.Accuracy && !asked.Any(place => place is not null && !IsFar(place, fix.Place)) ? PlaceChange.Ask : PlaceChange.None;
    }

    public static bool IsFar(Place a, Place b) => Distance(a, b) > FarMeters;

    /// <summary>Whether the same mosque times can be expected.</summary>
    public static bool IsSameArea(Place a, Place b) => a.CountryCode == b.CountryCode && !IsFar(a, b);

    private static double Distance(Place a, Place b)
    {
        static double Radians(double degrees) => degrees * Math.PI / 180;
        var north = Math.Sin(Radians(b.Latitude - a.Latitude) / 2);
        var east = Math.Sin(Radians(b.Longitude - a.Longitude) / 2);
        var h = north * north + Math.Cos(Radians(a.Latitude)) * Math.Cos(Radians(b.Latitude)) * east * east;
        return 2 * 6_371_000 * Math.Asin(Math.Sqrt(Math.Min(1, h)));
    }

    [Conditional("DEBUG")]
    public static void SelfCheck()
    {
        Place toronto = new("Toronto", "CA", 43.65, -79.38), montreal = new("Montréal", "CA", 45.50, -73.57), suburb = new("Vaughan", "CA", 43.70, -79.38);
        Debug.Assert(Math.Abs(Distance(toronto, montreal) - 504_000) < 5_000, "Measures distances");
        Debug.Assert(Decide(toronto, true, new(montreal, 100, false)) == PlaceChange.Update, "Follows the PC");
        Debug.Assert(Decide(toronto, true, new(suburb, 100, false)) == PlaceChange.Update, "Also a few kilometers");
        Debug.Assert(Decide(toronto, true, new(suburb, 20_000, false)) == PlaceChange.None, "Not when the reading may be wrong by more than that");
        Debug.Assert(Decide(toronto, true, new(montreal, 100, true)) == PlaceChange.Ask, "Never trusts a guess");
        Debug.Assert(Decide(toronto, false, new(montreal, 100, false)) == PlaceChange.Ask, "Asks before replacing a chosen city");
        Debug.Assert(Decide(toronto, false, new(suburb, 100, false)) == PlaceChange.None, "Does not ask within the same area");
        Debug.Assert(Decide(toronto, false, new(montreal, 100, false), null, montreal) == PlaceChange.None, "Asks once");
    }
}
