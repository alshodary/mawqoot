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
    private bool _isVertical;
    private Fit _fit;
    private double _progress;

    // The taskbar library animates for 0.5 s, and the room it reports moves along until then.
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromSeconds(0.6) };

    internal MainWindow(SystemBackdrop backdrop, Schedule schedule, Settings settings)
    {
        _schedule = schedule;
        _settings = settings;
        InitializeComponent();
        AppWindow.SetIcon(App.WindowIcon); // Task Manager shows the icon of this window.
        SystemBackdrop = backdrop;
        SetInk(isDark: false);
        ApplyLayout();
        Update(Clock.Now);

        // The library sets MaxWidth to all the free room on the widget's side of the taskbar.
        _settle.Tick += (_, _) => Settle();
        Root.RegisterPropertyChangedCallback(FrameworkElement.MaxWidthProperty, (_, _) => SettleSoon());
        // On a side taskbar the bar takes whatever length the text leaves.
        Scaler.SizeChanged += (_, _) => PlaceColumn();
        Capsule.SizeChanged += (_, _) => FitFace();
        Column.SizeChanged += (_, _) => ShowProgress();
    }

    /// <summary>The layouts, from the largest. Text is never shrunk to fit: a smaller layout is used instead.</summary>
    /// <remarks>Across a horizontal taskbar: the name beside or above the time, then "3h 45m" alone, then "3:45" alone.
    /// Along a side taskbar: the bar below the text, then the text alone.</remarks>
    internal enum Fit { Full, Stacked, Minimal, Tiny, None }

    /// <summary>The room was measured and the widget may want another width. Gives the room, in effective pixels.</summary>
    internal event EventHandler<double>? Settled;

    /// <summary>The length along the taskbar that the current layout needs, in effective pixels.</summary>
    // On a side taskbar it always asks for the whole length, because the library only tells it what it got.
    internal double WantedWidth => _isVertical ? SideLength : WidthOf(_fit);

    internal Fit CurrentFit => _fit;

    internal static double SmallestWidth => WidthOf(Fit.Tiny);

    private const double SideLength = 172;

    // What the text above the bar needs on a side taskbar: "Next", a name on up to two lines and the time on up to two.
    private const double SideText = 84;

    internal bool IsVertical
    {
        set
        {
            if (_isVertical == value) return;
            _isVertical = value;
            _fit = Fit.Full;
            ApplyLayout();
            Update(Clock.Now);
            SettleSoon();
        }
    }

    // Measured with the widest texts, "0:00:00", "0h 00m" and "00:00", plus the margins around them.
    private static double WidthOf(Fit fit) => fit switch { Fit.Full => 172, Fit.Stacked => 82, Fit.Minimal => 68, Fit.Tiny => 58, _ => 1 };

    /// <summary>Measures the room again once it stops changing, also when it did not change.</summary>
    internal void SettleSoon()
    {
        _settle.Stop();
        _settle.Start();
    }

    private void Settle()
    {
        _settle.Stop();
        var space = Root.MaxWidth;
        if (double.IsInfinity(space)) return; // Not on the taskbar yet.
        // On a side taskbar the library reports the thickness instead of the room, but gives all the length it has up to the one asked for.
        var fit = _isVertical ? SideFitFor(Root.ActualHeight) : FitFor(space);
        if (fit != _fit)
        {
            _fit = fit;
            ApplyLayout();
            Update(Clock.Now);
        }

        Settled?.Invoke(this, space);
    }

    private Fit FitFor(double space)
    {
        foreach (var fit in (ReadOnlySpan<Fit>)[Fit.Full, Fit.Stacked, Fit.Minimal, Fit.Tiny])
        {
            if (fit == Fit.Stacked && _isShort) continue; // Two lines do not fit on the small taskbar.
            if (space >= WidthOf(fit) + Spare(fit)) return fit;
        }

        return Fit.None;
    }

    private Fit SideFitFor(double length) =>
        length >= SideText + 32 + Spare(Fit.Full) ? Fit.Full // The bar is at least 24 long.
        : length >= SideText + Spare(Fit.Minimal) ? Fit.Minimal
        : Fit.None;

    // Grows only with room to spare, so a gap right at the edge does not switch back and forth.
    private double Spare(Fit fit) => fit < _fit ? 6 : 0;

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
        // Windows does not always tell a window inside the taskbar that the mouse left, for example after the menu, or when the widget slides away under it.
        if (_isPointerOver && !(GetCursorPos(out var cursor) && GetWindowRect(WindowNative.GetWindowHandle(this), out var edges) && cursor.X >= edges.X && cursor.X < edges.Width && cursor.Y >= edges.Y && cursor.Y < edges.Height))
        {
            _isPointerOver = false;
            CursorLight.Opacity = 0;
        }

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
        // Seconds only where there is room for them; hours and minutes alone read as "3h 45m", and as "3:45" only in the last resort.
        RemainingText.Text = alert.HasArrived ? Text.Get("Now")
            : _isVertical ? Text.StackedDuration(remaining)
            : _fit == Fit.Minimal && remaining.TotalHours >= 1 ? Text.Duration(remaining)
            : _fit == Fit.Tiny ? Text.ShortCountdown(remaining)
            : Text.Countdown(remaining);
        ShowName(current, alert.HasArrived);

        // The sun stays inside the track at both ends.
        _progress = Math.Clamp(1 - remaining / (current.At - _schedule.Start), 0, 1);
        var sun = Sun.Width / 2 + (Track.Width - Sun.Width) * _progress;
        TrackFill.Width = SunPosition.X = GlowPosition.X = sun;
        ShowProgress();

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
    // The minimal layout has no name, so hovering shows it instead of the time.
    private void ShowName(PrayerEvent current, bool hasArrived)
    {
        var city = _isPointerOver ? _settings.Place!.Name : null;
        var caption = !hasArrived ? Text.Get(current.Moment == Moment.FirstThird ? "EndsIn" : "Next") : current.Moment.IsPrayer() ? Text.Get("TimeFor") : null;
        var fit = _isVertical ? Fit.Full : _fit;
        var oneLine = _isShort || fit == Fit.Stacked;
        NameText.Text = oneLine && city is not null ? city : Text.NameOf(current);
        CaptionText.Text = city ?? caption ?? "";
        CaptionText.Visibility = CaptionText.Text == "" || (oneLine && city is not null) || fit != Fit.Full ? Visibility.Collapsed : Visibility.Visible;
        var timeOnly = fit is Fit.Minimal or Fit.Tiny;
        NameText.Visibility = timeOnly ? Visibility.Collapsed : Visibility.Visible;
        if (timeOnly && _isPointerOver) RemainingText.Text = Text.NameOf(current);

        // Long names are cut off, never the time.
        var space = _isVertical ? Face.Width : fit != Fit.Full ? Track.Width + 8 : Track.Width - WidthOf(RemainingText) - 8;
        CaptionText.MaxWidth = space;
        NameText.MaxWidth = Math.Max(0, _isShort && fit == Fit.Full ? space - WidthOf(CaptionText) : space);
        RemainingText.MaxWidth = timeOnly ? space : double.PositiveInfinity;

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
        Column.Background = new SolidColorBrush(isDark ? Color.FromArgb(40, 43, 23, 0) : Color.FromArgb(34, 255, 255, 255));
        ColumnFill.Fill = new SolidColorBrush(isDark ? Color.FromArgb(120, 43, 23, 0) : Color.FromArgb(140, 255, 250, 235));
    }

    // The room inside the capsule, as the border's width is rounded to whole pixels. A pixel less, as the Viewbox rounds too.
    // There the Viewbox does not scale at all: the names wrap or are cut off instead, so the text keeps its size.
    private void FitFace()
    {
        Scaler.Stretch = _isVertical ? Stretch.None : Stretch.Uniform;
        Face.Width = _isVertical ? Math.Max(0, Capsule.ActualWidth - Scaler.Margin.Left - Scaler.Margin.Right - 1) : double.NaN;
    }

    // Starts under the text and keeps the same distance from the edges as the widget's corners, so its corners follow them.
    private void PlaceColumn()
    {
        if (Column.Visibility != Visibility.Visible) return;
        Column.Margin = new(ColumnInset, Scaler.Margin.Top + Scaler.ActualHeight + 6, ColumnInset, ColumnInset);
    }

    // The bar fills up from the bottom, and is full when it is time.
    private void ShowProgress() => ColumnFill.Height = _progress * Column.ActualHeight;

    // With the capsule's radius of 8, an inset of 4 leaves a radius of 4 for the bar.
    private const double ColumnInset = 4;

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
        // Decided by the taskbar, never by the width, which only says how crowded it is.
        var side = _isVertical;
        _isShort = !side && Root.ActualHeight is > 0 and < 40;
        var fit = side ? Fit.Full : _fit;
        var stacked = fit == Fit.Stacked;
        var timeOnly = fit is Fit.Minimal or Fit.Tiny;
        Plate.Visibility = _fit == Fit.None ? Visibility.Collapsed : Visibility.Visible;
        Root.IsHitTestVisible = _fit != Fit.None; // Hidden, it must not catch clicks on the taskbar.

        // Default: "Next" above the name, the time beside both. Small: all on one line.
        // Stacked: the name above the time. Minimal and tiny: only the time.
        // Side: all below each other at the top, and the bar down to the end below them.
        Place(CaptionText, 0, 0, columns: _isShort ? 1 : side ? 3 : 2);
        Place(NameText, _isShort || stacked ? 0 : 1, _isShort ? 1 : 0, columns: stacked || side ? 3 : _isShort ? 1 : 2);
        Place(RemainingText, side ? 2 : stacked ? 1 : 0, side || stacked || timeOnly ? 0 : 2, columns: side || stacked || timeOnly ? 3 : 1, rows: _isShort || side || stacked || timeOnly ? 1 : 2);

        (CaptionText.FontSize, CaptionText.LineHeight) = (10, _isShort ? 16 : side ? 12 : 11);
        (NameText.FontSize, NameText.LineHeight) = side ? (11, 13) : stacked ? (12, 14) : _isShort ? (12, 16) : (14, 16);
        (RemainingText.FontSize, RemainingText.LineHeight) = side ? (14, 15) : stacked ? (16, 16) : _isShort ? (14, 16) : fit == Fit.Minimal ? (15, 20) : fit == Fit.Tiny ? (16, 20) : (20, 24);
        NameText.TextWrapping = side ? TextWrapping.Wrap : TextWrapping.NoWrap;
        NameText.MaxLines = side ? 2 : 0;
        CaptionText.HorizontalAlignment = NameText.HorizontalAlignment = side ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        RemainingText.HorizontalAlignment = side || timeOnly ? HorizontalAlignment.Center : stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        RemainingText.HorizontalTextAlignment = side ? TextAlignment.Center : TextAlignment.Left; // The hours above the minutes.
        RemainingText.Margin = new(0, side ? 2 : 0, 0, 0);
        CaptionText.Margin = new(0, 0, _isShort ? 4 : 0, 0);

        // Across the taskbar the sun travels along a track; along it a bar fills the rest of the widget.
        Track.Visibility = side ? Visibility.Collapsed : Visibility.Visible;
        Column.Visibility = side && _fit == Fit.Full ? Visibility.Visible : Visibility.Collapsed;
        Scaler.VerticalAlignment = side ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        FitFace();
        Track.Width = stacked ? 56 : fit == Fit.Minimal ? 50 : fit == Fit.Tiny ? 40 : 146;
        Track.Margin = new(0, _isShort || stacked || timeOnly ? 0 : 1, 0, 0);
        // Reaches every edge of the widget, wherever the mouse is.
        var reach = Math.Max(Root.ActualWidth, Root.ActualHeight);
        CursorSpot.Width = CursorSpot.Height = 2 * reach;
        Canvas.SetLeft(CursorSpot, -reach);
        Canvas.SetTop(CursorSpot, -reach);

        // The same gap as taskbar buttons.
        Plate.Margin = side || _isShort ? new(2) : new(2, 4, 2, 4);
        Scaler.Margin = side ? new(2, 7, 2, 0) : stacked ? new(8, 0, 8, 0) : timeOnly ? new(6, 1, 6, 1) : new(8, 1, 8, 1);
        PlaceColumn();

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
        if (_isVertical) SettleSoon(); // There, only the length shows how crowded the taskbar is.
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

    internal void ShowMenu()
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
