using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUIEx;

namespace mawqoot;

/// <summary>Pretends that it is another time or place. Only for developer mode, so its texts are not translated.</summary>
internal sealed partial class DebugWindow : Window
{
    private static readonly double[] s_speeds = [0, 1, 10, 60];

    private readonly Schedule _schedule;
    private readonly Action _changed;
    private readonly TextBlock _time = new() { FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly CalendarDatePicker _date = new() { Header = "Date", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Slider _slider = new() { Header = "Time of day", Maximum = 24 * 60 - 1, IsThumbToolTipEnabled = false };
    private readonly ComboBox _speed = new() { Header = "Speed", ItemsSource = new[] { "Paused", "Normal", "10 times faster", "1 minute per second" }, SelectedIndex = 1, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _jumps = new() { Spacing = 6 };
    private bool _isUpdating;

    /// <param name="changed">The pretended time changed.</param>
    /// <param name="located">Windows would have reported this location.</param>
    public DebugWindow(Schedule schedule, Action changed, Action<Fix> located)
    {
        _schedule = schedule;
        _changed = changed;
        Title = "Mawqoot Debug";
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", Application.Current.RequestedTheme == ApplicationTheme.Dark ? "WindowIcon-dark.ico" : "WindowIcon-light.ico");
        AppWindow.SetIcon(icon);
        SystemBackdrop = new MicaBackdrop();
        this.SetWindowSize(460, 860);

        var reset = new Button { Content = "Back to the real time" };
        reset.Click += (_, _) =>
        {
            _speed.SelectedIndex = 1;
            Jump(DateTimeOffset.Now);
        };
        _slider.ValueChanged += (_, _) => OnPicked();
        _date.DateChanged += (_, _) => OnPicked();
        _speed.SelectionChanged += (_, _) => Jump(Clock.Now);

        var city = new TextBox { Header = "Pretend that Windows finds this PC in", PlaceholderText = "City" };
        var isRough = new CheckBox { Content = "Only a guess from the internet connection" };
        var locate = new Button { Content = "Report this location" };
        locate.Click += (_, _) =>
        {
            if (Cities.Search(city.Text).FirstOrDefault() is not { } found) return;
            located(new(new(found.Name, found.CountryCode, found.Latitude, found.Longitude), 100, isRough.IsChecked == true));
        };

        var weathers = new (string Name, Weather? Weather)[] { ("Real", null), ("Clear", Weather.From(0, 0)), ("A few clouds", Weather.From(2, 0.4)), ("Overcast", Weather.From(3, 1)), ("Fog", Weather.From(45, 1)), ("Drizzle", Weather.From(51, 1)), ("Rain", Weather.From(63, 1)), ("Thunderstorm", Weather.From(95, 1)), ("Snow", Weather.From(73, 1)) };
        var weather = new ComboBox { Header = "Weather", ItemsSource = weathers.Select(w => w.Name).ToArray(), SelectedIndex = Math.Max(0, Array.FindIndex(weathers, w => w.Weather == WeatherWatch.Pretended)), HorizontalAlignment = HorizontalAlignment.Stretch };
        weather.SelectionChanged += (_, _) =>
        {
            WeatherWatch.Pretended = weathers[weather.SelectedIndex].Weather;
            changed();
        };

        // The same title bar and heading as the settings window.
        var bar = new Microsoft.UI.Xaml.Controls.TitleBar { Title = Title, IconSource = new ImageIconSource { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(icon)) } };
        var heading = new TextBlock { Text = "Debug", Style = (Style)Application.Current.Resources["TitleTextBlockStyle"] };
        var page = new ScrollViewer
        {
            Content = new StackPanel { Padding = new(24, 8, 24, 24), Spacing = 14, Children = { heading, _time, _slider, _date, _speed, reset, weather, new TextBlock { Text = "Jump to" }, _jumps, city, isRough, locate } },
        };
        Grid.SetRow(page, 1);
        Content = new Grid { RowDefinitions = { new() { Height = GridLength.Auto }, new() }, Children = { bar, page } };
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(bar);
        Update(Clock.Now);
    }

    public void Update(DateTimeOffset now)
    {
        _isUpdating = true;
        _time.Text = now.ToString("ddd d MMM, HH:mm:ss");
        _slider.Value = now.Hour * 60 + now.Minute;
        _date.Date = now;
        _isUpdating = false;
        ShowJumps();
    }

    private PrayerEvent[] _shown = [];

    private void ShowJumps()
    {
        if (_schedule.Current is not { } current) return;
        var day = _schedule.GetDay(current.Date).ToArray();
        if (day.SequenceEqual(_shown)) return;
        _shown = day;
        _jumps.Children.Clear();
        foreach (var e in day)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = $"{Text.NameOf(e)} {e.At.ToLocalTime():HH:mm}", Width = 120, VerticalAlignment = VerticalAlignment.Center } } };
            // A few seconds early, to see the change happen.
            foreach (var (label, minutes) in new[] { ("10 min", 10), ("5 min", 5), ("1 min", 1), ("Now", 0) })
            {
                var button = new Button { Content = label, Padding = new(8, 4, 8, 4) };
                button.Click += (_, _) => Jump(e.At.AddMinutes(-minutes).AddSeconds(-3));
                row.Children.Add(button);
            }

            _jumps.Children.Add(row);
        }
    }

    private void OnPicked()
    {
        if (_isUpdating || _date.Date is not { } date) return;
        Jump(new(date.Date.AddMinutes(_slider.Value)));
    }

    private void Jump(DateTimeOffset time)
    {
        Clock.Set(time, s_speeds[_speed.SelectedIndex]);
        _changed();
    }
}
