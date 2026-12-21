using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using Windows.Graphics;
using WinUIEx;

namespace mawqoot;

/// <summary>The right-click menu of the widget. It has an invisible window of its own, because such menus corrupt the heap (0xC0000374) when opened from a window inside the taskbar.</summary>
internal sealed partial class MenuWindow : Window
{
    private readonly MenuFlyout _menu = new() { ShouldConstrainToRootBounds = false };
    private Action? _chosen;

    /// <param name="at">On the screen, in pixels. The menu opens above it, like those of the taskbar.</param>
    public MenuWindow(PointInt32 at)
    {
        // In the theme of the taskbar, which can be different from the one of apps.
        var isLight = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 1) is not 0;
        var anchor = new Grid { RequestedTheme = isLight ? ElementTheme.Light : ElementTheme.Dark };
        Content = anchor;
        AppWindow.SetIcon(App.WindowIcon);
        // The solid color Windows uses without transparency, because the blur shows gray on PCs that cannot do it.
        _menu.MenuFlyoutPresenterStyle = new Style(typeof(MenuFlyoutPresenter))
        {
            BasedOn = (Style)Application.Current.Resources["DefaultMenuFlyoutPresenterStyle"],
            Setters = { new Setter(Control.BackgroundProperty, new SolidColorBrush(isLight ? ColorHelper.FromArgb(255, 0xF9, 0xF9, 0xF9) : ColorHelper.FromArgb(255, 0x2C, 0x2C, 0x2C))) },
        };
        SystemBackdrop = new TransparentTintBackdrop();
        var presenter = OverlappedPresenter.CreateForContextMenu();
        presenter.SetBorderAndTitleBar(false, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.MoveAndResize(new(at.X, at.Y, 1, 1));

        anchor.Loaded += (_, _) => _menu.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft });
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) _menu.Hide();
        };
        _menu.Closed += (_, _) =>
        {
            Close();
            _chosen?.Invoke();
        };
    }

    /// <param name="glyph">From Segoe Fluent Icons.</param>
    public void Add(string glyph, string text, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => _chosen = action;
        _menu.Items.Add(item);
    }

    public void AddSeparator() => _menu.Items.Add(new MenuFlyoutSeparator());

    public void Show()
    {
        Activate();
        this.SetForegroundWindow(); // Otherwise the menu stays open when the user clicks elsewhere.
    }
}
