using System.Diagnostics;

namespace mawqoot;

internal enum AlertEvent { None, SilentReminder, Reminder, Arrived }

/// <summary>Decides when to alert for one time. The widget and the notifications both follow this state.</summary>
internal sealed class PrayerAlert(DateTimeOffset target, AlertMode mode, int reminderMinutes)
{
    private DateTimeOffset _nextReminder = mode == AlertMode.All ? target.AddMinutes(-reminderMinutes) : DateTimeOffset.MaxValue;
    private bool _hasReminded;

    public bool IsActive { get; private set; }

    public bool HasArrived { get; private set; }

    /// <summary>Returns the event that starts now, if any. Reminders repeat every minute until dismissed.</summary>
    public AlertEvent Tick(DateTimeOffset now)
    {
        if (HasArrived || mode == AlertMode.Quiet) return AlertEvent.None;
        if (now >= target)
        {
            HasArrived = IsActive = true;
            return AlertEvent.Arrived;
        }

        if (now < _nextReminder) return AlertEvent.None;
        // The next whole minute before the prayer (9:00, 8:00, ...), however late this reminder was.
        // An early first reminder (15 minutes or more) is followed by a pause until the last 10 minutes.
        var minutesLeft = Math.Ceiling((target - now).TotalMinutes);
        _nextReminder = target.AddMinutes(-Math.Min(minutesLeft - 1, 10));
        IsActive = true;

        var hasSound = !_hasReminded || minutesLeft == 5;
        _hasReminded = true;
        return hasSound ? AlertEvent.Reminder : AlertEvent.SilentReminder;
    }

    public void Dismiss()
    {
        IsActive = false;
        _nextReminder = DateTimeOffset.MaxValue;
    }

    /// <summary>Quiet until the next reminder.</summary>
    public void Snooze()
    {
        if (!HasArrived) IsActive = false;
    }

    [Conditional("DEBUG")]
    public static void SelfCheck()
    {
        var target = DateTimeOffset.UnixEpoch;
        DateTimeOffset Left(int minutes, double seconds) => target - TimeSpan.FromSeconds(minutes * 60 + seconds);

        var alert = new PrayerAlert(target, AlertMode.All, 10);
        Debug.Assert(alert.Tick(Left(10, 1)) == AlertEvent.None, "Too early");
        Debug.Assert(alert.Tick(Left(10, 0)) == AlertEvent.Reminder && alert.IsActive, "Sound 10 minutes before");
        Debug.Assert(alert.Tick(Left(9, 1)) == AlertEvent.None && alert.IsActive, "Ignoring keeps the alert on");
        Debug.Assert(alert.Tick(Left(8, 59.9)) == AlertEvent.SilentReminder, "Silent at 9 minutes, even if the tick is late");
        alert.Snooze();
        Debug.Assert(alert.Tick(Left(8, 1)) == AlertEvent.None && !alert.IsActive, "Quiet while snoozed");
        Debug.Assert(alert.Tick(Left(8, 0)) == AlertEvent.SilentReminder && alert.IsActive, "Snooze ends on the minute, not a minute after the click");
        Debug.Assert(alert.Tick(Left(4, 59.9)) == AlertEvent.Reminder, "Sound at 5 minutes");
        alert.Dismiss();
        Debug.Assert(alert.Tick(Left(3, 0)) == AlertEvent.None && !alert.IsActive, "Stays dismissed");
        Debug.Assert(alert.Tick(Left(0, 0)) == AlertEvent.Arrived && alert.IsActive, "Arrival shows even after a dismissal");
        alert.Snooze();
        Debug.Assert(alert.IsActive && alert.Tick(Left(-1, 0)) == AlertEvent.None, "Arrival cannot be snoozed and does not repeat");

        alert = new(target, AlertMode.All, 15);
        Debug.Assert(alert.Tick(Left(15, 0)) == AlertEvent.Reminder && alert.Tick(Left(14, 0)) == AlertEvent.None && alert.Tick(Left(10, 0)) == AlertEvent.SilentReminder, "Pauses until the last 10 minutes");
        alert = new(target, AlertMode.AtTime, 10);
        Debug.Assert(alert.Tick(Left(5, 0)) == AlertEvent.None && alert.Tick(Left(0, 0)) == AlertEvent.Arrived, "Can alert only at the time itself");
        alert = new(target, AlertMode.Quiet, 10);
        Debug.Assert(alert.Tick(Left(0, 0)) == AlertEvent.None && !alert.IsActive, "Can stay quiet");
    }
}
