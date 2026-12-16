namespace ControlDeck.Core.Panel;

/// <summary>A window's place on the screen, in pixels. Right and Bottom are just outside it.</summary>
public readonly record struct ScreenArea(int Left, int Top, int Right, int Bottom)
{
    public bool IsEmpty => Right <= Left || Bottom <= Top;
}

/// <summary>Whether other windows hide a window completely, so that it need not be kept up to date.</summary>
public static class WindowCover
{
    /// <param name="above">The windows in front of it, in any order. They may overlap.</param>
    public static bool Hides(ScreenArea window, IEnumerable<ScreenArea> above)
    {
        if (window.IsEmpty)
        {
            return false;
        }

        List<ScreenArea> inSight = [window];
        foreach (var cover in above)
        {
            inSight = [.. inSight.SelectMany(part => Without(part, cover))];
            if (inSight.Count == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What is left of an area beside a window: at most a strip on each side.</summary>
    private static IEnumerable<ScreenArea> Without(ScreenArea area, ScreenArea cover)
    {
        var shared = new ScreenArea(
            Math.Max(area.Left, cover.Left), Math.Max(area.Top, cover.Top),
            Math.Min(area.Right, cover.Right), Math.Min(area.Bottom, cover.Bottom));
        if (shared.IsEmpty)
        {
            return [area];
        }

        ScreenArea[] strips =
        [
            area with { Bottom = shared.Top },
            area with { Top = shared.Bottom },
            new(area.Left, shared.Top, shared.Left, shared.Bottom),
            new(shared.Right, shared.Top, area.Right, shared.Bottom),
        ];
        return strips.Where(s => !s.IsEmpty);
    }
}
