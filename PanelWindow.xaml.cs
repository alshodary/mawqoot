using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using static mawqoot.CardScene;

namespace mawqoot;

/// <summary>The list of times that opens next to the widget. A real window, because XAML popups crash inside the taskbar.</summary>
public sealed partial class PanelWindow : Window
{
    private const double RowHeight = 44;
    private const float Radius = 8; // Of the window and what reaches its edges. Buttons have half, like in Windows.
    internal const double PanelWidth = 420;
    internal const double CardHeight = 200;

    private static readonly TimeSpan s_moveTime = TimeSpan.FromSeconds(0.22);
    private static readonly AlertMode[] s_modes = [AlertMode.All, AlertMode.AtTime, AlertMode.Quiet];

    private static readonly FontFamily s_latin = new("ms-appx:///Assets/Fonts/Jost.ttf#Jost");
    private static readonly FontFamily s_arabic = new("ms-appx:///Assets/Fonts/ReemKufi.ttf#Reem Kufi");

    private readonly Schedule _schedule;
    private readonly RectInt32 _widget;
    private readonly bool _canAnimate = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
    private readonly Settings _settings;
    private readonly WeatherWatch _weather;
    private readonly SolidColorBrush _ink = Solid(0xFFF6F4FB);
    private readonly SolidColorBrush _dimInk = Solid(0xFFDEE3F5);
    private readonly SolidColorBrush _gold = Solid(0xFFFFD98F);
    private readonly List<Slot> _slots = [];
    private Schedule _view; // The user's own, or that of another city.
    private DateOnly? _day; // Null follows the clock.
    private WeatherWatch? _viewWeather; // Only for another city.
    private int _wheel;
    private readonly Compositor _compositor;
    private readonly CompositionEasingFunction _easing;
    private CompositionScopedBatch? _opening;
    private Slot? _open;
    private PrayerEvent? _current;
    private string _country = "";
    private DateTimeOffset _now;

