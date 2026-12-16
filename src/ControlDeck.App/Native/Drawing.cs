using System.Windows.Interop;
using System.Windows.Media;

namespace ControlDeck.App.Native;

/// <summary>
/// Who draws the app's windows. The graphics chip moves the liquid for a
/// fraction of what the CPU needs, but its driver costs 75 MB: it is used only
/// while the window is open. Small windows of their own always use the CPU.
/// </summary>
internal static class Drawing
{
    /// <summary>The graphics chip draws, and not only a part of it.</summary>
    public static bool IsQuick => RenderOptions.ProcessRenderMode == RenderMode.Default && RenderCapability.Tier >> 16 >= 2;

    public static void Use(bool graphicsChip)
    {
        var wanted = graphicsChip ? RenderMode.Default : RenderMode.SoftwareOnly;
        if (RenderOptions.ProcessRenderMode != wanted)
        {
            RenderOptions.ProcessRenderMode = wanted;
        }
    }
}
