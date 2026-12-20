using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace mawqoot;

/// <summary>Notices Task View, where the taskbar buttons jump around while the user looks at other desktops.</summary>
internal sealed class TaskViewWatch
{
    private const uint ForegroundChanged = 3;
    private const int AltKey = 0x12;

    private readonly WinEventProc _callback; // Kept here, because Windows does not keep it from being collected.

    /// <param name="changed">Called on this thread when another window comes to the front.</param>
    public TaskViewWatch(Action changed)
    {
        _callback = (_, _, _, _, _, _, _) => changed();
        SetWinEventHook(ForegroundChanged, ForegroundChanged, 0, _callback, 0, 0, 0);
    }

    // Other parts of Windows have the same kind of window. Alt+Tab leaves out the taskbar unless that hides itself.
    // The windows of a taskbar button cover the screen, but have a title that is not translated. The one of Task View is.
    public static bool IsOpen
    {
        get
        {
            var name = new char[64];
            var window = GetForegroundWindow();
            var length = GetClassNameW(window, name, name.Length);
            if (!name.AsSpan(0, length).SequenceEqual("XamlExplorerHostIslandWindow") || GetAsyncKeyState(AltKey) < 0) return false;
            length = GetWindowTextW(window, name, name.Length);
            if (name.AsSpan(0, length).SequenceEqual("TaskbarExtendedUIFlyout")) return false;
            var screen = DisplayArea.GetFromWindowId(new((ulong)window), DisplayAreaFallback.Nearest).OuterBounds;
            return GetWindowRect(window, out var edges) && edges.Height - edges.Y >= screen.Height;
        }
    }

    private delegate void WinEventProc(nint hook, uint eventType, nint window, int objectId, int childId, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, [Out] char[] name, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint window, [Out] char[] title, int size);

    // Fills in left, top, right and bottom, so Width and Height hold the right and bottom edges.
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out RectInt32 edges);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
