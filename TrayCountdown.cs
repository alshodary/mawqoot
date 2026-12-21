using System.Runtime.InteropServices;
using Microsoft.UI;
using WinUIEx;

namespace mawqoot;

/// <summary>The countdown as an icon next to the clock, for when the taskbar has no room for the widget.</summary>
internal sealed class TrayCountdown : IDisposable
{
    private readonly TrayIcon _icon;
    private nint _shown;
    private string _key = "";

    /// <param name="selected">The icon was clicked.</param>
    /// <param name="menu">The icon was right-clicked.</param>
    public TrayCountdown(Action selected, Action menu)
    {
        // Windows keeps the first picture for Taskbar settings, so it starts as the logo, not empty.
        _shown = LoadImageW(0, Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico"), 1, IconSize(), IconSize(), 0x10); // An icon, from the file.
        _icon = new TrayIcon(1, new IconId { Value = (ulong)_shown }, "Mawqoot");
        _icon.Selected += (_, _) => selected();
        _icon.ContextMenu += (_, _) => menu();
    }

    public bool IsVisible => _icon.IsVisible;

    public void Show(bool show)
    {
        if (_icon.IsVisible == show) return;
        _icon.IsVisible = show;
        if (show) _key = ""; // Windows forgot the picture when the icon was removed.
    }

    /// <param name="text">Two or three characters, made to fit.</param>
    /// <param name="tooltip">The full countdown, shown under the mouse.</param>
    /// <param name="background">The sky of the widget.</param>
    public void Update(string text, string tooltip, uint background, uint ink)
    {
        if (!_icon.IsVisible) return;
        if (_icon.Tooltip != tooltip) _icon.Tooltip = tooltip;

        var size = IconSize();
        var key = $"{text}|{background}|{ink}|{size}";
        if (key == _key) return; // Drawn once a minute at most, not every second.
        _key = key;

        var icon = Draw(text, size, background, ink);
        _icon.SetIcon(new IconId { Value = (ulong)icon });
        if (_shown != 0) DestroyIcon(_shown);
        _shown = icon;
    }

    private static int IconSize() => GetSystemMetricsForDpi(SmallIconWidth, GetDpiForWindow(FindWindowW("Shell_TrayWnd", null)));

    public void Dispose()
    {
        _icon.Dispose();
        if (_shown != 0) DestroyIcon(_shown);
        _shown = 0;
    }

    /// <summary>The text on a rounded square. Colors are 0xRRGGBB.</summary>
    // GDI draws the text into a gray mask, because it cannot draw smooth text with transparency itself.
    internal static nint Draw(string text, int size, uint background, uint ink)
    {
        var mask = new byte[size * size * 4];
        var dc = CreateCompatibleDC(0);
        var info = new BitmapInfo { Size = 40, Width = size, Height = -size, Planes = 1, BitCount = 32 };
        var bitmap = CreateDIBSection(dc, ref info, 0, out var bits, 0, 0);
        var old = SelectObject(dc, bitmap);
        SetBkMode(dc, 1);
        SetTextColor(dc, 0xFFFFFF);

        // The largest font at which the text still fits, with a pixel to spare on each side.
        nint font = 0;
        for (var height = size * 3 / 4; height >= 6; height--)
        {
            if (font != 0) DeleteObject(font);
            font = CreateFontW(-height, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, AntialiasedQuality, 0, "Segoe UI Variable Display");
            SelectObject(dc, font);
            if (GetTextExtentPoint32W(dc, text, text.Length, out var extent) && extent.Width <= size - 2) break;
        }

        var box = new Rect { Right = size, Bottom = size };
        DrawTextW(dc, text, text.Length, ref box, CenterText | MiddleText | SingleLine | NoClip);
        Marshal.Copy(bits, mask, 0, mask.Length);

        // Straight alpha: the rounded square, then the text over it.
        var pixels = new byte[mask.Length];
        var radius = size / 4.0;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var i = (y * size + x) * 4;
                var cover = Corner(x, y, size, radius);
                var letter = mask[i + 1] / 255.0; // The green channel: GDI wrote gray.
                for (var channel = 0; channel < 3; channel++)
                {
                    var shift = channel * 8; // Blue, green, red.
                    var back = (int)((background >> shift) & 0xFF); // Signed, as dark ink on gold goes down.
                    var front = (int)((ink >> shift) & 0xFF);
                    pixels[i + channel] = (byte)Math.Round(back + (front - back) * letter);
                }

                pixels[i + 3] = (byte)Math.Round(255 * cover);
            }
        }

        Marshal.Copy(pixels, 0, bits, pixels.Length);
        SelectObject(dc, old);
        var empty = CreateBitmap(size, size, 1, 1, 0);
        var iconInfo = new IconInfo { IsIcon = true, Mask = empty, Color = bitmap };
        var icon = CreateIconIndirect(ref iconInfo);
        DeleteObject(empty);
        DeleteObject(bitmap);
        DeleteObject(font);
        DeleteDC(dc);
        return icon;

        // How much of the pixel lies inside the rounded square, so the corners are smooth.
        static double Corner(int x, int y, int size, double radius)
        {
            var dx = Math.Max(Math.Max(radius - (x + 0.5), x + 0.5 - (size - radius)), 0);
            var dy = Math.Max(Math.Max(radius - (y + 0.5), y + 0.5 - (size - radius)), 0);
            return Math.Clamp(radius - Math.Sqrt(dx * dx + dy * dy) + 0.5, 0, 1);
        }
    }

    internal static void SelfCheck()
    {
        var icon = Draw("57", 24, 0x14182F, 0xFFFAEB);
        System.Diagnostics.Debug.Assert(icon != 0, "The tray icon could not be drawn.");
        DestroyIcon(icon);
    }

    private const int SmallIconWidth = 49;
    private const uint AntialiasedQuality = 4;
    private const uint CenterText = 0x1, MiddleText = 0x4, SingleLine = 0x20, NoClip = 0x100;

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPixelsPerMeter, YPixelsPerMeter, ColorsUsed, ColorsImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool IsIcon;
        public int HotspotX, HotspotY;
        public nint Mask, Color;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Extent { public int Width, Height; }

    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint LoadImageW(nint instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string className, string? title);
    [DllImport("user32.dll")] private static extern nint CreateIconIndirect(ref IconInfo info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawTextW(nint dc, string text, int length, ref Rect box, uint format);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bitCount, nint bits);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(nint dc, int mode);
    [DllImport("gdi32.dll")] private static extern uint SetTextColor(nint dc, uint color);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strikeOut, uint charSet, uint outPrecision, uint clipPrecision, uint quality, uint pitchAndFamily, string face);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern bool GetTextExtentPoint32W(nint dc, string text, int length, out Extent extent);
}
