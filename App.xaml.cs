using Deskband11Lib.Core;
using Deskband11Lib.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications.Builder;
using Windows.Networking.Connectivity;
using WinUIEx;

namespace mawqoot;

public partial class App : Application
{
    /// <summary>The logo for title bars, Alt+Tab and Task Manager, in the theme of the app.</summary>
    internal static string WindowIcon => Path.Combine(AppContext.BaseDirectory, "Assets", Current.RequestedTheme == ApplicationTheme.Dark ? "WindowIcon-dark.ico" : "WindowIcon-light.ico");

    // The library gives up measuring taskbar buttons after 15 s, but waits forever if there is no taskbar at all.
    private static readonly TimeSpan AttachTimeout = TimeSpan.FromSeconds(30);

    private static readonly string s_logPath = Path.Combine(Settings.Folder, "error.log");

    private readonly Settings _settings = LoadSettings();
    private readonly Schedule _schedule;
    private readonly WeatherWatch _weather;

    // The library reads these again all the time, so a new placement moves the widget at once.
    private readonly TaskbarContentHostOptions _hostOptions = new() { PreferredWidth = 172, PreferredHeight = 48 };
    private readonly DispatcherTimer _timer = new();
    private DateTimeOffset _lastTick = Clock.Now;
    private DateTimeOffset? _notificationExpires;
    private DateTimeOffset _nextPlaceCheck;
    private bool _isCheckingPlace;
    private bool _isLocationBlocked;
    private bool _hasLoggedPlaceError;
    private Place? _foundPlace;
    private MainWindow? _window;
    private TaskbarContentHost? _host;
    private TaskViewWatch? _taskView;
    // On a centered taskbar, the widget moves to the other side while its own side has no room at all.
    private bool _isOnOtherSide;
    private double? _roomWhenLeft;
    private double _roomDifference;
    private TrayCountdown? _tray;
    private bool _hasToldAboutTray;
    private PanelWindow? _panel;
    private long _panelClosedAt = -1000;
    private SettingsWindow? _settingsWindow;
    private DebugWindow? _debugWindow;

    public App()
    {
        PrayerAlert.SelfCheck();
        Settings.SelfCheck();
        Schedule.SelfCheck();
        PlaceWatch.SelfCheck();
        Weather.SelfCheck();
        WeatherWatch.SelfCheck();
        TrayCountdown.SelfCheck();
        _schedule = new(_settings);
        _weather = new(_settings);
        _weather.Failed += (_, exception) => LogError("Could not get the weather", exception);
        ClockRules.Failed += (_, exception) => LogError("Could not update the time zone rules", exception);
        PlaceWidget();
        InitializeComponent();
        UnhandledException += (_, e) => LogError("Unhandled UI error", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogError("Unhandled error", e.ExceptionObject);
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var dispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();

        // Starting the app again opens the settings of the copy that is already running.
        var mainInstance = AppInstance.FindOrRegisterForKey("main");
        if (!mainInstance.IsCurrent)
        {
            await mainInstance.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            Exit();
            return;
        }

        mainInstance.Activated += (_, _) => dispatcher.TryEnqueue(ShowSettings);
        try
        {
            await Notifier.StartAsync(action => dispatcher.TryEnqueue(() => OnNotificationAction(action)));
        }
        catch (Exception exception)
        {
            LogError("Notifications are unavailable", exception);
        }

        _timer.Tick += (_, _) => OnTick();
        ScheduleNextTick();
        _timer.Start();
        // Another network often means another place. Not at once, because the new connection needs a moment.
        NetworkInformation.NetworkStatusChanged += _ => dispatcher.TryEnqueue(() =>
        {
            var soon = DateTimeOffset.Now.AddMinutes(1);
            if (_nextPlaceCheck > soon) _nextPlaceCheck = soon;
        });
        _taskView = new(PlaceWidget);
        OnTick();
        await ShowWidgetAsync();
        if (_settings.Place is null) ShowSettings();
    }

    private static Settings LoadSettings()
    {
        try
        {
            return Settings.Load();
        }
        catch (Exception exception)
        {
            LogError("Could not read the settings, starting over", exception);
            return new();
        }
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save();
        }
        catch (Exception exception)
        {
            LogError("Could not save the settings", exception);
        }
    }

