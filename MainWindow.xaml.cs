using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.Graphics;
using Windows.UI;
using Windows.UI.ViewManagement;
using WinRT.Interop;

namespace mawqoot;

public sealed partial class MainWindow : Window
{
    private readonly Schedule _schedule;
    private readonly Settings _settings;
    private readonly bool _canAnimate = new UISettings().AnimationsEnabled;
    private UIElement? _alertSky;
    private int _lastPulse = int.MinValue;
    private bool _isPointerOver;
    private bool _isShort;
    private bool _isNarrow;

    internal MainWindow(SystemBackdrop backdrop, Schedule schedule, Settings settings)
    {
        _schedule = schedule;
        _settings = settings;
        InitializeComponent();
        SystemBackdrop = backdrop;
        SetInk(isDark: false);
        ApplyLayout();
        Update(Clock.Now);
    }

    public event EventHandler? DebugRequested;

    /// <summary>The user wants to move to the place that Windows found.</summary>
    public event EventHandler? PlaceRequested;

    /// <summary>The name of that place, if the user still has to decide.</summary>
    internal Func<string?> GetFoundPlace { get; set; } = () => null;

    /// <summary>The weather in the city, if it is known.</summary>
    internal Func<Weather?> GetWeather { get; set; } = () => null;

    public event EventHandler? DismissRequested;

    public event EventHandler? SettingsRequested;

    /// <summary>The widget was clicked. The panel goes next to the given place, in screen pixels.</summary>
    internal event EventHandler<RectInt32>? PanelRequested;

    public void Update(DateTimeOffset now)
    {
        if (_schedule is not { Current: { } current, Alert: { } alert })
        {
            ShowSky(Sky.Day, null, isNight: false);
            ShowLight(Sky.Day.Light);
            CaptionText.Visibility = Visibility.Collapsed;
            NameText.Text = Text.Get("SetUp");
            RemainingText.Text = "";
            TrackFill.Width = SunPosition.X = GlowPosition.X = 0;
            return;
        }

        var weather = GetWeather();
        var outside = _schedule.GetSky(now);
        var isNight = outside.Stars > 0.5;
        if (weather is { } known) outside = outside.Under(known);
        ShowSky(outside, weather, isNight);
        var seconds = (int)Math.Ceiling((current.At - now).TotalSeconds); // Negative once the prayer has started.
        var remaining = TimeSpan.FromSeconds(Math.Max(0, seconds));
        RemainingText.Text = alert.HasArrived ? Text.Get("Now") : Text.Countdown(remaining);
        ShowName(current, alert.HasArrived);

        // The sun stays inside the track at both ends.
        var sun = Sun.Width / 2 + (Track.Width - Sun.Width) * Math.Clamp(1 - remaining / (current.At - _schedule.Start), 0, 1);
        TrackFill.Width = SunPosition.X = GlowPosition.X = sun;

        var sky = !alert.IsActive ? null : alert.HasArrived ? ArrivedSky : SoonSky;
        ShowLight(sky is null ? outside.Light : sky == SoonSky ? Colors.White : Color.FromArgb(255, 94, 240, 170));
        if (sky != _alertSky)
        {
            if (_alertSky is not null) Animate(_alertSky, "Opacity", null, 0, 0.6);
            _alertSky = sky;
            SetInk(isDark: sky == SoonSky);
            if (sky is not null) Pulse(3);
            _lastPulse = seconds;
        }
        else if (seconds != _lastPulse && (seconds % 60 == 0 || (seconds is > 0 and < 60 && seconds % 10 == 0)))
        {
            // Every minute, and every 10 seconds in the last one.
            _lastPulse = seconds;
            Pulse(2);
        }
    }

    // "Next" makes clear that the prayer has not started. Hovering shows the city in its place, or instead of the name where there is only one line.
    private void ShowName(PrayerEvent current, bool hasArrived)
    {
        var city = _isPointerOver ? _settings.Place!.Name : null;
        var caption = !hasArrived ? Text.Get(current.Moment == Moment.FirstThird ? "EndsIn" : "Next") : current.Moment.IsPrayer() ? Text.Get("TimeFor") : null;
        NameText.Text = _isShort && city is not null ? city : Text.NameOf(current);
        CaptionText.Text = city ?? caption ?? "";
        CaptionText.Visibility = CaptionText.Text == "" || (_isShort && city is not null) ? Visibility.Collapsed : Visibility.Visible;

        // Long names are cut off, never the time.
        var space = _isNarrow ? Track.Width + 8 : Track.Width - WidthOf(RemainingText) - 8;
        CaptionText.MaxWidth = space;
        NameText.MaxWidth = Math.Max(0, _isShort ? space - WidthOf(CaptionText) : space);

        static double WidthOf(UIElement element)
        {
            element.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            return element.DesiredSize.Width;
        }
    }

