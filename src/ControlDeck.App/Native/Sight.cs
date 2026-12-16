using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// Whether anything of a window can be seen behind the windows in front of it,
/// such as a full-screen game. Windows does not say when that changes, so it
/// is looked up once a second while the window is open. In doubt, for example
/// behind a window that may be see-through, it counts as in sight.
/// </summary>
internal sealed class Sight
{
    private const uint GwHwndPrev = 3;
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20;
    private const int WsExLayered = 0x80000;
    private const int WsExNoRedirectionBitmap = 0x200000;
    private const int DwmExtendedFrameBounds = 9;
    private const int DwmCloaked = 14;

    private readonly Window _window;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };

    public Sight(Window window)
    {
        _window = window;
        _timer.Tick += (_, _) => Set(IsCovered(new WindowInteropHelper(_window).Handle));

        // Coming to the front must not wait for the next look. That look still
        // decides: a window can have the focus behind one that stays on top.
        window.Activated += (_, _) => Set(false);
    }

    /// <summary>The window went out of sight, or came back.</summary>
    public event Action? Changed;

    public bool IsHidden { get; private set; }

    /// <summary>Watches while the window is open. A closed or minimised one needs no watching.</summary>
    public void Run(bool open)
    {
        _timer.IsEnabled = open;
        if (!open)
        {
            IsHidden = false;
        }
    }

    private void Set(bool hidden)
    {
        if (hidden != IsHidden)
        {
            IsHidden = hidden;
            Changed?.Invoke();
        }
    }

    private static bool IsCovered(IntPtr window)
    {
        if (window == IntPtr.Zero || AreaOf(window) is not { } area)
        {
            return false;
        }

        // Cloaked: on another virtual desktop.
        return IsCloaked(window) || WindowCover.Hides(area, InFrontOf(window));
    }

    private static IEnumerable<ScreenArea> InFrontOf(IntPtr window)
    {
        // Windows may change places meanwhile; the limit keeps that from going round for ever.
        var next = window;
        for (var i = 0; i < 2000 && (next = GetWindow(next, GwHwndPrev)) != IntPtr.Zero; i++)
        {
            const int seeThrough = WsExTransparent | WsExLayered | WsExNoRedirectionBitmap;
            if (IsWindowVisible(next) && !IsIconic(next) && (GetWindowLong(next, GwlExStyle) & seeThrough) == 0 && !IsCloaked(next) && AreaOf(next) is { } area)
            {
                yield return area;
            }
        }
    }

    private static bool IsCloaked(IntPtr window) => DwmGetWindowAttribute(window, DwmCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    /// <summary>What is drawn, without the invisible border for resizing.</summary>
    private static ScreenArea? AreaOf(IntPtr window) =>
        DwmGetWindowAttribute(window, DwmExtendedFrameBounds, out ScreenArea area, Marshal.SizeOf<ScreenArea>()) == 0 ? area : null;

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint which);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr window, int index);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out ScreenArea value, int size);
}
