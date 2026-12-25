using System.Diagnostics;
using System.Globalization;
using NodaTime;

namespace mawqoot;

/// <param name="At">On the clock of the place.</param>
/// <param name="Date">The day this belongs to. The parts of the night belong to the day before that night.</param>
internal sealed record PrayerEvent(Moment Moment, DateOnly Date, DateTimeOffset At, AlertMode Mode)
{
    public bool IsJumuah => Moment == Moment.Dhuhr && At.DayOfWeek == DayOfWeek.Friday;

    /// <summary>Equal apart from the alert, which the user can change at any moment.</summary>
    public bool IsSameTimeAs(PrayerEvent? other) => other is not null && this with { Mode = other.Mode } == other;
}

/// <summary>Knows what the widget counts down to, and moves on by itself.</summary>
/// <param name="zone">The time zone of the place. Null for the one of this PC.</param>
internal sealed class Schedule(Settings settings, DateTimeZone? zone = null)
{
    private static readonly TimeSpan s_nowDuration = TimeSpan.FromMinutes(10);

    private PrayerEvent? _dismissed;
    private int _reminderMinutes;
    private DateTimeOffset _lastTick;

    /// <summary>Null until there is a location.</summary>
    public PrayerEvent? Current { get; private set; }

    /// <summary>When the countdown to <see cref="Current"/> began.</summary>
    public DateTimeOffset Start { get; private set; }

    public PrayerAlert? Alert { get; private set; }

    /// <summary>The user's choice, or else the one of the country. Needs a location.</summary>
    public CalculationMethod Method => settings.Method ?? PrayerTimes.MethodFor(settings.Place!.CountryCode);

    // Worked out from the clock every time, so sleep, clock changes and new settings need no special handling.
    public AlertEvent Tick(DateTimeOffset now)
    {
        // The clock was set back, so what already happened will happen again. Windows itself corrects less than this.
        if (_lastTick - now > TimeSpan.FromSeconds(30)) Current = _dismissed = null;
        _lastTick = now;

        var (start, current) = Find(now);
        Start = start;
        if (current != Current || settings.ReminderMinutes != _reminderMinutes)
        {
            // What has already arrived must not ring again.
            var isOver = Alert is { HasArrived: true } && current is not null && current.IsSameTimeAs(Current);
            Current = current;
            _reminderMinutes = settings.ReminderMinutes;
            if (!isOver) Alert = current is null ? null : new(current.At, current.Mode, settings.ReminderMinutes);
        }

        return Alert?.Tick(now) ?? AlertEvent.None;
    }

    /// <summary>Stops the reminders or, once the time has come, moves on to the next countdown.</summary>
    public void Dismiss(DateTimeOffset now)
    {
        Alert?.Dismiss();
        if (Alert is { HasArrived: true }) _dismissed = Current;
        Tick(now);
    }

    private (DateTimeOffset Start, PrayerEvent? Current) Find(DateTimeOffset now)
    {
        if (settings.Place is null) return default;
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var events = Enumerable.Range(-2, 5).SelectMany(offset => GetDay(today.AddDays(offset))).OrderBy(e => e.At).ToArray();
        for (var i = 1; i < events.Length - 1; i++)
        {
            var (current, next) = (events[i], events[i + 1]);
            var isNow = Alert is { HasArrived: true } && current.IsSameTimeAs(Current);
            var end = current.Mode == AlertMode.Quiet && !isNow ? current.At : current.At + s_nowDuration;
            if (now < (end < next.At ? end : next.At) && !current.IsSameTimeAs(_dismissed)) return (events[i - 1].At, current);
        }

        throw new UnreachableException();
    }

    public List<PrayerEvent> GetDay(DateOnly date)
    {
        var times = GetTimes(date);
        var tomorrow = GetTimes(date.AddDays(1));
        var sunset = times[(int)Moment.Maghrib];
        var night = tomorrow[(int)(settings.NightEndsAtSunrise ? Moment.Sunrise : Moment.Fajr)] - sunset;
        var events = times.Append(RoundToMinute(sunset + night / 3)).Append(RoundToMinute(sunset + night / 2)).Append(RoundToMinute(sunset + night * 2 / 3))
            .Select((at, i) => new PrayerEvent((Moment)i, date, ToPlaceTime(at), settings.ModeOf((Moment)i))).ToList();

        // On short summer nights these can fall before Isha or after Fajr, where they mean nothing.
        events.RemoveAll(e => e.Moment.IsPartOfNight() && (e.Mode == AlertMode.Hidden || e.At <= times[(int)Moment.Isha] || e.At >= tomorrow[(int)Moment.Fajr]));
        return events;
    }

