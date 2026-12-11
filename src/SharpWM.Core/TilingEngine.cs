using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>
/// Computes the Rect of every tiling window of a workspace, walking the
/// container tree recursively (workspace → split containers → windows).
/// </summary>
public sealed class TilingEngine
{
    private readonly int _innerGap;
    private readonly Edges _outer;

    public TilingEngine(int innerGap = 8, int outerGap = 8)
        : this(innerGap, Edges.Uniform(outerGap)) { }

    /// <param name="outerGap">Gap between the windows and each edge of the working area.</param>
    public TilingEngine(int innerGap, Edges outerGap)
    {
        _innerGap = Math.Max(0, innerGap);
        _outer = new Edges(Math.Max(0, outerGap.Top), Math.Max(0, outerGap.Right),
                           Math.Max(0, outerGap.Bottom), Math.Max(0, outerGap.Left));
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
        Layout(workspace, workspace.TilingDirection, Inner(area), result, null);
        return result.AsReadOnly();
    }

    /// <summary>
    /// Rect of every tiled container of the workspace (the workspace itself,
    /// split containers and windows).
    /// </summary>
    public IReadOnlyDictionary<Container, Rect> CalculateContainers(WorkspaceContainer workspace, Rect area)
    {
        var rects = new Dictionary<Container, Rect>();
        var inner = Inner(area);
        rects[workspace] = inner;
        Layout(workspace, workspace.TilingDirection, inner, [], rects);
        return rects;
    }

    private Rect Inner(Rect area) => new(
        area.X + _outer.Left,
        area.Y + _outer.Top,
        Math.Max(1, area.Width  - _outer.Left - _outer.Right),
        Math.Max(1, area.Height - _outer.Top - _outer.Bottom));

    private void Layout(Container node, Direction direction, Rect area,
        List<(WindowContainer, Rect)> result, Dictionary<Container, Rect>? containers)
    {
        var children = TilingChildren(node);
        if (children.Count == 0) return;

        var rects = Split(area, children.Select(c => c.Weight).ToList(), direction);
        for (int i = 0; i < children.Count; i++)
        {
            if (containers is not null) containers[children[i]] = rects[i];
            switch (children[i])
            {
                case WindowContainer w:
                    result.Add((w, rects[i]));
                    break;
                case SplitContainer s:
                    Layout(s, s.Direction, rects[i], result, containers);
                    break;
            }
        }
    }

    /// <summary>Children of <paramref name="node"/> that take part in the layout.</summary>
    public static List<Container> TilingChildren(Container node) =>
        node.Children.Where(HasTilingContent).ToList();

    private static bool HasTilingContent(Container c) => c switch
    {
        WindowContainer w => w.IsTiling,
        SplitContainer s  => s.Children.Any(HasTilingContent),
        _ => false
    };

    /// <summary>
    /// Splits the area in slots proportional to <paramref name="weights"/>,
    /// separated by the inner gap.
    /// </summary>
    private List<Rect> Split(Rect area, List<double> weights, Direction direction)
    {
        int count = weights.Count;
        if (count == 1)
            return [area];

        var result = new List<Rect>(count);
        int totalGap = _innerGap * (count - 1);
        bool horizontal = direction == Direction.Horizontal;
        int usable = Math.Max(count, (horizontal ? area.Width : area.Height) - totalGap);

        double total = weights.Sum(w => Math.Max(w, 0.0001));
        double acc = 0;
        int pos = horizontal ? area.X : area.Y;
        int prevEdge = 0;

        for (int i = 0; i < count; i++)
        {
            acc += Math.Max(weights[i], 0.0001);
            // Round cumulative edges so the last slot ends exactly at the area edge.
            int edge = i == count - 1 ? usable : (int)Math.Round(usable * acc / total);
            int size = Math.Max(1, edge - prevEdge);
            prevEdge = edge;

            result.Add(horizontal
                ? new Rect(pos, area.Y, size, area.Height)
                : new Rect(area.X, pos, area.Width, size));
            pos += size + _innerGap;
        }

        return result;
    }
}
