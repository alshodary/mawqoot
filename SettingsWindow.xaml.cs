using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel;
using WinUIEx;

namespace mawqoot;

/// <summary>All settings. On the first start it shows only the location, method and Asr.</summary>
public sealed partial class SettingsWindow : Window
{
    // From left to right.
    private static readonly WidgetPosition[] s_positions = [WidgetPosition.Automatic, WidgetPosition.FarLeft, WidgetPosition.BesideStart, WidgetPosition.BesideClock];
    private static readonly int[] s_leads = [5, 10, 15, 20, 30];

    private const double MinutesWidth = 96;

    private readonly Settings _settings;
    private bool _isLoading = true;
    private int _placeRequest;

    internal SettingsWindow(Settings settings)
    {
        _settings = settings;
        InitializeComponent();

        var isSetup = settings.Place is null;
        Title = TitleText.Text = Text.Get(isSetup ? "SetupTitle" : "SettingsTitle");
        SetupIntro.Visibility = DoneButton.Visibility = isSetup ? Visibility.Visible : Visibility.Collapsed;
        More.Visibility = isSetup ? Visibility.Collapsed : Visibility.Visible;
        var icon = App.WindowIcon;
        AppWindow.SetIcon(icon);
        Bar.IconSource = new ImageIconSource { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(icon)) }; // The drawn title bar shows no icon by itself.
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Bar);
        this.SetWindowSize(780, 860);
        this.CenterOnScreen();

        AsrBox.ItemsSource = new[] { Text.Get("AsrStandard"), Text.Get("AsrHanafi") };
        AsrBox.SelectedIndex = settings.HanafiAsr ? 1 : 0;
        NightBox.ItemsSource = new[] { Text.Get("NightFajr"), Text.Get("NightSunrise") };
        NightBox.SelectedIndex = settings.NightEndsAtSunrise ? 1 : 0;
        FarNorthBox.ItemsSource = Enum.GetValues<FarNorthRule>().Select(rule => Text.Get("FarNorth_" + rule)).ToArray();
        FarNorthBox.SelectedIndex = (int)settings.FarNorthRule;
        HijriBox.ItemsSource = Enumerable.Range(0, 5).Select(i => Text.Get("Hijri_" + i)).ToArray(); // From 2 days earlier to 2 days later.
        LeadBox.ItemsSource = s_leads.Select(minutes => Text.Format(minutes > 10 ? "Lead" : "LeadShort", Text.Minutes(minutes))).ToArray();
        LeadBox.SelectedIndex = Array.IndexOf(s_leads, settings.ReminderMinutes);
        DndSwitch.IsOn = settings.IgnoreDoNotDisturb;
        WatchSwitch.IsOn = settings.WatchPlace;
        WeatherSwitch.IsOn = settings.ShowWeather;
        DeveloperSwitch.IsOn = settings.DeveloperMode;
        PositionBox.ItemsSource = s_positions.Select(position => Text.Get("Position_" + position)).ToArray();
        PositionBox.SelectedIndex = Array.IndexOf(s_positions, settings.Position);
        var version = Startup.Package is { Id.Version: var v } ? new Version(v.Major, v.Minor, v.Build) : typeof(App).Assembly.GetName().Version!;
        AboutCard.Description = Text.Format("Version", version.ToString(3));
        ShowPlace();
        _isLoading = false;

        if (!isSetup) _ = LoadStartupAsync();
    }

    /// <summary>Something changed. The settings object is already up to date.</summary>
    public event EventHandler? Changed;

    internal event EventHandler<Exception>? Failed;

    /// <summary>Also after an alert was changed in the panel.</summary>
    internal void ShowPrayers()
    {
        Prayers.Children.Clear();
        foreach (var moment in Enum.GetValues<Moment>()) Prayers.Children.Add(CreatePrayerCard(moment));
    }

    private SettingsCard CreatePrayerCard(Moment moment)
    {
        var name = Text.NameOf(moment);
        // Prayers always count down. Sunrise too, as it ends Fajr.
        AlertMode[] modes = moment.IsPartOfNight() ? Enum.GetValues<AlertMode>() : [AlertMode.Quiet, AlertMode.AtTime, AlertMode.All];
        var mode = new ComboBox { ItemsSource = modes.Select(m => Text.Get("Mode_" + m)).ToArray(), SelectedIndex = Array.IndexOf(modes, _settings.ModeOf(moment)), Width = 200 };
        mode.SelectionChanged += (_, _) =>
        {
            _settings.Modes[moment] = modes[mode.SelectedIndex];
            Changed?.Invoke(this, EventArgs.Empty);
        };
        AutomationProperties.SetName(mode, Text.Format("AlertFor", name));

        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { mode } };
        var card = new SettingsCard { Header = name, Content = controls };

        // The parts of the night follow from Maghrib and Fajr.
        if (moment.IsPartOfNight())
        {
            controls.Margin = new(0, 0, MinutesWidth + controls.Spacing, 0);
            return card;
        }

        var minutes = new NumberBox { Width = MinutesWidth, Minimum = -60, Maximum = 60, Value = _settings.MinutesAdded.GetValueOrDefault(moment), SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        minutes.ValueChanged += (_, e) =>
        {
            // Emptied or a fraction: correcting it raises this event again.
            if (double.IsNaN(e.NewValue)) minutes.Value = 0;
            else if (e.NewValue != Math.Round(e.NewValue)) minutes.Value = Math.Round(e.NewValue);
            else
            {
                _settings.MinutesAdded[moment] = (int)e.NewValue;
                ShowQuestion();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        };
        AutomationProperties.SetName(minutes, Text.Format("MinutesFor", name));
        controls.Children.Add(minutes);
        return card;
    }

    /// <summary>Ready to type another city, also when the window was open and scrolled down.</summary>
    internal void FocusCity() => Focus(CityBox);

    /// <summary>Shows the question about the settings after a move, if it is still open.</summary>
    internal void FocusQuestion()
    {
        if (_settings.Question is not null) Focus(_settings.Choices.IsDefault ? DefaultButton : PreviousButton);
    }

    private static void Focus(Control box)
    {
        if (box.IsLoaded) Show();
        else box.Loaded += (_, _) => Show();

        void Show()
        {
            box.Focus(FocusState.Programmatic);
            box.StartBringIntoView(new() { VerticalAlignmentRatio = 0.4 }); // Focus from code does not scroll.
        }
    }

    internal void ShowPlace()
    {
        var place = _settings.Place;
        PlaceText.Text = place is null ? Text.Get("NoPlace") : Text.Format("PlaceStatus", Cities.FullNameOf(place), place.Latitude, place.Longitude);
        DoneButton.IsEnabled = place is not null;

        // The method, the minutes and the Hijri date depend on the place.
        var wasLoading = _isLoading;
        _isLoading = true;
        MethodBox.ItemsSource = Enum.GetValues<CalculationMethod>().Select(NameOf).Prepend(Text.Format("AutomaticMethod", NameOf(PrayerTimes.MethodFor(place?.CountryCode ?? "")))).ToArray();
        MethodBox.SelectedIndex = _settings.Method is { } method ? (int)method + 1 : 0;
        HijriBox.SelectedIndex = _settings.HijriDaysAdded + 2;
        _isLoading = wasLoading;
        ShowPrayers();
        ShowQuestion();
    }

    private static string NameOf(CalculationMethod method) => Text.Get("Method_" + method);

    private void ShowQuestion()
    {
        MoveCard.Visibility = _settings.Question is null ? Visibility.Collapsed : Visibility.Visible;
        if (_settings.Question is not { From: var from } question) return;
        var country = Cities.CountryOf(_settings.Place!);
        var isDefault = _settings.Choices.IsDefault;
        MoveTitle.Text = Text.Format("MoveTitle_" + question.Kind, from.Place.Name);
        PreviousTitle.Text = Text.Format("MoveFrom", from.Place.Name);
        DefaultTitle.Text = Text.Format("MoveDefault", country);
        PreviousText.Text = Describe(from.Choices);
        DefaultText.Text = Describe(Choices.Default);
        PreviousLabel.Text = Text.Format("MoveUse", from.Place.Name);
        DefaultLabel.Text = Text.Format(isDefault ? "MoveKeepDefault" : "MoveReset", country);
        AutomationProperties.SetName(PreviousButton, PreviousLabel.Text);
        AutomationProperties.SetName(DefaultButton, DefaultLabel.Text);
        // Neither is in use once the user changed something further down.
        Mark(PreviousInUse, PreviousButton, _settings.Choices.IsSameAs(from.Choices));
        Mark(DefaultInUse, DefaultButton, isDefault);

        static void Mark(TextBlock label, Button button, bool isInUse)
        {
            label.Visibility = isInUse ? Visibility.Visible : Visibility.Collapsed;
            button.Style = (Style)Application.Current.Resources[isInUse ? "AccentButtonStyle" : "DefaultButtonStyle"];
        }
    }

    private string Describe(Choices choices)
    {
        var method = choices.Method ?? PrayerTimes.MethodFor(_settings.Place!.CountryCode);
        var minutes = string.Join(", ", choices.MinutesAdded.Where(pair => pair.Value != 0).OrderBy(pair => pair.Key).Select(pair => $"{Text.NameOf(pair.Key)} {pair.Value:+0;-0}"));
        return string.Join("\n", Text.Format("MethodUsed", NameOf(method)), Text.Format("MoveMinutes", minutes == "" ? Text.Get("MoveNoMinutes") : minutes), Text.Format("MoveHijri", Text.Get(choices.HijriDaysAdded == 0 ? "MoveNoHijri" : "Hijri_" + (choices.HijriDaysAdded + 2))));
    }

    private void OnUseChoices(object sender, RoutedEventArgs e) => Answer(true);

    private void OnDefaultChoices(object sender, RoutedEventArgs e) => Answer(false);

    private void OnEditChoices(object sender, RoutedEventArgs e)
    {
        Answer(null);
        Focus(MethodBox);
    }

    private void Answer(bool? use)
    {
        _settings.Answer(use);
        ShowPlace();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        _settings.Method = MethodBox.SelectedIndex > 0 ? (CalculationMethod)(MethodBox.SelectedIndex - 1) : null;
        _settings.HanafiAsr = AsrBox.SelectedIndex == 1;
        _settings.NightEndsAtSunrise = NightBox.SelectedIndex == 1;
        _settings.FarNorthRule = (FarNorthRule)FarNorthBox.SelectedIndex;
        _settings.HijriDaysAdded = HijriBox.SelectedIndex - 2;
        if (LeadBox.SelectedIndex >= 0) _settings.ReminderMinutes = s_leads[LeadBox.SelectedIndex];
        _settings.IgnoreDoNotDisturb = DndSwitch.IsOn;
        _settings.WatchPlace = WatchSwitch.IsOn;
        _settings.ShowWeather = WeatherSwitch.IsOn;
        _settings.DeveloperMode = DeveloperSwitch.IsOn;
        _settings.Position = s_positions[PositionBox.SelectedIndex];
        ShowQuestion();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async void OnDetect(object sender, RoutedEventArgs e)
    {
        PlaceText.Text = Text.Get("Detecting");
        var isRough = false;
        await SetPlaceAsync(async () =>
        {
            var fix = await Locator.DetectAsync();
            isRough = fix is { IsRough: true };
            return fix?.Place;
        }, isDetected: true);
        if (isRough && _settings.DetectPlace) PlaceText.Text += "\n" + Text.Get("RoughPlace");
    }

    private async void OnUseCoordinates(object sender, RoutedEventArgs e)
    {
        var (latitude, longitude) = (LatitudeBox.Value, LongitudeBox.Value);
        await SetPlaceAsync(async () => await Locator.CreatePlaceAsync(latitude, longitude), isDetected: false);
    }

    private void OnCoordinatesChanged(NumberBox sender, NumberBoxValueChangedEventArgs e) =>
        CoordinatesButton.IsEnabled = !double.IsNaN(LatitudeBox.Value) && !double.IsNaN(LongitudeBox.Value);

    // Only the latest request counts, for example when the user picks a city while Windows is still looking.
    private async Task SetPlaceAsync(Func<Task<Place?>> find, bool isDetected)
    {
        var request = ++_placeRequest;
        try
        {
            var place = await find();
            if (request != _placeRequest) return;
            if (place is null)
            {
                PlaceText.Text = Text.Get("DetectDenied");
                return;
            }

            _settings.MoveTo(place);
            _settings.DetectPlace = isDetected;
            ShowPlace();
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            Failed?.Invoke(this, exception);
            if (request == _placeRequest) PlaceText.Text = Text.Get("DetectFailed");
        }
    }

    private async void OnCityTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs e)
    {
        if (e.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var text = sender.Text;
        var cities = await Task.Run(() => Cities.Search(text));
        if (text == sender.Text) sender.ItemsSource = cities;
    }

    private async void OnCitySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs e)
    {
        var text = e.QueryText;
        var city = e.ChosenSuggestion as City ?? await Task.Run(() => Cities.Search(text).FirstOrDefault());
        if (city is null) PlaceText.Text = Text.Get("NoCity");
        else await SetPlaceAsync(() => Task.FromResult<Place?>(new(city.Name, city.CountryCode, city.Latitude, city.Longitude)), isDetected: false);
    }

    private void OnDone(object sender, RoutedEventArgs e) => Close();

    private async Task LoadStartupAsync()
    {
        try
        {
            ShowStartup(await Startup.GetAsync());
        }
        catch (Exception exception)
        {
            Failed?.Invoke(this, exception); // Leaves the switch disabled.
        }
    }

    private void ShowStartup(StartupTaskState state)
    {
        _isLoading = true;
        StartupSwitch.IsOn = state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
        StartupSwitch.IsEnabled = state is StartupTaskState.Enabled or StartupTaskState.Disabled;
        StartupCard.Description = state == StartupTaskState.DisabledByUser ? Text.Get("StartupBlocked") : "";
        _isLoading = false;
    }

    private async void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        try
        {
            await Startup.SetAsync(StartupSwitch.IsOn);
            ShowStartup(await Startup.GetAsync());
        }
        catch (Exception exception)
        {
            Failed?.Invoke(this, exception);
        }
    }
}
