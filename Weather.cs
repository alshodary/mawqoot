using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace mawqoot;

/// <summary>What the weather adds to the sky. All numbers are from 0 to 1.</summary>
internal readonly record struct Weather(double Clouds, double Rain = 0, double Snow = 0, bool IsFoggy = false, bool IsThundery = false)
{
    /// <summary>How closed the cloud cover is, from 0 to 1. A few clouds leave the sky blue.</summary>
    public double Cover => Math.Clamp((Clouds - 0.4) / 0.5, 0, 1);

    /// <param name="code">A WMO weather code, as Open-Meteo reports it.</param>
    public static Weather From(int code, double clouds)
    {
        var rain = code switch
        {
            >= 51 and <= 57 => 0.45, // Drizzle
            61 or 80 => 0.6,
            63 or 66 or 81 => 0.8,
            65 or 67 or 82 or >= 95 => 1,
            _ => 0,
        };
        var snow = code switch
        {
            71 or 77 or 85 => 0.6,
            73 => 0.8,
            75 or 86 => 1,
            _ => 0,
        };
        // Rain from a blue sky would look wrong.
        return new(rain + snow > 0 ? Math.Max(clouds, 0.85) : clouds, rain, snow, code is 45 or 48, code >= 95);
    }

    [Conditional("DEBUG")]
    public static void SelfCheck()
    {
        Debug.Assert(From(0, 0) == new Weather(0) && From(3, 1) == new Weather(1), "Dry");
        Debug.Assert(From(61, 0.2) == new Weather(0.85, Rain: 0.6) && From(75, 1) == new Weather(1, Snow: 1), "Rain and snow bring clouds");
        Debug.Assert(From(95, 1) == new Weather(1, Rain: 1, IsThundery: true) && From(45, 0.5) == new Weather(0.5, IsFoggy: true), "Thunder and fog");
    }
}

/// <summary>Keeps up with the weather in a city: now, the last 7 days and the next 16. Without a connection there is just no weather.</summary>
internal sealed class WeatherWatch(Settings settings)
{
    private const int Minute = 60_000;
    internal static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1_000_000 };

    // Measured with TickCount64, so a changed clock does not matter.
    private long _next;
    private long _updated;
    private Place? _place;
    private string? _address;
    private Weather? _current;
    private Dictionary<long, Weather> _hours = [];
    private bool _hasFailed;

    /// <summary>For the debug window.</summary>
    public static Weather? Pretended { get; set; }

    public Weather? Current => Pretended ?? _current;

    /// <summary>Raised once, because this is normal without a connection.</summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>The weather at some time, if it is known or forecast.</summary>
    public Weather? At(DateTimeOffset time)
    {
        if ((time - Clock.Now).Duration() < TimeSpan.FromMinutes(30) && Current is { } current) return current;
        return Pretended ?? (_hours.TryGetValue(HourOf(time.ToUnixTimeSeconds()), out var weather) ? weather : null);
    }

    public void Tick()
    {
        var now = Environment.TickCount64;
        var place = settings.ShowWeather ? settings.Place : null;
        if (place != _place)
        {
            (_place, _address, _current, _hours) = (place, null, null, []);
            _next = now;
        }

        // Too old to be true.
        if (now - _updated > 120 * Minute) _current = null;
        if (now - _updated > 24 * 60 * Minute) _hours = [];
        if (place is null || now < _next) return;
        _next = now + 5 * Minute;
        _ = LoadAsync(place);
    }

    // Asks for the nearest city on the list, so the location of the user itself never leaves the PC.
    private static string AddressFor(Place place)
    {
        var city = Cities.Nearest(place.Latitude, place.Longitude);
        return string.Create(CultureInfo.InvariantCulture, $"https://api.open-meteo.com/v1/forecast?latitude={city.Latitude:0.00}&longitude={city.Longitude:0.00}&current=weather_code,cloud_cover&hourly=weather_code,cloud_cover&past_days=7&forecast_days=16&timeformat=unixtime");
    }

    private async Task LoadAsync(Place place)
    {
        try
        {
            var address = _address ?? await Task.Run(() => AddressFor(place)); // Goes through the whole list.
            var (current, hours) = Read(await Http.GetStringAsync(address));
            if (place != _place) return; // The user chose another city in the meantime.
            (_address, _current, _hours) = (address, current, hours);
            _updated = Environment.TickCount64;
            _next = _updated + 30 * Minute;
        }
        catch (Exception exception)
        {
            if (!_hasFailed) Failed?.Invoke(this, exception);
            _hasFailed = true;
        }
    }

    private static (Weather Current, Dictionary<long, Weather> Hours) Read(string json)
    {
        using var answer = JsonDocument.Parse(json);
        var current = answer.RootElement.GetProperty("current");
        var hourly = answer.RootElement.GetProperty("hourly");
        var hours = new Dictionary<long, Weather>();
        foreach (var ((time, code), clouds) in hourly.GetProperty("time").EnumerateArray().Zip(hourly.GetProperty("weather_code").EnumerateArray()).Zip(hourly.GetProperty("cloud_cover").EnumerateArray()))
        {
            // The last hours can be missing.
            if (code.ValueKind == JsonValueKind.Number && clouds.ValueKind == JsonValueKind.Number) hours[HourOf(time.GetInt64())] = From(code, clouds);
        }

        return (From(current.GetProperty("weather_code"), current.GetProperty("cloud_cover")), hours);

        static Weather From(JsonElement code, JsonElement clouds) => Weather.From((int)code.GetDouble(), Math.Clamp(clouds.GetDouble() / 100, 0, 1));
    }

    private static long HourOf(long seconds) => (seconds + 1800) / 3600; // The nearest one.

    [Conditional("DEBUG")]
    public static void SelfCheck()
    {
        var (current, hours) = Read("""{"current":{"weather_code":3,"cloud_cover":100},"hourly":{"time":[3600,7200,10800],"weather_code":[0,61,null],"cloud_cover":[0,90,null]}}""");
        Debug.Assert(current == new Weather(1) && hours.Count == 2 && hours[HourOf(5399)] == new Weather(0) && hours[HourOf(5400)] == new Weather(0.9, Rain: 0.6), "Reads the hours, also when some are missing");
    }
}
