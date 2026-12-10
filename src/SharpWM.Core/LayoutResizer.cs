using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>
/// Changes the relative size (weights) of tiled containers.
/// </summary>
public static class LayoutResizer
{
    /// <summary>Smallest share a container can be shrunk to, relative to its parent.</summary>
    public const double MinFraction = 0.05;

    /// <summary>
    /// Grows (positive) or shrinks (negative) <paramref name="window"/> by <paramref name="pixels"/>
    /// along <paramref name="axis"/> (Horizontal = width, Vertical = height).
    /// The space is taken from / given to its siblings proportionally.
    /// Returns false when the window cannot be resized along that axis
    /// (e.g. it is alone in that direction).
    /// </summary>
    public static bool ResizeByPixels(TilingEngine tiling, WindowContainer window, Direction axis, int pixels)
    {
        if (!window.IsTiling || pixels == 0) return false;
        if (FindWorkspace(window) is not { Parent: MonitorContainer monitor } ws) return false;

        var (node, parent) = FindResizable(window, axis);
        if (node is null || parent is null) return false;

        var rects = tiling.CalculateContainers(ws, monitor.WorkingArea);
        if (!rects.TryGetValue(parent, out var parentRect)) return false;

        double parentSize = axis == Direction.Horizontal ? parentRect.Width : parentRect.Height;
        if (parentSize <= 0) return false;

        return Apply(node, parent, pixels / parentSize);
    }

    /// <summary>
    /// Like <see cref="ResizeByPixels"/>, with the amount expressed as a percentage
    /// of the monitor working area (so a step has the same size everywhere).
    /// </summary>
    public static bool ResizeByPercent(TilingEngine tiling, WindowContainer window, Direction axis, double percent)
    {
        if (FindWorkspace(window) is not { Parent: MonitorContainer monitor }) return false;
        var area = monitor.WorkingArea;
        int pixels = (int)Math.Round((axis == Direction.Horizontal ? area.Width : area.Height) * percent / 100.0);
        return ResizeByPixels(tiling, window, axis, pixels);
    }

    /// <summary>
    /// Nearest ancestor (starting from the window itself) whose parent splits along
    /// <paramref name="axis"/> and has at least one other tiled child.
    /// </summary>
    private static (Container? Node, Container? Parent) FindResizable(WindowContainer window, Direction axis)
    {
        Container node = window;
        while (node.Parent is { } parent and not MonitorContainer)
        {
            if (DirectionOf(parent) == axis && TilingEngine.TilingChildren(parent).Count > 1)
                return (node, parent);
            if (parent is WorkspaceContainer) break;
            node = parent;
        }
        return (null, null);
    }

    private static bool Apply(Container node, Container parent, double delta)
    {
        var siblings = TilingEngine.TilingChildren(parent);
        int n = siblings.Count;
        double total = siblings.Sum(c => c.Weight);
        if (total <= 0) return false;

        double current = node.Weight / total;
        double target = Math.Clamp(current + delta, MinFraction, 1 - MinFraction * (n - 1));
        if (Math.Abs(target - current) < 1e-6) return false;

        double othersOld = 1 - current;
        double othersNew = 1 - target;

        foreach (var c in siblings)
        {
            double fraction = c == node
                ? target
                : othersOld > 0 ? (c.Weight / total) * othersNew / othersOld : othersNew / (n - 1);
            // Store as fraction * n: the average weight stays 1, so new siblings get a fair share.
            c.Weight = Math.Max(fraction, MinFraction / 2) * n;
        }
        return true;
    }

    private static Direction? DirectionOf(Container c) => c switch
    {
        WorkspaceContainer ws => ws.TilingDirection,
        SplitContainer s      => s.Direction,
        _ => null
    };

    private static WorkspaceContainer? FindWorkspace(Container c)
    {
        for (var p = c.Parent; p is not null; p = p.Parent)
            if (p is WorkspaceContainer ws) return ws;
        return null;
    }
}
