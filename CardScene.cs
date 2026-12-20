using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace mawqoot;

/// <summary>Draws the sky, the sun or moon, the hills and the mosque behind an open time in the panel. Also has the drawing helpers of the panel.</summary>
internal static class CardScene
{
    // What the shapes are drawn for. The card is a little wider.
    private const double Width = 404;
    private const double Height = 168;
    private const double Scale = PanelWindow.PanelWidth / Width;

    private const string Mosque = "F1 M4,42 L4,20 L2.800,20 L2.800,18 L4,18 L4,13 L6,6 L8,13 L8,18 L9.200,18 L9.200,20 L8,20 L8,30 L13,30 L13,27 L14,27 C14,20 24,20 24,27 C21,18 33,17 34.600,12 L34.600,7 L35.400,7 L35.400,12 C37,17 49,18 46,27 C46,20 56,20 56,27 L57,27 L57,30 L62,30 L62,20 L60.800,20 L60.800,18 L62,18 L62,13 L64,6 L66,13 L66,18 L67.200,18 L67.200,20 L66,20 L66,42 Z";
    private const string CloudBank = "M-10,-5 L350,-5 L350,6 C350,16 328,16 328,5 C328,19 297,19 297,5 C297,10 279,10 279,5 C279,16 248,16 248,5 C248,16 226,16 226,6 C226,10 204,10 204,6 C204,10 182,10 182,7 C182,16 155,16 155,5 C155,16 133,16 133,6 C133,10 106,10 106,7 C106,19 79,19 79,7 C79,13 57,13 57,5 C57,16 26,16 26,5 C26,10 -1,10 -1,6 C-1,13 -28,13 -28,6 Z";
    private const string Bolt = "M244,52 L228,78 L242,86 L222,114 L233,120 L218,152 M242,86 L260,101 L256,112 L272,130";

    /// <param name="weather">Null if it is not known. Then the sky is the usual one for that time.</param>
    /// <param name="passed">How much of the day, or of the night, is over. From 0 to 1.</param>
    public static Grid Create(Sky sky, Weather? weather, bool isNight, double passed)
    {
        const double cardHeight = PanelWindow.CardHeight;
        var scene = new Canvas { Width = Width, Height = Height, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, RenderTransformOrigin = new(0, 1), RenderTransform = new ScaleTransform { ScaleX = Scale, ScaleY = Scale } };
        if (sky.Stars > 0) Place(scene, new Path { Fill = Solid(0xE6FFFFFF), Opacity = sky.Stars, Data = MainWindow.Scatter(72, Width, 142, 3, (x, y, size) => CreateDot(x, y, 0.4 + 0.6 * size)) }, 0, Height - cardHeight);
        AddSunOrMoon(scene, isNight, passed, visibility: (1 - (weather?.Cover ?? 0)) * (weather is { IsFoggy: true } ? 0.4 : 1));
        if (sky.Clouds > 0)
        {
            var clouds = CreatePath("F1 M214,44 C214,38 221,35 226,38 C229,30 242,30 245,37 C252,33 260,37 260,44 Z M330,64 C330,57 339,54 345,57 C349,48 364,48 368,56 C376,52 385,57 385,64 Z M150,26 C150,22 155,20 159,22 C162,16 171,16 174,21 C179,19 184,22 184,26 Z", Argb(0xFFFFFFFF));
            clouds.Opacity = 0.2 * sky.Clouds;
            scene.Children.Add(clouds);
        }

        // A closed cover: two rows of clouds along the top.
        foreach (var (color, left, stretchX, stretchY) in new[] { (0x20FFFFFFu, 0.0, 1.3, 4.2), (0x1CFFFFFFu, -70.0, 1.5, 2.6) })
        {
            if (sky.Overcast <= 0) break;
            var bank = CreatePath(CloudBank, Argb(color));
            bank.Opacity = sky.Overcast;
            bank.RenderTransform = new ScaleTransform { ScaleX = stretchX, ScaleY = stretchY };
            Place(scene, bank, left, Height - cardHeight);
        }

        if (weather is { IsThundery: true })
        {
            foreach (var (color, thickness) in new[] { (0x40AEB8FFu, 6.0), (0xF0F6F4FFu, 1.4) })
            {
                var bolt = CreatePath(Bolt, default);
                (bolt.Stroke, bolt.StrokeThickness, bolt.StrokeLineJoin) = (Solid(color), thickness, PenLineJoin.Round);
                Place(scene, bolt, 4, -46);
            }
        }

        // Three hills, the far ones paler, as if there were haze between them.
        scene.Children.Add(CreatePath("M0,134 C60,118 120,128 180,120 C240,112 310,102 404,112 V168 H0 Z", Blend(sky.Ground, sky.End, 0.42)));
        scene.Children.Add(CreatePath("M0,146 C80,136 150,142 230,132 C290,125 350,126 404,130 V168 H0 Z", Blend(sky.Ground, sky.End, 0.2)));
        scene.Children.Add(CreatePath("M0,160 C90,150 190,157 270,146 C320,140 370,142 404,145 V168 H0 Z", sky.Ground));
        var mosque = CreatePath(Mosque, sky.Ground);
        mosque.RenderTransform = new ScaleTransform { ScaleX = 1.55, ScaleY = 1.55 };
        Place(scene, mosque, 282, 87);
        if (isNight) scene.Children.Add(CreatePath("F1 M305,146 V139 A3,3 0 0 1 311,139 V146 Z M332,146 V137 A4,4 0 0 1 340,137 V146 Z M361,146 V139 A3,3 0 0 1 367,139 V146 Z", Argb(0xE0FFD27A)));

        if (weather is { Rain: > 0 } rainy) Place(scene, new Path { Stroke = Solid(0x58CFE6FF), StrokeThickness = 1, Opacity = rainy.Rain, Data = MainWindow.Scatter(95, Width + 10, cardHeight, 1, (x, y, size) => new LineGeometry { StartPoint = new(x, y), EndPoint = new(x - 3 - 2 * size, y + 10 + 8 * size) }) }, 0, Height - cardHeight);
        if (weather is { Snow: > 0 } snowy) Place(scene, new Path { Fill = Solid(0xB0FFFFFF), Opacity = snowy.Snow, Data = MainWindow.Scatter(100, Width, cardHeight, 1, (x, y, size) => CreateDot(x, y, 0.8 + 1.2 * size)) }, 0, Height - cardHeight);

        var all = new Grid { Background = Gradient((0, sky.Start), (0.5, sky.Middle), (0.8, sky.End)), Children = { scene } };
        if (weather is { IsFoggy: true }) all.Children.Add(new Rectangle { Fill = Gradient((0, Argb(0x10DCE4EC)), (0.55, Argb(0x50DCE4EC)), (0.8, Argb(0x38DCE4EC)), (1, Argb(0x60DCE4EC))) });

        // Keeps the text readable where the sky is bright.
        all.Children.Add(new Rectangle { Fill = new LinearGradientBrush { EndPoint = new(1, 0), GradientStops = { new() { Color = sky.Start with { A = 0xB0 } }, new() { Color = sky.Start with { A = 0 }, Offset = 0.62 } } } });
        return all;
    }

