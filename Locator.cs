using Windows.Devices.Geolocation;

namespace mawqoot;

internal static class Locator
{
    /// <summary>Asks Windows where this PC is. Call it on the UI thread, because Windows may ask for permission.</summary>
    /// <returns>Null if the user or Windows does not allow it.</returns>
    public static async Task<Fix?> DetectAsync()
    {
        if (await Geolocator.RequestAccessAsync() != GeolocationAccessStatus.Allowed) return null;
        var position = await new Geolocator { DesiredAccuracy = PositionAccuracy.High }.GetGeopositionAsync(maximumAge: TimeSpan.FromMinutes(1), timeout: TimeSpan.FromSeconds(20));
        var coordinate = position.Coordinate;
        var point = coordinate.Point.Position;
        // Default is the fixed location that the user can set in Windows.
        var isRough = coordinate.PositionSource is PositionSource.IPAddress or PositionSource.Default or PositionSource.Obfuscated || coordinate.Accuracy > 25_000;
        return new(await CreatePlaceAsync(point.Latitude, point.Longitude), coordinate.Accuracy, isRough);
    }

    /// <summary>Names exact coordinates after the nearest city.</summary>
    public static async Task<Place> CreatePlaceAsync(double latitude, double longitude)
    {
        var city = await Task.Run(() => Cities.Nearest(latitude, longitude));
        return new(city.Name, city.CountryCode, latitude, longitude);
    }
}
