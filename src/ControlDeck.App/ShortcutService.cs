using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using ControlDeck.Core.Panel;

namespace ControlDeck.App;

/// <summary>
/// The user's own keyboard shortcuts. Windows itself watches for the
/// combinations (RegisterHotKey) and tells this app only about those, so no
/// other key press is seen here. They work while any app or game is in front.
/// </summary>
internal sealed class ShortcutService : IDisposable
{
    private const int WmHotKey = 0x0312;
    private const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModNoRepeat = 0x4000;

    private readonly HwndSource _window;
    private readonly Func<PanelSettings> _settings;
    private readonly Dictionary<int, ShortcutAction> _set = [];
    private readonly HashSet<string> _taken = [];
    private bool _paused;

    public ShortcutService(Func<PanelSettings> settings)
    {
        _settings = settings;

        // A window that only receives messages: it is never shown and not in any list.
        _window = new HwndSource(new HwndSourceParameters("Control Deck shortcuts") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _window.AddHook(OnMessage);
        SettingsChanged();
    }

    public event Action<ShortcutAction>? Pressed;

    /// <summary>The settings were read again.</summary>
    public event Action? Changed;

    /// <summary>Another program holds the keys of this action, so Windows did not give them to Control Deck.</summary>
    public bool IsTaken(string action) => _taken.Contains(action);

    /// <summary>Lets go of all keys while the user presses a new combination, so that the window gets it.</summary>
    public void Pause(bool paused)
    {
        _paused = paused;
        SettingsChanged();
    }

    /// <summary>Asks Windows for the saved combinations again. Also finds out whether a taken one became free.</summary>
    public void SettingsChanged()
    {
        foreach (var id in _set.Keys)
        {
            UnregisterHotKey(_window.Handle, id);
        }

        _set.Clear();
        _taken.Clear();
        if (_paused)
        {
            return;
        }

        foreach (var action in _settings().Shortcuts)
        {
            if (action.Keys is not { } keys)
            {
                continue;
            }

            var id = _set.Count + 1;
            var with = ModNoRepeat | (keys.Ctrl ? ModControl : 0) | (keys.Alt ? ModAlt : 0) | (keys.Shift ? ModShift : 0);
            if (RegisterHotKey(_window.Handle, id, with, (uint)keys.Key))
            {
                _set[id] = action;
            }
            else
            {
                _taken.Add(action.Id);
            }
        }

        Changed?.Invoke();
    }

    public void Dispose()
    {
        Pause(true);
        _window.Dispose();
    }

    /// <summary>The combination held down now with this key as its last, valid or not.</summary>
    internal static Shortcut Held(Key key) => new(
        Keyboard.Modifiers.HasFlag(ModifierKeys.Control),
        Keyboard.Modifiers.HasFlag(ModifierKeys.Alt),
        Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),
        KeyInterop.VirtualKeyFromKey(key));

    private IntPtr OnMessage(IntPtr window, int message, IntPtr id, IntPtr keys, ref bool handled)
    {
        if (message == WmHotKey && _set.TryGetValue((int)id, out var action))
        {
            handled = true;
            Pressed?.Invoke(action);
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