    public DateTimeOffset ToPlaceTime(DateTimeOffset time) => zone is null ? time.ToLocalTime() : time.ToOffset(zone.GetUtcOffset(Instant.FromDateTimeOffset(time)).ToTimeSpan());

    /// <summary>The times of a day on the calendar of the place. Near the date line that is not always the day the sun is at.</summary>
    public List<PrayerEvent> GetCalendarDay(DateOnly day) => GetDay(day.AddDays(day.DayNumber - CalendarDayOf(GetDay(day)).DayNumber));

    public static DateOnly CalendarDayOf(List<PrayerEvent> events) => DateOnly.FromDateTime(events[(int)Moment.Dhuhr].At.DateTime);

    /// <summary>What the sky looks like outside.</summary>
    public Sky GetSky(DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var points = Enumerable.Range(-2, 5).SelectMany(offset =>
        {
            var times = GetTimes(today.AddDays(offset));
            var (fajr, sunrise, sunset, isha) = (times[(int)Moment.Fajr], times[(int)Moment.Sunrise], times[(int)Moment.Maghrib], times[(int)Moment.Isha]);
            var day = sunset - sunrise;
            return new (DateTimeOffset At, Sky Sky)[] { (fajr, Sky.Night), (fajr + (sunrise - fajr) * 0.6, Sky.Dawn), (sunrise, Sky.Dawn), (sunrise + day * 0.2, Sky.Morning), (sunrise + day * 0.45, Sky.Day), (sunrise + day * 0.7, Sky.Day), (sunrise + day * 0.89, Sky.Late), (sunset, Sky.Sunset), (isha, Sky.Night) };
        }).OrderBy(point => point.At).ToArray();
        var next = Array.FindIndex(points, point => point.At > now);
        var (from, to) = (points[next - 1], points[next]);
        return Sky.Blend(from.Sky, to.Sky, (now - from.At) / (to.At - from.At));
    }

    /// <summary>The date of the Umm al-Qura calendar, plus the user's adjustment. The day starts at Maghrib.</summary>
    /// <returns>Null outside the years that calendar covers, 1900 to 2077.</returns>
    public (int Day, int Month, int Year)? GetHijriDate(DateTimeOffset now)
    {
        var date = DateOnly.FromDateTime(now.UtcDateTime).AddDays(2);
        while (GetTimes(date.AddDays(-1))[(int)Moment.Maghrib] > now) date = date.AddDays(-1);
        var day = date.AddDays(settings.HijriDaysAdded).ToDateTime(default);
        var calendar = new UmAlQuraCalendar();
        if (day < calendar.MinSupportedDateTime || day > calendar.MaxSupportedDateTime) return null;
        return (calendar.GetDayOfMonth(day), calendar.GetMonth(day), calendar.GetYear(day));
    }

    private DateTimeOffset[] GetTimes(DateOnly date)
    {
        var place = settings.Place!;
        var times = PrayerTimes.Calculate(date, place.Latitude, place.Longitude, Method, settings.HanafiAsr, settings.FarNorthRule);
        return [.. times.Select((time, i) => time.AddMinutes(settings.MinutesAdded.GetValueOrDefault((Moment)i)))];
    }

    private static DateTimeOffset RoundToMinute(DateTimeOffset time) => DateTimeOffset.FromUnixTimeSeconds((time.ToUnixTimeSeconds() + 30) / 60 * 60);

