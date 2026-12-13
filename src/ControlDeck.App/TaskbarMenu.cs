using System.Windows.Shell;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Panel;

namespace ControlDeck.App;

/// <summary>
/// The menu Windows shows on a right-click of the app's taskbar button: the
/// profiles and pages. Windows starts the app with the entry's arguments, and
/// that start reaches the running copy through <see cref="AppRequests"/>.
/// </summary>
internal sealed class TaskbarMenu
{
    private IReadOnlyList<GameProfile> _shown = [];

    /// <summary>Writes the menu again when the profiles changed.</summary>
    public void Show(IReadOnlyList<GameProfile> profiles)
    {
        if (Environment.ProcessPath is not { } app || _shown.SequenceEqual(profiles))
        {
            return;
        }

        _shown = profiles;
        var menu = new JumpList { ShowFrequentCategory = false, ShowRecentCategory = false };
        // Windows shows the category added last at the top.
        menu.JumpItems.AddRange(AppRequest.Pages.Select(p => Entry("Open page", p.Label, p.Hint, $"--page {p.Value}")));
        menu.JumpItems.AddRange(profiles.Where(p => AppRequest.IsPlain(p.Id)).Select(p => Entry("Set profile", p.Name, PanelChoices.Describe(p), $"--profile {p.Id}")));
        JumpList.SetJumpList(System.Windows.Application.Current, menu);
        menu.Apply();

        JumpTask Entry(string category, string title, string hint, string arguments) => new()
        {
            CustomCategory = category,
            Title = title,
            Description = hint,
            ApplicationPath = app,
            Arguments = arguments,
            IconResourcePath = app,
        };
    }
}
