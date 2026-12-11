using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>
/// Places a new tiled window by splitting the focused one (dwindle / spiral).
/// </summary>
public static class AutoTiler
{
    /// <summary>
    /// Inserts <paramref name="window"/> by splitting <paramref name="focused"/>
    /// (a tiled window of <paramref name="ws"/>). The focused window keeps
    /// <paramref name="ratio"/> of the space, the new one the rest.
    /// </summary>
    public static void Insert(TilingEngine tiling, WorkspaceContainer ws, WindowContainer focused,
        WindowContainer window, AutoTilingMode mode, double ratio)
    {
        var parent = focused.Parent ?? throw new InvalidOperationException("Focused window is not attached.");
        ratio = Math.Clamp(ratio, 0.1, 0.9);

        // Split along the longer side of the focused window.
        var area = (ws.Parent as MonitorContainer)?.WorkingArea ?? new Rect(0, 0, 1920, 1080);
        var rects = tiling.CalculateContainers(ws, area);
        var rect = rects.TryGetValue(focused, out var r) ? r : area;
        var direction = rect.Width >= rect.Height ? Direction.Horizontal : Direction.Vertical;

        Container container;
        int siblings = TilingEngine.TilingChildren(parent).Count;
        if (siblings <= 1)
        {
            // Alone in its container: reuse it. A split created by an explicit
            // tiling-direction command keeps the direction the user chose.
            container = parent;
            if (parent is WorkspaceContainer w) w.TilingDirection = direction;
            else if (parent is SplitContainer s) direction = s.Direction;
        }
        else
        {
            var split = new SplitContainer { Direction = direction };
            parent.ReplaceChild(focused, split);
            split.AddChild(focused);
            container = split;
        }

        // Spiral: the new window turns clockwise around the previous ones
        // (right, below, left, above, …), depending on how deep the split is.
        bool before = mode == AutoTilingMode.Spiral && Depth(container) % 4 >= 2;
        int index = container.Children.IndexOf(focused);
        container.InsertChild(before ? index : index + 1, window);

        focused.Weight = ratio * 2;
        window.Weight = (1 - ratio) * 2;
    }

    /// <summary>Number of split containers between the workspace and <paramref name="c"/> (inclusive).</summary>
    private static int Depth(Container c)
    {
        int depth = 0;
        for (var n = c; n is SplitContainer; n = n.Parent!) depth++;
        return depth;
    }
}
