using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Windows.UI.Notifications;

namespace mawqoot;

internal static class Notifier
{
    public const string Dismiss = "dismiss";
    public const string Snooze = "snooze";
    public const string UsePlace = "use-place";
    public const string KeepPlace = "keep-place";
    public const string ReviewSettings = "review-settings";

    // One tag, so a new notification replaces the previous one.
    private const string Tag = "prayer";
    private const string PlaceTag = "place";

    /// <param name="onAction">Called on a background thread when a notification button is pressed.</param>
    public static async Task StartAsync(Action<string> onAction)
    {
        var manager = AppNotificationManager.Default;

        // Before Register, otherwise pressing a button starts a second copy of the app.
        manager.NotificationInvoked += (_, e) =>
        {
            if (e.Arguments.TryGetValue("action", out var action)) onAction(action);
        };
        manager.Register();
        await manager.RemoveAllAsync(); // Left over from a previous run.
    }

    /// <summary>Whether Do Not Disturb is on, also when Windows turned it on for a game or a presentation.</summary>
    // shortcut: always false before Windows 11 22H2, which has no way to ask. Drop the check when 22H2 becomes the minimum.
    public static bool IsDoNotDisturbOn =>
        OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621)
        && ToastNotificationManager.GetDefault().NotificationMode != ToastNotificationMode.Unrestricted;

    /// <param name="sound">Null is silent.</param>
    /// <param name="ignoreDoNotDisturb">Shows it as an alarm, which Windows lets through.</param>
    public static void Show(string title, string body, AppNotificationSoundEvent? sound, bool canSnooze, bool ignoreDoNotDisturb)
    {
        var builder = new AppNotificationBuilder()
            .SetTag(Tag)
            // Both stay on screen until the user responds or the app removes them.
            .SetScenario(ignoreDoNotDisturb ? AppNotificationScenario.Alarm : AppNotificationScenario.Reminder)
            .AddText(title)
            .AddText(body);
        if (sound is { } audio) builder.SetAudioEvent(audio);
        else builder.MuteAudio();
        if (canSnooze) builder.AddButton(new AppNotificationButton(Text.Get("Snooze")).AddArgument("action", Snooze));
        builder.AddButton(new AppNotificationButton(Text.Get("Dismiss")).AddArgument("action", Dismiss));

        var manager = AppNotificationManager.Default;
        if (manager.Setting != AppNotificationSetting.Enabled) throw new InvalidOperationException($"Notifications are turned off: {manager.Setting}");
        manager.Show(builder.BuildNotification());
    }

    public static void ShowPlaceUpdated(string place) =>
        ShowPlace(new AppNotificationBuilder().AddText(Text.Format("PlaceUpdated", place)).AddText(Text.Get("PlaceUpdatedBody")));

    /// <summary>The place changed, and the user has to look at their settings for it.</summary>
    public static void AskAboutMove(string place, MoveQuestion question) =>
        ShowPlace(new AppNotificationBuilder().AddText(Text.Format("PlaceUpdated", place)).AddText(Text.Format("MoveNotice_" + question.Kind, question.From.Place.Name))
            .AddButton(new AppNotificationButton(Text.Get("MoveReview")).AddArgument("action", ReviewSettings)));

    public static void AskPlace(Place found, Place current) =>
        ShowPlace(new AppNotificationBuilder().AddText(Text.Format("PlaceAsk", Cities.FullNameOf(found))).AddText(Text.Format("PlaceAskBody", Cities.FullNameOf(current)))
            .AddButton(new AppNotificationButton(Text.Format("PlaceUse", found.Name)).AddArgument("action", UsePlace))
            .AddButton(new AppNotificationButton(Text.Format("PlaceKeep", current.Name)).AddArgument("action", KeepPlace)));

    public static void ShowMovedToTray() =>
        ShowPlace(new AppNotificationBuilder().AddText(Text.Get("TrayMoved")).AddText(Text.Get("TrayMovedBody")), "tray");

    // Silent, and it waits in the notification center. Windows holds it back during Do Not Disturb.
    private static void ShowPlace(AppNotificationBuilder builder, string tag = PlaceTag)
    {
        var manager = AppNotificationManager.Default;
        if (manager.Setting == AppNotificationSetting.Enabled) manager.Show(builder.SetTag(tag).MuteAudio().BuildNotification());
    }

    /// <summary>Removes the prayer notification, but not a question about the location.</summary>
    public static async Task ClearAsync() => await AppNotificationManager.Default.RemoveByTagAsync(Tag);

    public static async Task ClearAllAsync() => await AppNotificationManager.Default.RemoveAllAsync();
}
