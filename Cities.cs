using System.Globalization;
using System.IO.Compression;

namespace mawqoot;

internal sealed record City(string Name, string CountryCode, string Country, string Region, double Latitude, double Longitude, string TimeZone)
{
    // The suggestion list shows this.
    public override string ToString() => string.Join(", ", new[] { Name, Region, Country }.Where(part => part != "").Distinct());
}

/// <summary>About 32,000 cities from GeoNames (cities15000, CC BY 4.0), largest first.</summary>
internal static class Cities
{
    // Each line: name, country code, country, region, latitude, longitude, time zone, then every known spelling, each with a comma before it.
    // Asia/Urumqi has become Asia/Shanghai, as the official clocks there show Beijing time.
    private static IEnumerable<string> ReadLines()
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Assets", "cities.tsv.gz"));
        using var reader = new StreamReader(new GZipStream(file, CompressionMode.Decompress));
        while (reader.ReadLine() is { } line) yield return line;
    }

    private static City Parse(string line)
    {
        var fields = line.Split('\t');
        return new(fields[0], fields[1], fields[2], fields[3], double.Parse(fields[4], CultureInfo.InvariantCulture), double.Parse(fields[5], CultureInfo.InvariantCulture), fields[6]);
    }

    /// <summary>Finds cities by the start of any of their names, in any language.</summary>
    public static List<City> Search(string text)
    {
        var start = "," + text.Trim().Trim(',');
        return start.Length < 3 ? [] : [.. ReadLines().Where(line => line.AsSpan(line.LastIndexOf('\t') + 1).Contains(start, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(line => line.StartsWith(start[1..], StringComparison.OrdinalIgnoreCase)).Take(20).Select(Parse)];
    }

    /// <summary>The city with its country, as many cities share a name.</summary>
    public static string FullNameOf(Place place) => CountryOf(place) is { Length: > 0 } country ? $"{place.Name}, {country}" : place.Name;

    public static string CountryOf(Place place) => ReadLines().FirstOrDefault(line => line.Split('\t', 3)[1] == place.CountryCode)?.Split('\t', 4)[2] ?? "";

    public static City Nearest(double latitude, double longitude) => ReadLines().Select(Parse).MinBy(city =>
    {
        var east = Math.IEEERemainder(city.Longitude - longitude, 360) * Math.Cos(latitude * Math.PI / 180);
        var north = city.Latitude - latitude;
        return east * east + north * north;
    })!;
}
