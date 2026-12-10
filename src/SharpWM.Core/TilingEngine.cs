using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>
/// Computes the Rect of every tiling window of a workspace, walking the
/// container tree recursively (workspace → split containers → windows).
/// </summary>
public sealed class TilingEngine
{
    private readonly int _innerGap;
    private readonly int _outerGap;

    public TilingEngine(int innerGap = 8, int outerGap = 8)
    {
        _innerGap = Math.Max(0, innerGap);
        _outerGap = Math.Max(0, outerGap);
    }

    /// <summary>
    /// Returns the list of (WindowContainer, Rect) to apply to every tiling window
    /// of the workspace, laid out inside <paramref name="area"/> (usually the monitor working area).
    /// </summary>
    public IReadOnlyList<(WindowContainer Window, Rect Rect)> Calculate(
        WorkspaceContainer workspace,
        Rect area)
    {
        var result = new List<(WindowContainer, Rect)>();

        var available = new Rect(
            area.X + _outerGap,
            area.Y + _outerGap,
            Math.Max(1, area.Width  - _outerGap * 2),
            Math.Max(1, area.Height - _outerGap * 2));

        Layout(workspace, workspace.TilingDirection, available, result);
        return result.AsReadOnly();
    }

    private void Layout(Container node, Direction direction, Rect area, List<(WindowContainer, Rect)> result)
    {
        var children = node.Children.Where(HasTilingContent).ToList();
        if (children.Count == 0) return;

        var rects = Split(area, children.Count, direction);
        for (int i = 0; i < children.Count; i++)
        {
            switch (children[i])
            {
                case WindowContainer w:
                    result.Add((w, rects[i]));
                    break;
                case SplitContainer s:
                    Layout(s, s.Direction, rects[i], result);
                    break;
            }
        }
    }

    private static bool HasTilingContent(Container c) => c switch
    {
        WindowContainer w => w.IsTiling,
        SplitContainer s  => s.Children.Any(HasTilingContent),
        _ => false
    };

    /// <summary>Splits the area in N equal slots separated by the inner gap.</summary>
    private List<Rect> Split(Rect area, int count, Direction direction)
    {
        if (count == 1)
            return [area];

        var result = new List<Rect>(count);
        int totalGap = _innerGap * (count - 1);

        if (direction == Direction.Horizontal)
        {
            int usable = Math.Max(count, area.Width - totalGap);
            int x = area.X;
            for (int i = 0; i < count; i++)
            {
                // Distribute the remainder so that the last slot ends exactly at the area edge.
                int w = usable * (i + 1) / count - usable * i / count;
                result.Add(new Rect(x, area.Y, w, area.Height));
                x += w + _innerGap;
            }
        }
        else
        {
            int usable = Math.Max(count, area.Height - totalGap);
            int y = area.Y;
            for (int i = 0; i < count; i++)
            {
                int h = usable * (i + 1) / count - usable * i / count;
                result.Add(new Rect(area.X, y, area.Width, h));
                y += h + _innerGap;
            }
        }

        return result;
    }
}