    /// <param name="widget">Where the widget is on the screen, in pixels.</param>
    internal PanelWindow(Schedule schedule, Settings settings, WeatherWatch weather, RectInt32 widget)
    {
        _schedule = _view = schedule;
        _settings = settings;
        _weather = weather;
        _widget = widget;
        InitializeComponent();
        AppWindow.SetIcon(App.WindowIcon);
        _compositor = ElementCompositionPreview.GetElementVisual(Rows).Compositor;
        _easing = _compositor.CreateCubicBezierEasingFunction(new(0.23f, 1), new(0.32f, 1));
        SystemBackdrop = new WinUIEx.TransparentTintBackdrop(); // Not acrylic: some PCs show that as solid black.
        SmallStars.Data = MainWindow.Scatter(230, 440, 660, 5, (x, y, size) => CreateDot(x, y, 0.3 + 0.6 * size));
        BigStars.Data = MainWindow.Scatter(16, 440, 660, 11, (x, y, size) => CreateDot(x, y, 0.9 + 0.6 * size));
        Rays.Data = MainWindow.Scatter(16, 440, 660, 11, (x, y, size) => new GeometryGroup { Children = { new LineGeometry { StartPoint = new(x - 5, y), EndPoint = new(x + 5, y) }, new LineGeometry { StartPoint = new(x, y - 5), EndPoint = new(x, y + 5) } } });

        // The buttons have no background until the mouse is over them.
        Body.Resources["ButtonBackground"] = Solid(0);
        Body.Resources["ButtonBackgroundPointerOver"] = Solid(0x16FFFFFF);
        Body.Resources["ButtonBackgroundPressed"] = Solid(0x0DFFFFFF);
        Body.Resources["ButtonBorderBrush"] = Body.Resources["ButtonBorderBrushPointerOver"] = Body.Resources["ButtonBorderBrushPressed"] = Solid(0);

        ShowPlace(settings.Place!.Name, Cities.CountryOf(settings.Place));
        OtherCityText.Text = Text.Get("OtherCity");
        BackButton.Content = Text.Get("BackToNow");
        CityBox.PlaceholderText = Text.Get("CityBox/PlaceholderText");
        NoCityText.Text = Text.Get("NoCity");
        AutomationProperties.SetName(OtherCityButton, OtherCityText.Text);
        AutomationProperties.SetName(CityBox, CityBox.PlaceholderText);
        AutomationProperties.SetName(PreviousButton, Text.Get("PreviousDay"));
        AutomationProperties.SetName(NextButton, Text.Get("NextDay"));
        CityText.Foreground = DateText.Foreground = _ink;
        CountryText.Foreground = HijriText.Foreground = EditIcon.Foreground = _dimInk;
        CityText.FontFamily = DateText.FontFamily = CountryText.FontFamily = HijriText.FontFamily = CityBox.FontFamily = CityList.FontFamily = NoCityText.FontFamily = OtherCityText.FontFamily = BackButton.FontFamily = s_latin;

        Cloak(true); // Until it has its size and place, as Windows would show it large for a moment.
        AppWindow.SetPresenter(OverlappedPresenter.CreateForContextMenu());
        AppWindow.IsShownInSwitchers = false;
        Update(Clock.Now);
        Root.Loaded += (_, _) =>
        {
            MoveNextToWidget();
            var frames = 0;
            CompositionTarget.Rendering += Reveal;

            // The first frame still has the old size.
            void Reveal(object? sender, object e)
            {
                if (++frames < 3) return;
                CompositionTarget.Rendering -= Reveal;
                Cloak(false);
            }
        };
        Root.SizeChanged += (_, _) => ShowOpen(false);
        Closed += (_, _) => _opening = null;
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) Close();
        };
    }

    /// <summary>The user wants to change the city.</summary>
    public event EventHandler? PlaceRequested;

    /// <summary>The settings object is already up to date.</summary>
    public event EventHandler? AlertChanged;

    public event EventHandler? DismissRequested;

    private WeatherWatch Watch => _viewWeather ?? _weather;

    public void Update(DateTimeOffset now)
    {
        if (_view != _schedule) _view.Tick(now); // Its alerts go nowhere.
        if (_view.Current is not { } current) return;
        _viewWeather?.Tick();
        _now = now;
        if (!current.IsSameTimeAs(_current))
        {
            var isFollowing = _day is null;
            _current = current;
            if (isFollowing || _day == Today) ShowDay(null);
        }

        HijriText.Text = _view.GetHijriDate(_day is null ? now : _slots[(int)Moment.Dhuhr].Event.At) is var (day, month, year) ? Text.Format("HijriDate", day, Text.Get("HijriMonth_" + month), year) : "";
        if (_view != _schedule) CountryText.Text = $"{_view.ToPlaceTime(now):t} · {_country}";
        AutomationProperties.SetName(DateButton, Text.Format("ChangeDate", $"{DateText.Text}, {HijriText.Text}"));
        ShowSky();
        Paint(_open!);
        ShowTexts();
    }

    // Light text in both themes, because the sky is always dark enough for it.
    private void ShowSky()
    {
        var weather = Watch.Current;
        var sky = _view.GetSky(_now);
        if (weather is { } known) sky = sky.Under(known);
        (SkyStart.Color, SkyMiddle.Color, SkyEnd.Color) = (sky.Start, sky.Middle, sky.End);
        (Stars.Opacity, Clouds.Opacity, CloudBank.Opacity) = (sky.Stars, sky.Clouds, sky.Overcast);
        (Rain.Opacity, Snow.Opacity) = (weather?.Rain ?? 0, weather?.Snow ?? 0);
        (Fog.Opacity, Lightning.Opacity) = (weather is { IsFoggy: true } ? 1 : 0, weather is { IsThundery: true } ? 1 : 0);
        if (Rain.Opacity > 0) Rain.Data ??= MainWindow.Scatter(260, 460, 660, 1, (x, y, size) => new LineGeometry { StartPoint = new(x, y), EndPoint = new(x - 3 - 2 * size, y + 10 + 10 * size) });
        if (Snow.Opacity > 0) Snow.Data ??= MainWindow.Scatter(240, 440, 660, 1, (x, y, size) => CreateDot(x, y, 0.8 + 1.3 * size));
    }

    private void ShowPlace(string city, string country)
    {
        var isOwn = _view == _schedule;
        (CityText.Text, CountryText.Text, _country) = (city, country, country);
        EditIcon.Visibility = isOwn ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(PlaceButton, isOwn ? Text.Format("ChangePlace", $"{city}, {country}") : $"{city}, {country}. {Text.Get("OtherCity")}");
    }

    // The night belongs to the day before it, so this can be yesterday.
    private DateOnly Today => Schedule.CalendarDayOf(_view.GetDay(_current!.Date));

    /// <param name="day">Null for today, and to keep following the clock.</param>
    /// <param name="moment">What to open. Null for the current one today, and for the same as before on other days.</param>
    private void ShowDay(DateOnly? day, Moment? moment = null)
    {
        _day = day == Today ? null : day;
        moment ??= _day is null ? _current!.Moment : _open?.Event.Moment ?? Moment.Fajr;
        var events = _day is { } other ? _view.GetCalendarDay(other) : _view.GetDay(_current!.Date);
        var year = events[0].At.Year == _view.ToPlaceTime(_now).Year ? "" : " yyyy";
        DateText.Text = events[(int)Moment.Dhuhr].At.ToString("ddd, d MMMM" + year);
        ShowPage(Root);
        _open = null;
        _slots.Clear();
        Rows.Children.Clear();
        foreach (var e in events)
        {
            var slot = CreateRow(e);
            _slots.Add(slot);
            Rows.Children.Add(slot.Root);
        }

        Rows.Height = events.Count * RowHeight + CardHeight - RowHeight;

        // Not every day has all parts of the night.
        Open(_slots.Last(slot => slot.Event.Moment <= moment), isAnimated: false);
        BackButton.Visibility = _day is null && _view == _schedule ? Visibility.Collapsed : Visibility.Visible;
        if (Root.IsLoaded) MoveNextToWidget();
    }

    // The times, the calendar or the search.
    private void ShowPage(UIElement page)
    {
        // Back to where it was opened. As if clicked, because that shows no frame until the next Tab.
        if (page == Root && CityPage.Visibility == Visibility.Visible) OtherCityButton.Focus(FocusState.Pointer);
        if (page == Root && DayPage.Visibility == Visibility.Visible) DateButton.Focus(FocusState.Pointer);
        foreach (var other in new UIElement[] { Root, DayPage, CityPage }) other.Visibility = other == page ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Step(int days)
    {
        var day = Schedule.CalendarDayOf([.. _slots.Select(slot => slot.Event)]).AddDays(days);
        ShowDay(day, _open!.Event.Moment);
        Update(_now);
        if (!_canAnimate) return;
        var fade = _compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0.2f);
        fade.InsertKeyFrame(1, 1, _easing);
        fade.Duration = s_moveTime;
        ElementCompositionPreview.GetElementVisual(Rows).StartAnimation("Opacity", fade);
    }

    // The wheel goes from one time to the next, and stops at the first and the last.
    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        var wheel = e.GetCurrentPoint(Body).Properties;
        if (Root.Visibility == Visibility.Collapsed || wheel.IsHorizontalMouseWheel) return;
        e.Handled = true;

        // Windows has a setting for how many lines a step of the wheel scrolls. With the usual 3 lines it is one time, and more or fewer in proportion. Touchpads send parts of a step.
        if (!SystemParametersInfo(SpiGetWheelScrollLines, 0, out var lines, 0)) lines = 3;
        const int oneTime = 3 * 120;
        var distance = -wheel.MouseWheelDelta * (int)Math.Min(lines, 3 * _slots.Count); // The setting can also be a whole page.
        _wheel = Math.Sign(distance) == -Math.Sign(_wheel) ? distance : _wheel + distance;
        var index = _slots.IndexOf(_open!) + _wheel / oneTime;
        _wheel = index < 0 || index >= _slots.Count ? 0 : _wheel % oneTime;
        Open(_slots[Math.Clamp(index, 0, _slots.Count - 1)], _canAnimate);
    }

    private const uint SpiGetWheelScrollLines = 0x68;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out uint value, uint flags);

    private Slot CreateRow(PrayerEvent e)
    {
        var isSmall = !e.Moment.IsPrayer();
        var ink = e.IsSameTimeAs(_current) || e.IsJumuah ? _gold : e.At <= _now ? _dimInk : _ink;
        var name = new TextBlock { Text = Text.RowNameOf(e), FontFamily = s_latin, FontSize = isSmall ? 16 : 19, Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
        var note = new TextBlock { FontFamily = s_latin, FontSize = 14, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var time = new TextBlock { FontFamily = s_latin, Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
        AddTime(time, e.At, isSmall ? 20 : 25, isSmall ? 10 : 12);
        var content = new Grid { Children = { name, note, time } };
        foreach (var width in new GridLength[] { GridLength.Auto, new(1, GridUnitType.Star), GridLength.Auto }) content.ColumnDefinitions.Add(new() { Width = width });
        Grid.SetColumn(note, 1);
        Grid.SetColumn(time, 2);

        // The clear border keeps the background away from the edges of the glass, and can still be clicked.
        var button = new Button { Content = content, Height = RowHeight, Margin = new(16, 0, 16, 0), Padding = new(12, 0, 12, 0), CornerRadius = new(Radius), BorderThickness = new(4), BackgroundSizing = BackgroundSizing.InnerBorderEdge, FocusVisualMargin = new(1), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(button, $"{name.Text}, {e.At:t}");
        var row = new Grid { VerticalAlignment = VerticalAlignment.Top, Children = { button }, OpacityTransition = Fade() };
        var slot = new Slot(e, new Grid { Height = RowHeight, Children = { row } }, row, button, note);
        button.Click += (_, _) => Open(slot, _canAnimate);
        return slot;
    }

    // One time is always open, so the panel keeps its height.
    // This only moves, clips and fades, which the graphics card does by itself. It stays smooth while the app is busy, and a quick next step continues from wherever things are.
    private void Open(Slot open, bool isAnimated)
    {
        if (open == _open) return;
        if (_open is not null) _open.Row.Visibility = Visibility.Visible;
        _open = open;
        if (open.Card is null) AddCard(open);
        Paint(open);
        open.Card!.Visibility = Visibility.Visible;
        ShowTexts();

        var batch = _opening = isAnimated ? _compositor.CreateScopedBatch(CompositionBatchTypes.Animation) : null;
        if (batch is not null) batch.Completed += (_, _) =>
        {
            if (batch == _opening) HideClosed();
        };
        var shift = 0f;
        foreach (var slot in _slots)
        {
            var isOpen = slot == open;
            if (!isAnimated) slot.Root.Translation = new(0, shift, 0);
            else if (shift != slot.Shift)
            {
                var move = _compositor.CreateVector3KeyFrameAnimation();
                move.InsertKeyFrame(1, new(0, shift, 0), _easing);
                (move.Duration, move.Target) = (s_moveTime, "Translation");
                slot.Root.StartAnimation(move);
            }

            slot.Shift = shift;
            if (isOpen) shift = (float)(CardHeight - RowHeight);
            slot.Row.Opacity = isOpen ? 0 : 1;
            slot.Row.IsHitTestVisible = slot.Button.IsTabStop = !isOpen;
            if (slot.Card is null) continue;
            slot.Card.OpacityTransition = isAnimated ? Fade() : null; // Otherwise the panel opens with a hole in it.
            slot.Card.Opacity = isOpen ? 1 : 0;
            slot.Card.IsHitTestVisible = isOpen;
            var bottom = (float)(isOpen ? CardHeight : RowHeight);
            if (!isAnimated) (slot.Clip!.Bottom, slot.Light!.Size) = (bottom, new((float)PanelWidth, bottom));
            else
            {
                var grow = _compositor.CreateScalarKeyFrameAnimation();
                grow.InsertKeyFrame(1, bottom, _easing);
                grow.Duration = s_moveTime;
                slot.Clip!.StartAnimation("Bottom", grow);
                slot.Light!.StartAnimation("Size.Y", grow);
            }
        }

        if (batch is null) HideClosed();
        else batch.End();
        ShowOpen(isAnimated);
    }

    // Small screens do not have room for all times.
    private void ShowOpen(bool isAnimated)
    {
        if (Root.ScrollableHeight <= 0) return;
        var top = _slots.IndexOf(_open!) * RowHeight;
        Root.ChangeView(null, Math.Min(top, Math.Max(Root.VerticalOffset, top + CardHeight - Root.ViewportHeight)), null, !isAnimated);
    }

    // Invisible is not enough: a screen reader would still read them.
    private void HideClosed()
    {
        foreach (var slot in _slots)
        {
            slot.Row.Visibility = slot == _open ? Visibility.Collapsed : Visibility.Visible;
            if (slot.Card is not null) slot.Card.Visibility = slot == _open ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    // The place for the sky and the texts. The sky itself comes from Paint.
    private void AddCard(Slot slot)
    {
        var e = slot.Event;
        var ink = Solid(0xFFFFF8E8);
        var name = new TextBlock { Text = Text.RowNameOf(e), FontFamily = s_latin, FontSize = 23, Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
        var arabic = new TextBlock { Text = Text.ArabicNameOf(e), FontFamily = s_arabic, FontSize = 20, Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
        slot.Big = new() { FontFamily = s_latin, Foreground = ink, Margin = new(0, -2, 0, 0) };
        slot.Small = new() { FontFamily = s_latin, FontSize = 15, Foreground = ink, Margin = new(0, -5, 0, 0) };
        var texts = new StackPanel { Margin = new(32, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11, Children = { name, arabic } }, slot.Big, slot.Small } };
        if (_view == _schedule) texts.Children.Add(CreateButtons(slot, ink)); // Other cities have no alerts.

        // Cached, so it fades as one picture and not as layers that shine through each other.
        slot.Scene = new();
        var card = new Grid { CacheMode = new BitmapCache(), CornerRadius = new(Radius), BorderBrush = Solid(0x40FFF0D0), BorderThickness = new(1), Children = { slot.Scene, texts } };
        slot.Clip = _compositor.CreateRectangleClip(0, 0, (float)PanelWidth, (float)RowHeight, new(Radius), new(Radius), new(Radius), new(Radius)); // Grows with the space between the rows.
        ElementCompositionPreview.GetElementVisual(card).Clip = slot.Clip;

        // The colors of the horizon shine around the card.
        var glow = new Grid();
        slot.Glow = _compositor.CreateDropShadow();
        (slot.Glow.BlurRadius, slot.Glow.Opacity) = (26, 0.55f);
        slot.Light = _compositor.CreateSpriteVisual();
        (slot.Light.Size, slot.Light.Shadow) = (new((float)PanelWidth, (float)RowHeight), slot.Glow);
        ElementCompositionPreview.SetElementChildVisual(glow, slot.Light);

        slot.Card = new Grid { Height = CardHeight, Margin = new(0, 0, 0, RowHeight - CardHeight), VerticalAlignment = VerticalAlignment.Top, Opacity = 0, Children = { glow, card } };
        slot.Root.Children.Add(slot.Card);
    }

    // The sky at that time, with the weather of that hour as soon as it is known.
    private void Paint(Slot slot)
    {
        var e = slot.Event;
        var weather = Watch.At(e.At);
        if (slot.Scene!.Children.Count > 0 && slot.Weather == weather) return;
        slot.Weather = weather;

        var events = _view.GetDay(e.Date);
        var (sunrise, sunset) = (events[(int)Moment.Sunrise].At, events[(int)Moment.Maghrib].At);
        var clear = _view.GetSky(e.At);
        var isNight = clear.Stars > 0.5;
        var day = sunset - sunrise;
        var night = TimeSpan.FromDays(1) - day;
        var passed = Math.Clamp(!isNight ? (e.At - sunrise) / day : e.At < sunrise ? 1 - (sunrise - e.At) / night : (e.At - sunset) / night, 0, 1);
        var sky = weather is { } known ? clear.Under(known, dullness: 0.6) : clear; // Less dull than outside, so that Maghrib still looks like Maghrib.

        slot.Scene.Children.Clear();
        slot.Scene.Children.Add(CardScene.Create(sky, weather, isNight, passed));
        slot.Glow!.Color = sky.End;
    }

    // The bell goes through the kinds of alert. The other button is only there while an alert is running.
    private StackPanel CreateButtons(Slot slot, Brush ink)
    {
        var moment = slot.Event.Moment;
        var icon = new FontIcon { FontSize = 13 };
        var label = new TextBlock { FontFamily = s_latin, FontSize = 14 };
        var bell = CreateButton(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { icon, label } });
        slot.Dismiss = CreateButton(new TextBlock { Text = Text.Get("MenuDismiss"), FontFamily = s_latin, FontSize = 14 });
        slot.Dismiss.Click += (_, _) => DismissRequested?.Invoke(this, EventArgs.Empty);
        bell.Click += (_, _) =>
        {
            _settings.Modes[moment] = s_modes[(Array.IndexOf(s_modes, _settings.ModeOf(moment)) + 1) % s_modes.Length];
            ShowMode();
            AlertChanged?.Invoke(this, EventArgs.Empty);
        };
        ShowMode();
        return new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new(-2, 9, 0, 0), Children = { bell, slot.Dismiss } };

        void ShowMode()
        {
            var mode = _settings.ModeOf(moment);
            label.Text = Text.Get("Mode_" + mode);
            icon.Glyph = mode switch { AlertMode.All => "\uEA8F", AlertMode.AtTime => "\uE823", _ => "\uE7ED" }; // A bell, a clock and a silent bell.
            AutomationProperties.SetName(bell, $"{Text.Format("AlertFor", Text.NameOf(moment))}: {label.Text}");
        }

        Button CreateButton(UIElement content)
        {
            var button = new Button { Content = content, Height = 30, Padding = new(12, 0, 13, 1), CornerRadius = new(Radius / 2), BorderThickness = new(0) };
            (button.Resources["ButtonBackground"], button.Resources["ButtonBackgroundPointerOver"], button.Resources["ButtonBackgroundPressed"]) = (Solid(0x2CFFFFFF), Solid(0x48FFFFFF), Solid(0x1CFFFFFF));
            (button.Resources["ButtonForeground"], button.Resources["ButtonForegroundPointerOver"], button.Resources["ButtonForegroundPressed"]) = (ink, ink, ink);
            return button;
        }
    }

    private void ShowTexts()
    {
        foreach (var slot in _slots)
        {
            var e = slot.Event;
            var isCurrent = e.IsSameTimeAs(_current);
            if (!isCurrent && slot != _open) continue;
            var isNow = isCurrent && _view.Alert!.HasArrived;
            var isPast = e.At <= _now;
            var time = e.At.ToString("t");
            var parts = Split((e.At - _now).Duration(), isPast);
            var length = string.Join(' ', parts.Select(part => part.Number + "\u00A0" + part.Unit));
            if (isCurrent) slot.Note.Text = isNow ? Text.Get("Now") : Text.Format("TimeIn", length);
            if (slot != _open) continue;

            if (slot.Dismiss is not null) slot.Dismiss.Visibility = isCurrent && _view.Alert!.IsActive ? Visibility.Visible : Visibility.Collapsed;
            slot.Small!.Text = isNow ? Text.Format("TimeSince", time) : isCurrent ? Text.Format("TimeAt", time) : Text.Format(isPast ? "TimeAgo" : "TimeIn", length);
            var shown = isNow ? "now" : isCurrent ? length : "time"; // Only the current countdown is shown large.
            if (shown == slot.Shown) continue;
            slot.Shown = shown;
            slot.Big!.Inlines.Clear();
            if (isNow) slot.Big.Inlines.Add(new Run { Text = Text.Get("Now"), FontSize = 46 });
            else if (!isCurrent) AddTime(slot.Big, e.At, 46, 18);
            else
            {
                foreach (var (number, unit) in parts)
                {
                    if (slot.Big.Inlines.Count > 0) slot.Big.Inlines.Add(new Run { Text = " ", FontSize = 22 });
                    slot.Big.Inlines.Add(new Run { Text = number, FontSize = 46 });
                    slot.Big.Inlines.Add(new Run { Text = "\u2009" + unit, FontSize = 18 });
                }
            }
        }
    }

    // The widget has the seconds, so here they only appear in the last minute.
    private static List<(string Number, string Unit)> Split(TimeSpan time, bool isPast)
    {
        var seconds = (int)Math.Ceiling(time.TotalSeconds);
        if (seconds < 60 && !isPast) return [($"{seconds}", Text.Get("UnitSecond"))];
        var (days, hours, minutes) = (seconds / 86400, seconds / 3600 % 24, seconds / 60 % 60);
        if (days > 0) return hours > 0 ? [($"{days}", Text.Get("UnitDay")), ($"{hours}", Text.Get("UnitHour"))] : [($"{days}", Text.Get("UnitDay"))];
        var parts = new List<(string, string)>();
        if (hours > 0) parts.Add(($"{hours}", Text.Get("UnitHour")));
        if (minutes > 0 || hours == 0) parts.Add(($"{minutes}", Text.Get("UnitMinute")));
        return parts;
    }

    // AM and PM in small letters, where the language uses them.
    private static void AddTime(TextBlock text, DateTimeOffset at, double size, double smallSize)
    {
        var format = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern;
        text.Inlines.Add(new Run { Text = at.ToString(format.Replace("t", "").Trim()), FontSize = size });
        if (format.Contains('t')) text.Inlines.Add(new Run { Text = "\u2009" + at.ToString("tt"), FontSize = smallSize });
    }

    private static ScalarTransition Fade() => new() { Duration = TimeSpan.FromSeconds(0.16) };

    /// <summary>The place of one time in the list: a row, and a card once it has been opened.</summary>
    private sealed class Slot(PrayerEvent e, Grid root, Grid row, Button button, TextBlock note)
    {
        public PrayerEvent Event => e;
        public Grid Root => root;
        public Grid Row => row;
        public Button Button => button;
        public TextBlock Note => note;
        public Grid? Card { get; set; }
        public Grid? Scene { get; set; }
        public Weather? Weather { get; set; }
        public DropShadow? Glow { get; set; }
        public RectangleClip? Clip { get; set; }
        public SpriteVisual? Light { get; set; }
        public float Shift { get; set; }
        public Button? Dismiss { get; set; }
        public TextBlock? Big { get; set; }
        public TextBlock? Small { get; set; }
        public string? Shown { get; set; }
    }

    // The settings change the user's own city, so they do not fit another one.
    private void OnPlaceClick(object sender, RoutedEventArgs e)
    {
        if (_view == _schedule) PlaceRequested?.Invoke(this, EventArgs.Empty);
        else OnOtherCity(sender, e);
    }

    private void OnOtherCity(object sender, RoutedEventArgs e)
    {
        if (CityPage.Visibility == Visibility.Visible)
        {
            ShowPage(Root);
            return;
        }

        CityBox.Text = "";
        ShowPage(CityPage);
        CityPage.UpdateLayout(); // What was hidden until now cannot take the focus yet.
        CityBox.Focus(FocusState.Programmatic);
    }

    private async void OnCityTextChanged(object sender, TextChangedEventArgs e)
    {
        var text = CityBox.Text;
        var cities = await Task.Run(() => Cities.Search(text));
        if (text != CityBox.Text) return;
        CityList.ItemsSource = cities;
        NoCityText.Visibility = cities.Count == 0 && text.Trim().Length > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnCityKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && CityList.ItemsSource is List<City> { Count: > 0 } cities) ShowCity(cities[0]);
    }

    private void OnCityClick(object sender, ItemClickEventArgs e) => ShowCity((City)e.ClickedItem);

    private void ShowCity(City city)
    {
        // The user's own minutes are for their own mosque, and their own method is for their own country.
        var settings = new Settings
        {
            Place = new(city.Name, city.CountryCode, city.Latitude, city.Longitude),
            Method = city.CountryCode == _settings.Place!.CountryCode ? _settings.Method : null,
            HanafiAsr = _settings.HanafiAsr,
            FarNorthRule = _settings.FarNorthRule,
            NightEndsAtSunrise = _settings.NightEndsAtSunrise,
            HijriDaysAdded = _settings.HijriDaysAdded,
            Modes = _settings.Modes,
            ShowWeather = _settings.ShowWeather,
        };
        _view = new(settings, ClockRules.GetZone(city.TimeZone));
        _viewWeather = new(settings);
        Show(city.Name, city.Country, _day);
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        _view = _schedule;
        _viewWeather = null;
        Show(_settings.Place!.Name, Cities.CountryOf(_settings.Place), null);
    }

    private void Show(string city, string country, DateOnly? day)
    {
        _current = null;
        _day = null;
        ShowPlace(city, country);
        Update(_now);
        if (day is null) return;
        ShowDay(day);
        Update(_now);
    }

    private void OnDateClick(object sender, RoutedEventArgs e)
    {
        if (DayPage.Visibility == Visibility.Visible)
        {
            ShowPage(Root);
            return;
        }

        // Noon, so that no time zone moves it to another day.
        var day = new DateTimeOffset(Schedule.CalendarDayOf([.. _slots.Select(slot => slot.Event)]).ToDateTime(new(12, 0)));
        ShowPage(Root); // Not yet the calendar, so this selection is not the user's.
        Days.SelectedDates.Clear();
        Days.SelectedDates.Add(day);
        Days.SetDisplayDate(day);
        ShowPage(DayPage);
        DayPage.UpdateLayout();
        Days.Focus(FocusState.Programmatic);
    }

    private void OnDayPicked(CalendarView sender, CalendarViewSelectedDatesChangedEventArgs e)
    {
        if (DayPage.Visibility == Visibility.Collapsed) return;
        // Nothing is added when the user picks the selected day again.
        if (e.AddedDates.Count > 0) ShowDay(DateOnly.FromDateTime(e.AddedDates[0].LocalDateTime), _open!.Event.Moment);
        ShowPage(Root);
        Update(_now);
    }

    private void OnPreviousDay(object sender, RoutedEventArgs e) => Step(-1);

    private void OnNextDay(object sender, RoutedEventArgs e) => Step(1);

    // Centered on the widget, inside the work area, and never over the widget itself.
    private void MoveNextToWidget()
    {
        const int gap = 12;
        Body.Measure(new(Body.Width, double.PositiveInfinity));
        var scale = Root.XamlRoot.RasterizationScale;
        var area = DisplayArea.GetFromRect(_widget, DisplayAreaFallback.Nearest).WorkArea;
        // The window's thin frame takes space too.
        var (frameWidth, frameHeight) = (AppWindow.Size.Width - AppWindow.ClientSize.Width, AppWindow.Size.Height - AppWindow.ClientSize.Height);
        var width = (int)(Body.Width * scale) + frameWidth;
        var height = Math.Min((int)Math.Ceiling(Body.DesiredSize.Height * scale) + frameHeight, area.Height - 2 * gap);
        var x = Math.Clamp(_widget.X + (_widget.Width - width) / 2, area.X + gap, Math.Max(area.X + gap, area.X + area.Width - width - gap));
        var y = Math.Clamp(_widget.Y + (_widget.Height - height) / 2, area.Y + gap, area.Y + area.Height - height - gap);

        // Only when the taskbar hides itself, as the work area then includes it.
        if (x < _widget.X + _widget.Width && _widget.X < x + width && y < _widget.Y + _widget.Height && _widget.Y < y + height)
        {
            if (_widget.Width > _widget.Height) y = _widget.Y > area.Y + area.Height / 2 ? _widget.Y - height - gap : _widget.Y + _widget.Height + gap;
            else x = _widget.X > area.X + area.Width / 2 ? _widget.X - width - gap : _widget.X + _widget.Width + gap;
        }

        AppWindow.MoveAndResize(new(x, y, width, height));
    }

    private void Cloak(bool isHidden)
    {
        const int cloak = 13;
        var value = isHidden ? 1 : 0;
        _ = DwmSetWindowAttribute(WinRT.Interop.WindowNative.GetWindowHandle(this), cloak, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        if (Root.Visibility == Visibility.Visible) Close();
        else ShowPage(Root);
    }
}