    // Rises on the right and sets towards the left, behind the hills.
    private static void AddSunOrMoon(Canvas scene, bool isNight, double passed, double visibility)
    {
        if (visibility <= 0) return;
        var (left, top) = (376 - 116 * passed, 112 - 78 * Math.Sin(passed * Math.PI));
        var light = isNight ? 0x00CFDCFFu : 0x00FFF3C4u;
        var glow = new RadialGradientBrush { GradientStops = { new() { Color = Argb(light | (isNight ? 0x60000000u : 0xC0000000u)) }, new() { Color = Argb(light | (isNight ? 0x18000000u : 0x38000000u)), Offset = 0.45 }, new() { Color = Argb(light), Offset = 1 } } };
        var all = new Canvas { Opacity = visibility };
        Place(all, new Ellipse { Width = 180, Height = 180, Fill = glow }, left - 90, top - 90);
        if (isNight) Place(all, CreatePath("M6,-10.4 A12,12 0 1 0 6,10.4 A10.5,10.5 0 1 1 6,-10.4 Z", Argb(0xFFFFF6DC)), left, top);
        else Place(all, new Ellipse { Width = 28, Height = 28, Fill = Solid(0xFFFFFBE9) }, left - 14, top - 14);
        scene.Children.Add(all);
    }

    private static void Place(Canvas canvas, UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
        canvas.Children.Add(element);
    }

    public static EllipseGeometry CreateDot(double x, double y, double radius) => new() { Center = new(x, y), RadiusX = radius, RadiusY = radius };

    private static Path CreatePath(string data, Color fill)
    {
        var path = (Path)XamlReader.Load($"<Path xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}' />");
        path.Fill = new SolidColorBrush(fill);
        return path;
    }

    private static Color Argb(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static SolidColorBrush Solid(uint argb) => new(Argb(argb));

    private static Color Blend(Color from, Color to, double amount)
    {
        return Color.FromArgb(255, Channel(from.R, to.R), Channel(from.G, to.G), Channel(from.B, to.B));
        byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
    }

    private static LinearGradientBrush Gradient(params (double Offset, Color Color)[] stops)
    {
        var brush = new LinearGradientBrush { EndPoint = new(0, 1) };
        foreach (var (offset, color) in stops) brush.GradientStops.Add(new() { Offset = offset, Color = color });
        return brush;
    }
}
