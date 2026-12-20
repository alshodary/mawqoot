using System.Text.RegularExpressions;
using NodaTime;
using NodaTime.TimeZones;

namespace mawqoot;

/// <summary>The official time zone rules (IANA) of all countries. Checked for changes every day, as Windows can be months late.</summary>
internal static partial class ClockRules
{
    private const string Site = "https://nodatime.org/tzdb/";
    private static readonly string s_path = Path.Combine(Settings.Folder, "clock-rules.nzd");

    private static TzdbDateTimeZoneSource? s_source;
    private static long s_next;
    private static bool s_hasFailed;

    private static TzdbDateTimeZoneSource Source => s_source ??= Load();

    /// <summary>Raised once, because this is normal without a connection.</summary>
    public static event EventHandler<Exception>? Failed;

    /// <summary>Null if there is no such time zone.</summary>
    public static DateTimeZone? GetZone(string id) => new DateTimeZoneCache(Source).GetZoneOrNull(id);

    public static void Tick()
    {
        if (Environment.TickCount64 < s_next) return;
        s_next = Environment.TickCount64 + 3_600_000; // Until it works.
        _ = UpdateAsync();
    }

    private static async Task UpdateAsync()
    {
        try
        {
            // This file has the address of the newest rules, like https://nodatime.org/tzdb/tzdb2026f.nzd.
            var address = (await WeatherWatch.Http.GetStringAsync(Site + "latest.txt")).Trim();
            if (!address.StartsWith(Site, StringComparison.Ordinal) || VersionIn().Match(address) is not { Success: true } version) throw new InvalidDataException("Unexpected address: " + address);
            if (string.CompareOrdinal(version.Groups[1].Value, (await Task.Run(() => Source)).TzdbVersion) > 0)
            {
                var data = await WeatherWatch.Http.GetByteArrayAsync(address);
                s_source = await Task.Run(() => Read(data));
                // In two steps, so a crash or power cut cannot leave half a file.
                Directory.CreateDirectory(Settings.Folder);
                await File.WriteAllBytesAsync(s_path + ".new", data);
                File.Move(s_path + ".new", s_path, overwrite: true);
            }

            s_next = Environment.TickCount64 + 24 * 3_600_000;
        }
        catch (Exception exception)
        {
            if (!s_hasFailed) Failed?.Invoke(null, exception);
            s_hasFailed = true;
        }
    }

    // The downloaded rules, unless an update of the app brought newer ones.
    private static TzdbDateTimeZoneSource Load()
    {
        var own = TzdbDateTimeZoneSource.Default;
        try
        {
            if (File.Exists(s_path) && Read(File.ReadAllBytes(s_path)) is var saved && string.CompareOrdinal(saved.TzdbVersion, own.TzdbVersion) > 0) return saved;
        }
        catch (Exception exception)
        {
            Failed?.Invoke(null, exception); // Damaged. It is downloaded again.
        }

        return own;
    }

    private static TzdbDateTimeZoneSource Read(byte[] data)
    {
        var source = TzdbDateTimeZoneSource.FromStream(new MemoryStream(data));
        source.Validate();
        return source;
    }

    [GeneratedRegex(@"/tzdb(\d{4}[a-z]+)\.nzd$")]
    private static partial Regex VersionIn();
}
