namespace ControlDeck.App.Native;

/// <summary>What the tray icon needs from the app's window, web or native.</summary>
internal interface IDeckWindow
{
    event Action? HiddenToTray;

    /// <summary>The window is in front and in use.</summary>
    bool IsActive { get; }

    void ShowPanel();

    void ReloadPanel();

    void PrepareToQuit();

    /// <summary>Shows a warning in the window. False when it cannot show one now.</summary>
    bool ShowWarning(string message);
}
