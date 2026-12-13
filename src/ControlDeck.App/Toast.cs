using System.IO;
using System.Runtime.InteropServices;
using System.Security;

namespace ControlDeck.App;

/// <summary>
/// A Windows notification with buttons. Windows accepts one only from an app
/// with a Start menu shortcut, which the setup makes; a copy started from
/// anywhere else gets false and has to say it another way. The few Windows
/// interfaces it needs are declared here: the ready-made package for them would
/// make the setup file about twice as large.
/// </summary>
internal sealed class Toast
{
    private readonly IToastNotifier _notifier;
    private readonly IToastNotification _toast;
    private readonly ActivatedHandler _handler;

    private Toast(IToastNotifier notifier, IToastNotification toast, ActivatedHandler handler) => (_notifier, _toast, _handler) = (notifier, toast, handler);

    /// <summary>
    /// The name Windows gives the installed app: the place of its Start menu
    /// shortcut's program, with Program Files written as its folder id.
    /// </summary>
    private static string? AppId
    {
        get
        {
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + Path.DirectorySeparatorChar;
            return Environment.ProcessPath is { } exe && exe.StartsWith(programs, StringComparison.OrdinalIgnoreCase)
                ? @"{6D809377-6AF0-444B-8957-A3773F02200E}\" + exe[programs.Length..]
                : null;
        }
    }

    /// <summary>
    /// Shows a notification. Null when Windows does not take it or the user
    /// switched this app's notifications off. Keep the result: the buttons
    /// work as long as it is held.
    /// </summary>
    /// <param name="chosen">Gets the pressed button's key, or "" for the notification itself. Comes on another thread.</param>
    /// <param name="stays">On screen for about 25 seconds in place of 5.</param>
    /// <param name="appId">Only for trying it out from a copy that is not installed.</param>
    public static Toast? Show(string title, string text, IReadOnlyList<(string Key, string Label)> buttons, Action<string> chosen, bool stays = false, string? appId = null)
    {
        if ((appId ?? AppId) is not { } id)
        {
            return null;
        }

        try
        {
            var actions = string.Concat(buttons.Select(b => $"<action content=\"{Escape(b.Label)}\" arguments=\"{Escape(b.Key)}\"/>"));
            var xml = $"<toast launch=\"\" duration=\"{(stays ? "long" : "short")}\"><visual><binding template=\"ToastGeneric\"><text>{Escape(title)}</text><text>{Escape(text)}</text></binding></visual><actions>{actions}</actions></toast>";

            var manager = Factory<IToastNotificationManagerStatics>("Windows.UI.Notifications.ToastNotificationManager");
            var notifier = WithString(id, manager.CreateToastNotifierWithId);
            if (IsSwitchedOff(notifier))
            {
                return null;
            }

            var document = WithString("Windows.Data.Xml.Dom.XmlDocument", name =>
            {
                Marshal.ThrowExceptionForHR(RoActivateInstance(name, out var made));
                return Take<IXmlDocumentIO>(made);
            });
            WithString(xml, value =>
            {
                document.LoadXml(value);
                return true;
            });

            var toast = Factory<IToastNotificationFactory>("Windows.UI.Notifications.ToastNotification").CreateToastNotification((IXmlDocument)document);
            var handler = new ActivatedHandler(chosen);
            toast.AddActivated(handler);
            notifier.Show(toast);
            return new Toast(notifier, toast, handler);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or TypeLoadException or EntryPointNotFoundException or UnauthorizedAccessException)
        {
            PanelLog.Write($"The notification could not be shown: {ex.Message}");
            return null;
        }
    }

    /// <summary>Takes the notification away again, also from the notification centre.</summary>
    public void Hide()
    {
        try
        {
            _notifier.Hide(_toast);
            GC.KeepAlive(_handler);
        }
        catch (COMException)
        {
            // Already gone.
        }
    }

    private static bool IsSwitchedOff(IToastNotifier notifier)
    {
        try
        {
            return notifier.Setting != 0;
        }
        catch (COMException ex) when (ex.HResult == unchecked((int)0x80070490))
        {
            return false; // "Element not found": this app has not shown one before, so nobody switched it off.
        }
    }

    private static string Escape(string text) => SecurityElement.Escape(text);