    [Conditional("DEBUG")]
    public static void SelfCheck()
    {
        // Reference: AlAdhan API, Makkah, 19 December 2026.
        var settings = new Settings { Place = new("Makkah", "SA", 21.4225, 39.8262) };
        var schedule = new Schedule(settings);
        static DateTimeOffset At(int day, int hour, int minute, int second = 0) => new(2026, 12, day, hour, minute, second, TimeSpan.FromHours(3));
        Moment? Next(DateTimeOffset now) { schedule.Tick(now); return schedule.Current?.Moment; }

        Debug.Assert(schedule.GetDay(new(2026, 12, 19)).Take(6).Select(e => e.At).SequenceEqual(new[] { At(19, 5, 31), At(19, 6, 53), At(19, 12, 18), At(19, 15, 22), At(19, 17, 43), At(19, 19, 13) }), "Matches the API");
        Debug.Assert(Next(At(19, 6, 0)) == Moment.Sunrise, "Fajr is followed by its end");
        Debug.Assert(Next(At(19, 6, 53)) == Moment.Dhuhr, "A quiet time passes without a Now");
        Debug.Assert(Next(At(19, 12, 18)) == Moment.Dhuhr && schedule.Alert!.HasArrived && Next(At(19, 12, 27, 59)) == Moment.Dhuhr, "A prayer shows Now for 10 minutes");
        Debug.Assert(Next(At(19, 12, 28)) == Moment.Asr && schedule.Start == At(19, 12, 18), "Then the next countdown, measured from the prayer");
        Next(At(19, 15, 23));
        schedule.Dismiss(At(19, 15, 23));
        Debug.Assert(schedule.Current!.Moment == Moment.Maghrib, "Dismissing Now moves on");
        Debug.Assert(Next(At(19, 20, 0)) == Moment.FirstThird && schedule.Current!.At == At(19, 21, 39) && Next(At(19, 22, 0)) == Moment.Midnight && Next(At(20, 0, 0)) == Moment.LastThird && Next(At(20, 3, 0)) == Moment.Fajr, "The night");
        Debug.Assert(Next(At(19, 12, 0)) == Moment.Dhuhr, "Follows the clock when it is set back");
        Next(At(19, 12, 18));
        schedule.Dismiss(At(19, 12, 19));
        Debug.Assert(Next(At(19, 12, 1)) == Moment.Dhuhr && !schedule.Alert!.HasArrived, "Also back to before an alert that is over");

        Next(At(19, 12, 18));
        settings.Modes[Moment.Dhuhr] = AlertMode.Quiet;
        Debug.Assert(schedule.Tick(At(19, 12, 19)) == AlertEvent.None && schedule.Current!.Moment == Moment.Dhuhr, "Turning an alert off does not cut Now short");
        settings.Modes[Moment.Dhuhr] = AlertMode.All;
        Debug.Assert(schedule.Tick(At(19, 12, 20)) == AlertEvent.None && schedule.Alert!.HasArrived, "Turning it on again does not repeat the alert");
        schedule.Dismiss(At(19, 12, 20));
        settings.Modes[Moment.Dhuhr] = AlertMode.AtTime;
        Debug.Assert(Next(At(19, 12, 21)) == Moment.Asr, "Nor does it bring back a dismissed prayer");
        settings.Modes.Clear();

        Debug.Assert(schedule.GetHijriDate(At(19, 17, 42)) == (10, 7, 1448) && schedule.GetHijriDate(At(19, 17, 43)) == (11, 7, 1448) && schedule.GetHijriDate(At(20, 1, 0)) == (11, 7, 1448), "The Hijri day starts at Maghrib");
        settings.HijriDaysAdded = -1;
        Debug.Assert(schedule.GetHijriDate(At(19, 12, 0)) == (9, 7, 1448) && schedule.GetHijriDate(At(19, 12, 0).AddYears(100)) is null, "It can be adjusted");
        settings.Modes[Moment.Midnight] = AlertMode.Hidden;
        Debug.Assert(Next(At(19, 22, 0)) == Moment.LastThird, "Isha can end at Fajr");

        var apia = new Schedule(new() { Place = new("Apia", "WS", -13.8333, -171.7667) }, ClockRules.GetZone("Pacific/Apia")).GetCalendarDay(new(2026, 12, 18));
        Debug.Assert(apia[(int)Moment.Dhuhr] is { IsJumuah: true, At: { Day: 18, Hour: 12 or 13 } }, "Another place has its own clock and calendar");

        var own = new Settings { Place = settings.Place, Method = CalculationMethod.Egypt, HanafiAsr = true, HijriDaysAdded = 1, MinutesAdded = { [Moment.Dhuhr] = 5 } };
        var (abroad, nearby) = (own.ForCity(new("Apia", "WS", -13.8333, -171.7667)), own.ForCity(new("Riyadh", "SA", 24.6877, 46.7219)));
        Debug.Assert(abroad is { Place.Name: "Apia", Method: null, HanafiAsr: true, HijriDaysAdded: 1, MinutesAdded.Count: 0 } && nearby.Method == CalculationMethod.Egypt && own is { Place.Name: "Makkah", Method: CalculationMethod.Egypt, MinutesAdded.Count: 1 }, "Another city keeps the user's choices, but not the minutes or another country's method");
    }
}