    private void ShowSky(Sky sky, Weather? weather, bool isNight)
    {
        (SkyStart.Color, SkyMiddle.Color, SkyEnd.Color) = (sky.Start, sky.Middle, sky.End);
        SkyBase.Color = FarGround.Color = NearGround.Color = sky.Ground;
        (Stars.Opacity, Clouds.Opacity, CloudBank.Opacity) = (sky.Stars, sky.Clouds, sky.Overcast);
        SetGlow(SunGlow, isNight ? Color.FromArgb(255, 190, 205, 255) : Color.FromArgb(255, 255, 217, 120), center: (byte)(144 - 90 * sky.Overcast), middle: (byte)(56 - 36 * sky.Overcast), middleOffset: 0.25);

        // shortcut: rain and snow stand still, as moving them all day would cost battery. Animate them if users ask for it.
        (Rain.Opacity, Snow.Opacity) = (weather?.Rain ?? 0, weather?.Snow ?? 0);
        (Fog.Opacity, Lightning.Opacity) = (weather is { IsFoggy: true } ? 1 : 0, weather is { IsThundery: true } ? 1 : 0);
        if (Rain.Opacity > 0) Rain.Data ??= Scatter(500, 340, 180, 1, (x, y, size) => new LineGeometry { StartPoint = new(x, y), EndPoint = new(x - 1 - size, y + 4 + 4 * size) });
        if (Snow.Opacity > 0) Snow.Data ??= Scatter(400, 340, 180, 1, (x, y, size) => new EllipseGeometry { Center = new(x, y), RadiusX = 0.5 + 0.6 * size, RadiusY = 0.5 + 0.6 * size });
    }

    /// <summary>Shapes at random places, but always the same for a seed.</summary>
    /// <param name="create">Gets x, y and a size from 0 to 1.</param>
    internal static GeometryGroup Scatter(int count, double width, double height, int seed, Func<double, double, double, Geometry> create)
    {
        var random = new Random(seed);
        var group = new GeometryGroup();
        for (var i = 0; i < count; i++) group.Children.Add(create(random.NextDouble() * width, random.NextDouble() * height, random.NextDouble()));
        return group;
    }

    // Takes the color of the sky. White looks like fog, and has to be too weak to keep the text readable.
    private void ShowLight(Color color) => SetGlow(CursorSpot, color, center: 110, middle: 45, middleOffset: 0.5);

    // A new brush, because WinUI does not redraw a radial gradient when only its colors change.
    private static void SetGlow(Ellipse ellipse, Color color, byte center, byte middle, double middleOffset)
    {
        var key = (color, center);
        if (ellipse.Tag is ValueTuple<Color, byte> shown && shown == key) return;
        ellipse.Tag = key;
        ellipse.Fill = new RadialGradientBrush
        {
            GradientStops =
            {
                new() { Offset = 0, Color = color with { A = center } },
                new() { Offset = middleOffset, Color = color with { A = middle } },
                new() { Offset = 1, Color = color with { A = 0 } },
            },
        };
    }

    // Dark text on the gold alert, light text on everything else.
    private void SetInk(bool isDark)
    {
        CaptionText.Foreground = NameText.Foreground = RemainingText.Foreground = TrackFill.Fill = Sun.Fill = new SolidColorBrush(isDark ? Color.FromArgb(255, 43, 23, 0) : Color.FromArgb(255, 255, 250, 235));
        TrackBack.Fill = new SolidColorBrush(isDark ? Color.FromArgb(70, 43, 23, 0) : Color.FromArgb(72, 255, 255, 255));
    }

    // A band of light crosses the capsule. An alert also blinks: gold with near white, so the dark text stays readable, and green with the sky.
    private void Pulse(int blinks)
    {
        if (_alertSky is not null)
        {
            if (!_canAnimate) _alertSky.Opacity = 1;
            else if (_alertSky == ArrivedSky) Animate(_alertSky, "Opacity", 1, 0.1, 0.45, blinks);
            else
            {
                Animate(_alertSky, "Opacity", null, 1, 0.2);
                Animate(SoonFlash, "Opacity", 0, 1, 0.45, blinks);
            }
        }

        if (!_canAnimate) return;
        Sweep.Opacity = 1;
        Animate(SweepPosition, "TranslateX", -100, Root.ActualWidth + 60, 1.2);
    }

    private void Animate(DependencyObject target, string property, double? from, double to, double seconds, int blinks = 0)
    {
        var animation = new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromSeconds(seconds), EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        if (blinks > 0)
        {
            animation.AutoReverse = true;
            animation.RepeatBehavior = new(blinks);
        }

        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        var storyboard = new Storyboard { Children = { animation } };
        storyboard.Begin();
        if (!_canAnimate) storyboard.SkipToFill();
    }