    private void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new(_settings);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Failed += (_, exception) => LogError("A setting could not be changed", exception);
            _settingsWindow.Changed += (_, _) =>
            {
                if (_settings.DetectPlace) _isLocationBlocked = false;
                _isOnOtherSide = false; // The user may have chosen another position.
                PlaceWidget();
                if (!_settings.DeveloperMode) EndDebug();
                SaveSettings();
                OnTick();
            };
        }

        _settingsWindow.Activate();
        _settingsWindow.SetForegroundWindow();
    }

    // Compares the real location with the one in use. Runs every 15 minutes, so also soon after the PC wakes up.
    private async Task CheckPlaceAsync()
    {
        if (_settings.Place is null || !_settings.WatchPlace || _isLocationBlocked || _isCheckingPlace) return;
        _isCheckingPlace = true;
        _nextPlaceCheck = DateTimeOffset.Now.AddMinutes(15);
        try
        {
            if (await Locator.DetectAsync() is { } fix) OnLocated(fix);
            else _isLocationBlocked = true; // Asking again would only annoy. The next start tries again.
        }
        catch (Exception exception)
        {
            // Normal without a connection, so once is enough.
            if (!_hasLoggedPlaceError) LogError("Could not check the location", exception);
            _hasLoggedPlaceError = true;
        }
        finally
        {
            _isCheckingPlace = false;
        }
    }

    private void OnLocated(Fix fix)
    {
        // The settings may have changed while Windows was looking.
        if (_settings.Place is not { } current || !_settings.WatchPlace) return;
        switch (PlaceWatch.Decide(current, _settings.DetectPlace, fix, _foundPlace, _settings.DeclinedPlace))
        {
            case PlaceChange.Update:
                if (!UsePlace(fix.Place) && PlaceWatch.IsFar(current, fix.Place)) NotifyPlace(() => Notifier.ShowPlaceUpdated(Cities.FullNameOf(fix.Place)));
                break;
            case PlaceChange.Ask:
                _foundPlace = fix.Place;
                NotifyPlace(() => Notifier.AskPlace(fix.Place, current));
                break;
        }
    }

    /// <returns>Whether the user was asked about their settings.</returns>
    private bool UsePlace(Place place)
    {
        var isAsking = _settings.MoveTo(place);
        _foundPlace = null;
        SaveSettings();
        _settingsWindow?.ShowPlace();
        OnTick();
        if (isAsking) NotifyPlace(() => Notifier.AskAboutMove(Cities.FullNameOf(place), _settings.Question!));
        return isAsking;
    }

    private static void NotifyPlace(Action show)
    {
        try
        {
            show();
        }
        catch (Exception exception)
        {
            LogError("Could not show a notification", exception);
        }
    }

    private void OnTick()
    {
        ScheduleNextTick();
        var now = Clock.Now;
        if (DateTimeOffset.Now >= _nextPlaceCheck) _ = CheckPlaceAsync();
        if (now.Minute != _lastTick.Minute) TimeZoneInfo.ClearCachedData(); // Otherwise a new time zone is only noticed after a restart.
        _lastTick = now;

        var alertEvent = _schedule.Tick(now);
        if (alertEvent != AlertEvent.None) Notify(alertEvent, _schedule.Current!, now);

        if (DateTimeOffset.Now >= _notificationExpires)
        {
            _notificationExpires = null;
            _ = ClearNotificationsAsync();
        }

        PlaceWidget(); // Windows does not always tell when Task View closes.
        _weather.Tick();
        ClockRules.Tick();
        _window?.Update(now);
        UpdateTray(now);
        _panel?.Update(now);
        _debugWindow?.Update(now);
    }

    private void ShowDebug()
    {
        if (_debugWindow is null)
        {
            _debugWindow = new(_schedule, OnTick, OnLocated);
            _debugWindow.Closed += (_, _) => _debugWindow = null;
        }

        _debugWindow.Activate();
    }

    // Nothing may stay pretended once the user cannot open the debug window any more.
    private void EndDebug()
    {
        _debugWindow?.Close();
        Clock.Set(DateTimeOffset.Now);
        WeatherWatch.Pretended = null;
    }

    // Closes by itself after 30 s. The widget keeps showing the alert until it is snoozed or dismissed.
    private void Notify(AlertEvent alertEvent, PrayerEvent prayer, DateTimeOffset now)
    {
        try
        {
            if (!_settings.IgnoreDoNotDisturb && Notifier.IsDoNotDisturbOn) return;
            var hasArrived = alertEvent == AlertEvent.Arrived;
            var kind = prayer.Moment.IsPrayer() ? "Prayer" : prayer.Moment.ToString();
            var minutes = Text.Minutes((int)Math.Ceiling((prayer.At - now).TotalMinutes));
            AppNotificationSoundEvent? sound = alertEvent switch
            {
                AlertEvent.Arrived => AppNotificationSoundEvent.Alarm2,
                AlertEvent.Reminder => AppNotificationSoundEvent.Reminder,
                _ => null,
            };
            Notifier.Show(Text.Format((hasArrived ? "Arrived_" : "Soon_") + kind, Text.NameOf(prayer), minutes), Text.Get((hasArrived ? "ArrivedBody_" : "SoonBody_") + kind), sound, canSnooze: !hasArrived, _settings.IgnoreDoNotDisturb);
            _notificationExpires = DateTimeOffset.Now.AddSeconds(30);
        }
        catch (Exception exception)
        {
            LogError("Could not show a notification", exception);
        }
    }

    private void OnNotificationAction(string action)
    {
        var now = Clock.Now;
        if (action == Notifier.UsePlace && _foundPlace is { } found) UsePlace(found);
        else if (action == Notifier.KeepPlace && _foundPlace is not null)
        {
            _settings.DeclinedPlace = _foundPlace;
            _foundPlace = null;
            SaveSettings();
        }
        else if (action == Notifier.ReviewSettings)
        {
            ShowSettings();
            _settingsWindow!.FocusQuestion();
        }
        else if (action == Notifier.Snooze) _schedule.Alert?.Snooze();
        else if (action == Notifier.Dismiss) _schedule.Dismiss(now);
        _window?.Update(now);
        _panel?.Update(now);
    }

    private static async Task ClearNotificationsAsync()
    {
        try
        {
            await Notifier.ClearAsync();
        }
        catch (Exception exception)
        {
            LogError("Could not clear the notifications", exception);
        }
    }

    private MainWindow CreateWindow(Microsoft.UI.Xaml.Media.SystemBackdrop backdrop)
    {
        var window = new MainWindow(backdrop, _schedule, _settings);
        window.DebugRequested += (_, _) => ShowDebug();
        window.GetFoundPlace = () => _foundPlace?.Name;
        window.PlaceRequested += (_, _) => OnNotificationAction(Notifier.UsePlace);
        window.SettingsRequested += (_, _) => ShowSettings();
        window.GetWeather = () => _weather.Current;
        window.PanelRequested += (_, widget) => TogglePanel(widget);
        window.DismissRequested += OnDismissRequested;
        window.Closed += (_, _) =>
        {
            // Not when a recreated window has already taken over. Waits, because the app exits right after this.
            if (window != _window) return;
            Task.Run(Notifier.ClearAllAsync).Wait(TimeSpan.FromSeconds(2));
            _tray?.Dispose();
            _panel?.Close();
            _settingsWindow?.Close();
            _debugWindow?.Close();
        };
        return window;
    }

    private async void OnDismissRequested(object? sender, EventArgs e)
    {
        OnNotificationAction(Notifier.Dismiss);
        await ClearNotificationsAsync();
    }

    private void TogglePanel(Windows.Graphics.RectInt32 widget)
    {
        if (_panel is not null)
        {
            _panel.Close();
            _panelClosedAt = -1000;
            return;
        }

        // In a normal window, the click that should close the panel has already done so by taking its focus. The taskbar does not take it.
        if (_window?.SystemBackdrop is MicaBackdrop && Environment.TickCount64 - _panelClosedAt < 500) return;
        _panel = new(_schedule, _settings, _weather, widget);
        _panel.DismissRequested += OnDismissRequested;
        _panel.AlertChanged += (_, _) =>
        {
            SaveSettings();
            _settingsWindow?.ShowPrayers();
            OnTick();
        };
        // The panel closes by itself when the settings take the focus.
        _panel.PlaceRequested += (_, _) =>
        {
            ShowSettings();
            _settingsWindow!.FocusCity();
        };
        _panel.Closed += (_, _) =>
        {
            _panel = null;
            _panelClosedAt = Environment.TickCount64;
        };
        _panel.Activate();
        _panel.SetForegroundWindow();
    }

    // A fixed 1 s interval drifts, which makes the countdown skip a second now and then.
    private void ScheduleNextTick() => _timer.Interval = TimeSpan.FromMilliseconds(1000 - DateTime.Now.Millisecond);

    // Next to Start, the buttons would slide over the widget in Task View. It waits at the edge until a desktop is chosen.
    private void PlaceWidget()
    {
        var position = _settings.Position == WidgetPosition.BesideStart && TaskViewWatch.IsOpen ? WidgetPosition.FarLeft : _settings.Position;
        if (_settings.Position == WidgetPosition.Automatic) _isOnOtherSide = false; // The library already takes the side with more room.
        if (_isOnOtherSide) position = position == WidgetPosition.BesideClock ? WidgetPosition.FarLeft : WidgetPosition.BesideClock;
        var placement = (TaskbarContentPlacement)position;
        if (_hostOptions.Placement == placement) return;
        _hostOptions.Placement = placement;
        _host?.RefreshLayout();
        _window?.SettleSoon(); // The room on the new side may happen to be the same.
    }

    // The widget measured its room and picked a layout for it.
    private void OnWidgetSettled(MainWindow window, double room)
    {
        if (window != _window || _host is not { } host) return;
        if (_hostOptions.PreferredWidth != window.WantedWidth)
        {
            _hostOptions.PreferredWidth = window.WantedWidth;
            host.RefreshLayout();
        }

        if (TaskViewWatch.IsOpen) return; // The buttons jump around until a desktop is chosen.

        // Only a centered taskbar has another side, and a side taskbar has its own layout.
        var canMove = !host.IsTaskbarVertical && _settings.Position != WidgetPosition.Automatic && host.GetTaskbarAlignment() == TaskbarAlignment.Center;
        if (canMove && !_isOnOtherSide && window.CurrentFit == MainWindow.Fit.None)
        {
            _isOnOtherSide = true;
            _roomWhenLeft = room;
            PlaceWidget();
            return;
        }

        if (canMove && _isOnOtherSide)
        {
            if (_roomWhenLeft is { } left)
            {
                // Opening or closing apps changes both sides alike, so their difference shows when the own side has room again.
                // shortcut: the weather button changing its width also changes the difference. The widget then comes back too early once and measures again.
                _roomDifference = left - room;
                _roomWhenLeft = null;
            }
            else if (room + _roomDifference >= MainWindow.SmallestWidth + 6)
            {
                _isOnOtherSide = false;
                PlaceWidget();
                return;
            }
        }

        // No room on either side: the countdown waits next to the clock.
        ShowTray(window.CurrentFit == MainWindow.Fit.None);
    }

    private void ShowTray(bool show)
    {
        if (show == (_tray?.IsVisible ?? false)) return;
        if (show && _tray is null)
        {
            try
            {
                _tray = new(
                    selected: () => TogglePanel(AtCursor()),
                    menu: () => _window?.ShowMenu());
            }
            catch (Exception exception)
            {
                LogError("Could not add the tray icon", exception);
                return;
            }
        }

        _tray!.Show(show);
        UpdateTray(Clock.Now);
        if (show && !_hasToldAboutTray)
        {
            _hasToldAboutTray = true;
            NotifyPlace(Notifier.ShowMovedToTray);
        }

        // The panel opens around the icon, which is under the mouse.
        static Windows.Graphics.RectInt32 AtCursor() => GetCursorPos(out var cursor) ? new(cursor.X, cursor.Y, 1, 1) : default;
    }

    // Two characters at most fit in a tray icon: hours, then minutes, then "Now". The tooltip has the whole countdown.
    private void UpdateTray(DateTimeOffset now)
    {
        if (_tray is not { IsVisible: true } tray || _schedule is not { Current: { } current, Alert: { } alert }) return;
        var name = Text.NameOf(current);
        var remaining = current.At - now;
        // Rounded down, like the widget: 1m 30s left shows 1, and the last minute shows <1.
        var minutes = (int)Math.Max(0, remaining.TotalMinutes);
        var text = alert.HasArrived ? Text.Get("Now") : minutes >= 60 ? Text.Format("HoursShort", minutes / 60) : minutes >= 1 ? minutes.ToString() : "<1";
        var tooltip = alert.HasArrived ? $"{Text.Get("TimeFor")} {name}" : Text.Format("TrayTip", name, Text.Countdown(TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, remaining.TotalSeconds)))));
        // The colors of the widget: night, the gold reminder and the green arrival.
        var (background, ink) = !alert.IsActive ? (0x14182Fu, 0xFFFAEBu) : alert.HasArrived ? (0x07694Fu, 0xFFFAEBu) : (0xFFD24Au, 0x2B1700u);
        tray.Update(text, tooltip, background, ink);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Windows.Graphics.PointInt32 point);

    private async Task ShowWidgetAsync()
    {
        var window = _window = CreateWindow(new TransparentTintBackdrop());
        TaskbarContentHost? host = null;
        try
        {
            host = new TaskbarContentHost(window, (FrameworkElement)window.Content, _hostOptions);
            window.Closed += (_, _) => Detach(host);
            window.Settled += (_, room) => OnWidgetSettled(window, room);
            host.TaskbarEdgeChanged += (_, _) => window.IsVertical = host.IsTaskbarVertical;
            host.TaskbarWindowRecreationRequired += async (_, _) =>
            {
                Detach(host);
                await Task.Delay(1000); // Let the new taskbar settle, as the library's sample does.
                await ShowWidgetAsync();
                CloseIfAlive(window); // Only after the replacement exists: closing the last window exits the app.
            };

            await host.AttachWhenLayoutReadyAsync().WaitAsync(AttachTimeout);
            _host = host;
            window.IsVertical = host.IsTaskbarVertical;
            window.SettleSoon();
            window.Activate();
        }
        catch (Exception exception)
        {
            LogError("Could not attach to the taskbar, showing a normal window instead", exception);
            host?.Dispose();

            // Attaching strips the window's border and style, so fall back to a fresh one.
            _window = CreateWindow(new MicaBackdrop());
            _window.AppWindow.Resize(new(320, 180));
            _window.Activate();
            CloseIfAlive(window);
        }
    }

    private void Detach(TaskbarContentHost host)
    {
        if (_host == host) _host = null;
        host.Dispose();
    }

    // Explorer destroys the hosted window when it restarts, so there may be nothing left to close.
    private static void CloseIfAlive(MainWindow window)
    {
        if (window.IsWindowAlive()) window.Close();
    }

    private static void LogError(string message, object error)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(s_logPath)!);
            if (File.Exists(s_logPath) && new FileInfo(s_logPath).Length > 1_000_000) File.Move(s_logPath, s_logPath + ".old", overwrite: true);
            File.AppendAllText(s_logPath, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} {message}: {error}{Environment.NewLine}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Failing to log must not take the app down.
        }
    }
}
