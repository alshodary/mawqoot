using Windows.UI;

namespace mawqoot;

/// <summary>The scene behind the widget, from the top down to the horizon. Dark enough for light text, except at the horizon, where there is none.</summary>
/// <param name="Light">The light that follows the mouse.</param>
internal readonly record struct Sky(Color Start, Color Middle, Color End, Color Ground, Color Light, double Stars = 0, double Clouds = 0, double Overcast = 0)
{
    public static readonly Sky Night = new(Rgb(0x040820), Rgb(0x10184E), Rgb(0x3A3A92), Rgb(0x03061A), Rgb(0x8090FF), Stars: 1);
    public static readonly Sky Dawn = new(Rgb(0x171C5C), Rgb(0x6B3580), Rgb(0xE8788A), Rgb(0x1B1038), Rgb(0xFF9FD0), Clouds: 0.5);
    public static readonly Sky Morning = new(Rgb(0x143F88), Rgb(0x285A9E), Rgb(0xE0A878), Rgb(0x14304F), Rgb(0x8CD0FF), Clouds: 0.9);
    public static readonly Sky Day = new(Rgb(0x083A94), Rgb(0x1456A8), Rgb(0x6CC0EE), Rgb(0x0B3557), Rgb(0x7AD2FF), Clouds: 1);
    public static readonly Sky Late = new(Rgb(0x1B4382), Rgb(0x604E70), Rgb(0xF0A040), Rgb(0x2A2238), Rgb(0xFFC890), Clouds: 0.9);
    public static readonly Sky Sunset = new(Rgb(0x3A1466), Rgb(0xA02858), Rgb(0xFF8038), Rgb(0x240A30), Rgb(0xFFA080), Clouds: 0.7);

    /// <summary>The same time of day in other weather.</summary>
    /// <param name="dullness">How much of the color a closed cover takes away, from 0 to 1.</param>
    public Sky Under(Weather weather, double dullness = 0.8)
    {
        var overcast = weather.Cover;
        return this with
        {
            Start = Dull(Start, 0.5),
            Middle = Dull(Middle, 0.6),
            End = Dull(End, 0.55),
            Light = Dull(Light, 0.8),
            Stars = Stars * (1 - weather.Clouds),
            Clouds = weather.Clouds * (1 - 0.6 * Stars) * (1 - overcast), // Single clouds disappear in a closed cover.
            Overcast = overcast * (1 - 0.6 * Stars),
        };

        // Towards a darker, bluish gray, so the text stays readable on the pale clouds.
        Color Dull(Color color, double brightness)
        {
            var gray = (0.3 * color.R + 0.59 * color.G + 0.11 * color.B) * brightness;
            return Color.FromArgb(255, Channel(color.R, gray * 0.92), Channel(color.G, gray), Channel(color.B, gray * 1.15));
        }

        byte Channel(byte from, double to) => (byte)Math.Min(255, from + (to - from) * dullness * overcast);
    }

    public static Sky Blend(Sky from, Sky to, double amount)
    {
        return new(Mix(from.Start, to.Start), Mix(from.Middle, to.Middle), Mix(from.End, to.End), Mix(from.Ground, to.Ground), Mix(from.Light, to.Light), Number(from.Stars, to.Stars), Number(from.Clouds, to.Clouds));

        Color Mix(Color a, Color b) => Color.FromArgb(255, Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
        byte Channel(byte a, byte b) => (byte)Math.Round(Number(a, b));
        double Number(double a, double b) => a + (b - a) * amount;
    }

    private static Color Rgb(int value) => Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
}