    private static T Factory<T>(string name)
        where T : class => WithString(name, value =>
        {
            var id = typeof(T).GUID;
            Marshal.ThrowExceptionForHR(RoGetActivationFactory(value, in id, out var made));
            return Take<T>(made);
        });

    private static T Take<T>(IntPtr made)
        where T : class
    {
        try
        {
            return (T)Marshal.GetObjectForIUnknown(made);
        }
        finally
        {
            Marshal.Release(made);
        }
    }

    private static T WithString<T>(string text, Func<IntPtr, T> use)
    {
        Marshal.ThrowExceptionForHR(WindowsCreateString(text, text.Length, out var value));
        try
        {
            return use(value);
        }
        finally
        {
            _ = WindowsDeleteString(value);
        }
    }

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr name, in Guid id, out IntPtr factory);

    [DllImport("combase.dll")]
    private static extern int RoActivateInstance(IntPtr name, out IntPtr instance);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string text, int length, out IntPtr value);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr value);

    [DllImport("combase.dll")]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr value, out uint length);

    // Windows' own interfaces (windows.ui.notifications.h, windows.data.xml.dom.h). The three
    // "Reserved" methods are those of IInspectable, which every one of them starts with. Only
    // the methods up to the last one used are listed, in their fixed order.
    [ComImport, Guid("50AC103F-D235-4598-BBEF-98FE4D1A3AD4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationManagerStatics
    {
        void Reserved1();

        void Reserved2();

        void Reserved3();

        IToastNotifier CreateToastNotifier();

        IToastNotifier CreateToastNotifierWithId(IntPtr appId);
    }

    [ComImport, Guid("75927B93-03F3-41EC-91D3-6E5BAC1B38E7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotifier
    {
        void Reserved1();

        void Reserved2();

        void Reserved3();

        void Show(IToastNotification toast);

        void Hide(IToastNotification toast);

        /// <summary>0 = on; anything else is a way of being switched off.</summary>
        int Setting { get; }
    }

    [ComImport, Guid("04124B20-82C6-4229-B109-FD9ED4662B53"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationFactory
    {
        void Reserved1();

        void Reserved2();

        void Reserved3();

        IToastNotification CreateToastNotification(IXmlDocument content);
    }

    [ComImport, Guid("997E2675-059E-4E60-8B06-1760917C8B80"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotification
    {
        void Reserved1();

        void Reserved2();

        void Reserved3();

        IntPtr GetContent();

        void SetExpirationTime(IntPtr time);

        IntPtr GetExpirationTime();

        long AddDismissed(IntPtr handler);

        void RemoveDismissed(long token);

        long AddActivated(IActivatedHandler handler);
    }

    [ComImport, Guid("F7F3A506-1E87-42D6-BCFB-B8C809FA5494"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IXmlDocument
    {
    }

    [ComImport, Guid("6CD0E74E-EE65-4489-9EBF-CA43E87BA637"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IXmlDocumentIO
    {
        void Reserved1();

        void Reserved2();

        void Reserved3();

        void LoadXml(IntPtr xml);
    }

    [ComImport, Guid("E3BF92F3-C197-436F-8265-0625824F8DAC"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastActivatedEventArgs
    {
        void Reserved1();

        void Reserved2();

        void Reserved3();

        IntPtr GetArguments();
    }

    /// <summary>TypedEventHandler of ToastNotification and Object. A Windows delegate has no IInspectable part. ComImport also makes it reachable for Windows while it is private here.</summary>
    [ComImport, Guid("AB54DE2D-97D9-5528-B6AD-105AFE156530"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivatedHandler
    {
        void Invoke(IntPtr sender, IntPtr args);
    }

    [ComVisible(true)]
    private sealed class ActivatedHandler(Action<string> chosen) : IActivatedHandler
    {
        public void Invoke(IntPtr sender, IntPtr args)
        {
            var key = "";
            if (args != IntPtr.Zero && Marshal.GetObjectForIUnknown(args) is IToastActivatedEventArgs activated)
            {
                var value = activated.GetArguments();
                key = Marshal.PtrToStringUni(WindowsGetStringRawBuffer(value, out var length), (int)length);
                _ = WindowsDeleteString(value);
            }

            chosen(key);
        }
    }
}