    private void ApplyLayout()
    {
        // The small taskbar is 32 epx thick. A side taskbar is too narrow for the name and time on one line.
        _isNarrow = Root.ActualWidth is > 0 and < 100;
        _isShort = !_isNarrow && Root.ActualHeight is > 0 and < 40;

        // Default: "Next" above the name, the time beside both. Small: all on one line. Side: all below each other.
        Place(CaptionText, 0, 0, columns: _isShort ? 1 : _isNarrow ? 3 : 2);
        Place(NameText, _isShort ? 0 : 1, _isShort ? 1 : 0, columns: _isShort ? 1 : _isNarrow ? 3 : 2);
        Place(RemainingText, _isNarrow ? 2 : 0, _isNarrow ? 0 : 2, columns: _isNarrow ? 3 : 1, rows: _isShort || _isNarrow ? 1 : 2);

        (CaptionText.FontSize, CaptionText.LineHeight) = (10, _isShort ? 16 : 11);
        (NameText.FontSize, NameText.LineHeight) = _isNarrow ? (11, 13) : _isShort ? (12, 16) : (14, 16);
        (RemainingText.FontSize, RemainingText.LineHeight) = _isNarrow ? (12, 16) : _isShort ? (14, 16) : (20, 24);
        NameText.TextWrapping = _isNarrow ? TextWrapping.Wrap : TextWrapping.NoWrap;
        CaptionText.HorizontalAlignment = NameText.HorizontalAlignment = _isNarrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        RemainingText.HorizontalAlignment = _isNarrow ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        CaptionText.Margin = new(0, 0, _isShort ? 4 : 0, 0);

        Track.Width = _isNarrow ? 34 : 146;
        Track.Margin = new(0, _isNarrow ? 6 : _isShort ? 0 : 1, 0, 0);
        // Reaches every edge of the widget, wherever the mouse is.
        var reach = Math.Max(Root.ActualWidth, Root.ActualHeight);
        CursorSpot.Width = CursorSpot.Height = 2 * reach;
        Canvas.SetLeft(CursorSpot, -reach);
        Canvas.SetTop(CursorSpot, -reach);

        // The same gap as taskbar buttons.
        Plate.Margin = _isNarrow || _isShort ? new(2) : new(2, 4, 2, 4);
        Scaler.Margin = _isNarrow ? new(1, 6, 1, 6) : new(8, 1, 8, 1);

        static void Place(FrameworkElement element, int row, int column, int columns, int rows = 1)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            Grid.SetColumnSpan(element, columns);
            Grid.SetRowSpan(element, rows);
        }
    }

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyLayout();
        Update(Clock.Now);
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        OnPointerMoved(sender, e);
        ShowHover(true);
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Capsule).Position;
        (CursorPosition.X, CursorPosition.Y) = (point.X, point.Y);
    }

    private void OnPointerLeft(object sender, PointerRoutedEventArgs e) => ShowHover(false);

    private void ShowHover(bool show)
    {
        _isPointerOver = show;
        // A transition instead of Animate, because two of those can get stuck when the mouse passes quickly.
        CursorLight.Opacity = show ? 1 : 0;
        Update(Clock.Now);
    }

    // Not Tapped, because that leaves out the second of two quick clicks.
    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(null).Properties.PointerUpdateKind != Microsoft.UI.Input.PointerUpdateKind.LeftButtonReleased) return;
        if (_schedule.Current is null) SettingsRequested?.Invoke(this, EventArgs.Empty);
        else if (GetWindowRect(WindowNative.GetWindowHandle(this), out var edges)) PanelRequested?.Invoke(this, new(edges.X, edges.Y, edges.Width - edges.X, edges.Height - edges.Y));
    }

    private void OnRightTapped(object sender, RightTappedRoutedEventArgs e) => ShowMenu();

    private void ShowMenu()
    {
        GetCursorPos(out var cursor);
        var menu = new MenuWindow(cursor);
        // Do Not Disturb can hide the notification, so the alert must be dismissible here too.
        if (_schedule.Alert is { IsActive: true }) menu.Add("\uE7ED", Text.Get("MenuDismiss"), () => DismissRequested?.Invoke(this, EventArgs.Empty));
        if (GetFoundPlace() is { } place) menu.Add("\uE707", Text.Format("PlaceUse", place), () => PlaceRequested?.Invoke(this, EventArgs.Empty));
        menu.Add("\uE713", Text.Get("MenuSettings"), () => SettingsRequested?.Invoke(this, EventArgs.Empty));
        if (_settings.DeveloperMode) menu.Add("\uEBE8", Text.Get("MenuDebug"), () => DebugRequested?.Invoke(this, EventArgs.Empty));
        menu.AddSeparator();
        menu.Add("\uE711", Text.Get("MenuClose"), Close);
        menu.Show();
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointInt32 point);

    // Fills in left, top, right and bottom, so Width and Height hold the right and bottom edges.
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out RectInt32 edges);
}
