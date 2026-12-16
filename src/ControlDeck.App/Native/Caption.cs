using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace ControlDeck.App.Native;

/// <summary>
/// The window's own title bar, so the liquid reaches the top edge. Dragging,
/// snapping, double clicks and the menu stay those of Windows, and so does its
/// choice of layouts over the maximise button.
/// </summary>
internal sealed class Caption
{
    private const int Height = 38;
    private const int HitTest = 0x84;
    private const int MouseMove = 0xA0;
    private const int ButtonDown = 0xA1;
    private const int ButtonUp = 0xA2;
    private const int MouseLeave = 0x2A2;
    private const int OnMaximise = 9;
    private const int CornerPreference = 33;
    private const int Rounded = 2;
    private const int FrameWidth = 32;
    private const int PaddedBorder = 92;

    private readonly Window _window;
    private readonly FrameworkElement _root;
    private readonly Button _maximise;

    public Caption(Window window, FrameworkElement root, Panel buttons)
    {
        (_window, _root) = (window, root);
        WindowChrome.SetWindowChrome(window, new WindowChrome { CaptionHeight = Height, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(-1), UseAeroCaptionButtons = false });
        _maximise = Button("", "Maximise", () => Toggle());
        buttons.Children.Add(Button("", "Minimise", () => SystemCommands.MinimizeWindow(window)));
        buttons.Children.Add(_maximise);
        buttons.Children.Add(Button("", "Close", () => SystemCommands.CloseWindow(window), "CloseButton"));
        window.StateChanged += (_, _) => Fit();

        // After the chrome's own hook is set, so this one is asked first.
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(Hook);
            var corners = Rounded;
            _ = DwmSetWindowAttribute(handle, CornerPreference, ref corners, sizeof(int));
            Fit();
        };
    }

    private static Button Button(string glyph, string name, Action click, string style = "CaptionButton")
    {
        var button = new Button { Content = glyph, ToolTip = name }.Styled(style).Named(name);
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        button.Click += (_, _) => click();
        return button;
    }

    private void Toggle()
    {
        if (_window.WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(_window);
        }
        else
        {
            SystemCommands.MaximizeWindow(_window);
        }
    }

    private void Fit()
    {
        var full = _window.WindowState == WindowState.Maximized;
        _maximise.Content = full ? "" : "";
        _maximise.Named(full ? "Restore" : "Maximise").ToolTip = full ? "Restore" : "Maximise";

        // Windows lets a maximised window reach over the screen's edges by the width of its frame.
        var dpi = VisualTreeHelper.GetDpi(_window);
        var over = full ? (GetSystemMetricsForDpi(FrameWidth, (uint)dpi.PixelsPerInchX) + GetSystemMetricsForDpi(PaddedBorder, (uint)dpi.PixelsPerInchX)) / dpi.DpiScaleX : 0;
        _root.Margin = new Thickness(over);
    }

    private IntPtr Hook(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (message)
        {
            case HitTest when IsOverMaximise(lParam):
                // Windows shows its layouts only over something it takes for a maximise button, and then keeps the mouse to itself.
                Mark(true);
                handled = true;
                return OnMaximise;
            case HitTest or MouseLeave:
                Mark(false);
                break;
            case MouseMove when wParam == OnMaximise:
            case ButtonDown when wParam == OnMaximise:
                handled = true;
                break;
            case ButtonUp when wParam == OnMaximise:
                handled = true;
                Mark(false);
                Toggle();
                break;
        }

        return IntPtr.Zero;
    }

    private void Mark(bool over)
    {
        if (over)
        {
            _maximise.SetResourceReference(Control.BackgroundProperty, "Chosen");
        }
        else
        {
            _maximise.ClearValue(Control.BackgroundProperty);
        }
    }

    private bool IsOverMaximise(IntPtr at)
    {
        if (!_maximise.IsVisible || PresentationSource.FromVisual(_maximise) is null)
        {
            return false;
        }

        // Screen pixels, which may be negative on a screen to the left.
        var point = _maximise.PointFromScreen(new Point((short)(at.ToInt64() & 0xFFFF), (short)((at.ToInt64() >> 16) & 0xFFFF)));
        return point.X >= 0 && point.Y >= 0 && point.X < _maximise.ActualWidth && point.Y < _maximise.ActualHeight;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);
}
