using System.Windows;
using ControlDeck.Core.Models;

namespace ControlDeck.App.Native;

/// <summary>One page of the native window. Each is built the first time it is opened.</summary>
internal interface IDeckPage
{
    /// <summary>The page has nothing to show without the laptop's readings.</summary>
    bool NeedsStatus => false;

    /// <summary>The page fills the window and scrolls inside, instead of the window scrolling it.</summary>
    bool FillsWindow => false;

    /// <summary>The page came on screen, or left it. Nothing is asked for while it is off.</summary>
    void SetLive(bool live)
    {
    }

    /// <summary>New readings or changed settings. The status is null until the background service answers.</summary>
    void Show(StatusReport? status);

    void SetBusy(bool busy)
    {
    }

    void Fit(Size window)
    {
    }
}
