using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>
/// Receives commands and applies them to the <see cref="WmState"/>.
/// Side effects on real windows (close, floating placement) go through the
/// optional <see cref="IWindowApi"/>; layout/visibility is applied afterwards
/// by <see cref="WindowManager"/>.
/// </summary>
public sealed class CommandDispatcher
{
    private readonly WmState _state;
    private readonly IWindowApi? _api;
    private readonly TilingEngine _tiling;

    public CommandDispatcher(WmState state, IWindowApi? api = null, TilingEngine? tiling = null)
    {
        _state  = state;
        _api    = api;
        _tiling = tiling ?? new TilingEngine();
    }

    public CommandResult Dispatch(ICommand command) => command switch
    {
        FocusWorkspaceCommand        c => HandleFocusWorkspace(c),
        MoveToWorkspaceCommand       c => HandleMoveToWorkspace(c),
        SetTilingDirectionCommand    c => HandleSetTilingDirection(c.Direction),
        ToggleTilingDirectionCommand _ => HandleToggleTilingDirection(),
        ToggleFloatingCommand        _ => HandleToggleFloating(),
        ToggleFullscreenCommand      _ => HandleToggleFullscreen(),
        ResizeCommand                c => HandleResize(c),
        BalanceCommand               _ => HandleBalance(),
        CloseWindowCommand           _ => HandleCloseWindow(),
        ToggleMinimizedCommand       _ => HandleMinimize(),
        FocusCommand                 c => HandleFocus(c),
        MoveWindowCommand            c => HandleMoveWindow(c),
        MoveWorkspaceCommand         c => HandleMoveWorkspace(c),
        _ => CommandResult.Fail($"Unhandled command: {command.GetType().Name}")
    };

    // ── Focus workspace ─────────────────────────────────────────

    /// <summary>
    /// Resolves a workspace name, including the special names
    /// <c>next</c>, <c>prev</c> and <c>recent</c> (a workspace actually named
    /// like that takes precedence).
    /// </summary>
    private WorkspaceContainer? ResolveWorkspace(string name)
    {
        var byName = _state.GetWorkspace(name);
        if (byName is not null) return byName;

        var current = _state.FocusedWorkspace;
        switch (name.ToLowerInvariant())
        {
            case "recent":
                // May have been removed by a config reload.
                return _state.RecentWorkspace is { Parent: MonitorContainer } recent ? recent : null;
            case "next":
            case "prev":
            case "previous":
                var all = _state.OrderedWorkspaces;
                if (all.Count == 0) return null;
                int idx = current is null ? -1 : IndexOf(all, current);
                int step = name.Equals("next", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
                return all[((idx + step) % all.Count + all.Count) % all.Count];
            default:
                return null;
        }
    }

    private static int IndexOf(IReadOnlyList<WorkspaceContainer> list, WorkspaceContainer ws)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i] == ws) return i;
        return -1;
    }

    private CommandResult HandleFocusWorkspace(FocusWorkspaceCommand cmd)
    {
        var target = ResolveWorkspace(cmd.WorkspaceName);
        if (target is null)
            return cmd.WorkspaceName.Equals("recent", StringComparison.OrdinalIgnoreCase)
                ? CommandResult.NoOp()
                : CommandResult.Fail($"Workspace '{cmd.WorkspaceName}' not found");

        BringToFocusedMonitor(target);
        var monitor = target.Parent as MonitorContainer;
        if (monitor is null)
            return CommandResult.Fail("Monitor not found for workspace");

        ActivateWorkspace(monitor, target);
        return CommandResult.Ok();
    }

    /// <summary>
    /// An empty, hidden workspace not bound to a monitor is "created" where the
    /// user is: it moves to the focused monitor (like GlazeWM, where empty
    /// workspaces don't exist and are created on the focused monitor).
    /// </summary>
    private void BringToFocusedMonitor(WorkspaceContainer target)
    {
        if (target.IsActive || target.Windows.Any() || target.BindToMonitor is not null) return;
        if (_state.FocusedMonitor is not { } focused || target.Parent is not MonitorContainer from || from == focused) return;

        from.RemoveChild(target);
        focused.AddChild(target);
        target.HomeMonitor = null;
        target.HomeBounds = null;
        target.WasActiveOnHome = false;
    }

    private void ActivateWorkspace(MonitorContainer monitor, WorkspaceContainer target)
    {
        _state.ActivateWorkspace(target);

        var toFocus = target.LastFocused is { } last && _state.WorkspaceOf(last) == target
            ? last
            : target.Windows.FirstOrDefault(w => !w.IsMinimized);

        _state.SetFocus(toFocus);
        _state.SetFocusedMonitor(monitor);
    }

    // ── Move to workspace ────────────────────────────────────────

    private CommandResult HandleMoveToWorkspace(MoveToWorkspaceCommand cmd)
    {
        if (_state.FocusedWindow is null)
            return CommandResult.NoOp();

        var target = ResolveWorkspace(cmd.WorkspaceName);
        if (target is null)
            return cmd.WorkspaceName.Equals("recent", StringComparison.OrdinalIgnoreCase)
                ? CommandResult.NoOp()
                : CommandResult.Fail($"Workspace '{cmd.WorkspaceName}' not found");

        var window = _state.FocusedWindow;
        var source = _state.WorkspaceOf(window);
        if (source == target)
            return CommandResult.NoOp();

        BringToFocusedMonitor(target);
        _state.DetachWindow(window);
        target.AddChild(window);
        target.LastFocused = window;

        if (target.IsActive)
        {
            // Target is visible on another monitor: focus follows the window.
            _state.SetFocus(window);
        }
        else
        {
            // Window disappears from view: focus the next window of the source workspace.
            var next = source?.LastFocused ?? source?.Windows.FirstOrDefault(w => !w.IsMinimized);
            _state.SetFocus(next);
            if (next is null && source?.Parent is MonitorContainer m)
                _state.SetFocusedMonitor(m);
        }

        return CommandResult.Ok();
    }

    // ── Move workspace to monitor ────────────────────────────────

    private CommandResult HandleMoveWorkspace(MoveWorkspaceCommand cmd)
    {
        var source = _state.FocusedMonitor;
        var ws = source?.ActiveWorkspace;
        if (source is null || ws is null)
            return CommandResult.NoOp();

        var target = FindMonitor(source, cmd.Direction);
        if (target is null)
            return CommandResult.NoOp();

        if (source.Workspaces.Count() < 2)
            return CommandResult.Fail($"Workspace '{ws.Name}' is the only one on its monitor");

        // The source monitor shows its most recent other workspace (or the first one).
        var replacement = _state.RecentWorkspace is { } recent && recent != ws && recent.Parent == source
            ? recent
            : source.Workspaces.OrderBy(w => w.Order).First(w => w != ws);

        source.RemoveChild(ws);
        target.AddChild(ws);
        ws.HomeMonitor = null;
        ws.HomeBounds = null;
        _state.ActivateWorkspace(replacement);
        _state.ActivateWorkspace(ws);

        _state.SetFocus(_state.FocusedWindow is { } f && _state.WorkspaceOf(f) == ws ? f : ws.LastFocused);
        _state.SetFocusedMonitor(target);
        return CommandResult.Ok();
    }

    // ── Tiling direction ─────────────────────────────────────────

    private CommandResult HandleToggleTilingDirection()
    {
        if (_state.FocusedWindow?.Parent is not { } parent)
            return CommandResult.NoOp();

        var current = DirectionOf(parent);
        return HandleSetTilingDirection(current == Direction.Horizontal ? Direction.Vertical : Direction.Horizontal);
    }

    private CommandResult HandleSetTilingDirection(Direction direction)
    {
        var window = _state.FocusedWindow;
        if (window?.Parent is not { } parent)
            return CommandResult.NoOp();

        if (DirectionOf(parent) == direction)
            return CommandResult.NoOp();

        int siblings = parent.Children.Count(c => c is not WindowContainer w || w.IsTiling);
        if (siblings <= 1 || window.IsFloating)
        {
            SetDirection(parent, direction);
            return CommandResult.Ok();
        }

        // Wrap the focused window in a new split: next windows opened while it is
        // focused will be placed next to it in the requested direction.
        var split = new SplitContainer { Direction = direction };
        parent.ReplaceChild(window, split);
        split.AddChild(window);
        return CommandResult.Ok();
    }

    private static Direction DirectionOf(Container c) => c switch
    {
        WorkspaceContainer ws => ws.TilingDirection,
        SplitContainer s      => s.Direction,
        _ => Direction.Horizontal
    };

    private static void SetDirection(Container c, Direction direction)
    {
        if (c is WorkspaceContainer ws) ws.TilingDirection = direction;
        else if (c is SplitContainer s) s.Direction = direction;
    }

    // ── Resize ───────────────────────────────────────────────────

    private CommandResult HandleResize(ResizeCommand cmd)
    {
        var window = _state.FocusedWindow;
        if (window is null || !window.IsTiling)
            return CommandResult.NoOp();

        if (cmd.Pixels)
            LayoutResizer.ResizeByPixels(_tiling, window, cmd.Axis, (int)Math.Round(cmd.Amount));
        else
            LayoutResizer.ResizeByPercent(_tiling, window, cmd.Axis, cmd.Amount);
        return CommandResult.Ok();
    }

    private CommandResult HandleBalance()
    {
        var ws = _state.FocusedWindow is { } w ? _state.WorkspaceOf(w) : _state.FocusedMonitor?.ActiveWorkspace;
        if (ws is null)
            return CommandResult.NoOp();

        foreach (var c in ws.Descendants())
            c.Weight = 1.0;
        return CommandResult.Ok();
    }

    // ── Floating ─────────────────────────────────────────────────

    private CommandResult HandleToggleFullscreen()
    {
        var window = _state.FocusedWindow;
        if (window is null || window.IsMinimized)
            return CommandResult.NoOp();

        if (window.IsFullscreen)
        {
            window.IsFullscreen = false;
            return CommandResult.Ok();
        }

        // One fullscreen window per workspace.
        if (_state.WorkspaceOf(window) is { } ws)
            foreach (var other in ws.Windows)
                other.IsFullscreen = false;

        if (window.IsFloating && _api is not null)
            window.LastFloatingBounds = _api.GetBounds(window.Handle);

        window.IsFullscreen = true;
        return CommandResult.Ok();
    }

    private CommandResult HandleToggleFloating()
    {
        var window = _state.FocusedWindow;
        if (window is null)
            return CommandResult.NoOp();

        if (window.IsFullscreen)
        {
            // Fullscreen → back into the tiling layout (never "un-tile" a fullscreen window).
            window.IsFullscreen = false;
            window.IsFloating = false;
            return CommandResult.Ok();
        }

        window.IsFloating = !window.IsFloating;

        if (window.IsFloating && _api is not null && _state.MonitorOf(window) is { } monitor)
        {
            var area = monitor.WorkingArea;
            var bounds = window.LastFloatingBounds.IsEmpty
                ? new Rect(area.X + area.Width / 6, area.Y + area.Height / 6, area.Width * 2 / 3, area.Height * 2 / 3)
                : window.LastFloatingBounds;
            _api.SetBounds(window.Handle, bounds);
        }

        return CommandResult.Ok();
    }

    // ── Close window ─────────────────────────────────────────────

    private CommandResult HandleCloseWindow()
    {
        var window = _state.FocusedWindow;
        if (window is null)
            return CommandResult.NoOp();

        if (_api is not null)
        {
            // Ask the application to close; the window is removed from the tree
            // when the destroy event arrives (the app may refuse, e.g. unsaved changes).
            _api.Close(window.Handle);
        }
        else
        {
            _state.DetachWindow(window);
            _state.SetFocus(null);
        }
        return CommandResult.Ok();
    }

    private CommandResult HandleMinimize()
    {
        var window = _state.FocusedWindow;
        if (window is null || window.IsMinimized || _api is null)
            return CommandResult.NoOp();

        // The minimize event updates the layout; a minimized window is
        // restored from the taskbar (or Alt+Tab).
        _api.Minimize(window.Handle);
        return CommandResult.Ok();
    }

    // ── Focus direction ──────────────────────────────────────────

    private CommandResult HandleFocus(FocusCommand cmd)
    {
        var focused = _state.FocusedWindow;
        if (focused is null)
        {
            // Nothing focused: try to enter the monitor in that direction.
            var current = _state.FocusedMonitor;
            var other = current is null ? null : FindMonitor(current, cmd.Direction);
            if (other?.ActiveWorkspace is { } ows)
            {
                _state.SetFocus(ows.LastFocused ?? ows.Windows.FirstOrDefault(w => w.IsTiling));
                _state.SetFocusedMonitor(other);
                return CommandResult.Ok();
            }
            return CommandResult.NoOp();
        }

        var target = FindNeighbour(focused, cmd.Direction);
        if (target is not null)
        {
            _state.SetFocus(target);
            return CommandResult.Ok();
        }

        // Nothing in this workspace: jump to the adjacent monitor.
        var monitor = _state.MonitorOf(focused);
        var next = monitor is null ? null : FindMonitor(monitor, cmd.Direction);
        if (next?.ActiveWorkspace is not { } nextWs)
            return CommandResult.NoOp();

        var nextWindow = nextWs.LastFocused ?? ClosestToEdge(nextWs, next, cmd.Direction);
        _state.SetFocus(nextWindow);
        if (nextWindow is null) _state.SetFocusedMonitor(next);
        return CommandResult.Ok();
    }

    // ── Move window ──────────────────────────────────────────────

    /// <summary>
    /// Moves the focused window in the tree, like GlazeWM:
    /// <list type="bullet">
    /// <item>next to a sibling in that direction: swap with it (or enter it, if it is a split);</item>
    /// <item>at the edge of a split: leave the split, next to it in the first ancestor along that axis;</item>
    /// <item>at the edge of a workspace tiled the other way: the workspace turns to that
    /// direction and the window takes the whole side (A|B + move B up → B over A);</item>
    /// <item>at the edge of the workspace along that axis: to the monitor in that direction.</item>
    /// </list>
    /// </summary>
    private CommandResult HandleMoveWindow(MoveWindowCommand cmd)
    {
        var window = _state.FocusedWindow;
        if (window is { IsFullscreen: true, IsMinimized: false })
        {
            // Moving a fullscreen window puts it back into the tiling layout.
            window.IsFullscreen = false;
            window.IsFloating = false;
        }
        if (window is null || !window.IsTiling)
            return CommandResult.NoOp();
        var ws = _state.WorkspaceOf(window);
        if (ws is null) return CommandResult.NoOp();

        var axis = cmd.Direction is MoveDirection.Left or MoveDirection.Right ? Direction.Horizontal : Direction.Vertical;
        bool forward = cmd.Direction is MoveDirection.Right or MoveDirection.Down;

        // 1. Inside the workspace: walk up until a container along this axis has room.
        Container child = window;
        for (var node = window.Parent; node is SplitContainer or WorkspaceContainer; child = node, node = node.Parent)
        {
            if (DirectionOf(node) != axis) continue;

            var siblings = TilingEngine.TilingChildren(node);
            int target = siblings.IndexOf(child) + (forward ? 1 : -1);
            bool atEdge = target < 0 || target >= siblings.Count;
            // At the edge with nothing further that way: only a window inside a nested
            // split can still move, by leaving that split (A|C below B, move A down → B, C, A).
            if (atEdge && child == window) continue;

            if (!atEdge && child == window)
            {
                switch (siblings[target])
                {
                    case WindowContainer other:
                        WmState.SwapWindows(window, other);
                        break;
                    case SplitContainer split:
                        _state.DetachWindow(window);
                        if (split.Direction == axis)
                            split.InsertChild(forward ? 0 : split.Children.Count, window);
                        else
                            split.AddChild(window);
                        break;
                }
            }
            else
            {
                // Leave the split: next to it, in this container.
                int index = node.Children.IndexOf(child);
                _state.DetachWindow(window); // the branch keeps its index (it may be flattened)
                node.InsertChild(forward ? index + 1 : index, window);
            }
            _state.SetFocus(window);
            return CommandResult.Ok();
        }

        // 2. Workspace tiled the other way: turn it, the window takes the whole side.
        if (ws.TilingDirection != axis && TilingEngine.TilingChildren(ws).Count(c => c != window) > 0)
        {
            _state.DetachWindow(window);
            var rest = TilingEngine.TilingChildren(ws);
            if (rest.Count == 1 && rest[0] is SplitContainer only && only.Direction == axis)
            {
                // Already split along this axis: unwrap it instead of nesting the same direction.
                int at = ws.Children.IndexOf(only);
                ws.RemoveChild(only);
                foreach (var c in only.Children.ToList())
                {
                    double weight = c.Weight;
                    ws.InsertChild(at++, c);
                    c.Weight = weight;
                }
            }
            else if (rest.Count > 1)
            {
                var wrapper = new SplitContainer { Direction = ws.TilingDirection };
                int at = ws.Children.IndexOf(rest[0]);
                foreach (var c in rest)
                {
                    double weight = c.Weight;
                    wrapper.AddChild(c);
                    c.Weight = weight;
                }
                ws.InsertChild(at, wrapper);
            }
            ws.TilingDirection = axis;

            var others = TilingEngine.TilingChildren(ws);
            double share = others.Sum(c => c.Weight) / Math.Max(1, others.Count);
            int position = forward ? ws.Children.Count : 0;
            ws.InsertChild(position, window);
            window.Weight = share;
            _state.SetFocus(window);
            return CommandResult.Ok();
        }

        // 3. Edge of the workspace: move the window to the adjacent monitor.
        var monitor = _state.MonitorOf(window);
        var next = monitor is null ? null : FindMonitor(monitor, cmd.Direction);
        if (next?.ActiveWorkspace is not { } nextWs)
            return CommandResult.NoOp();

        _state.DetachWindow(window);
        // Enter from the side we come from (moving up → at the bottom of the monitor above).
        if (nextWs.TilingDirection == axis && !forward)
            nextWs.AddChild(window);
        else if (nextWs.TilingDirection == axis)
            nextWs.InsertChild(0, window);
        else
            nextWs.AddChild(window);
        _state.SetFocus(window);
        return CommandResult.Ok();
    }

    // ── Geometry helpers ─────────────────────────────────────────

    private IReadOnlyList<(WindowContainer Window, Rect Rect)> LayoutOf(WorkspaceContainer ws)
    {
        var monitor = ws.Parent as MonitorContainer;
        var area = monitor?.WorkingArea ?? new Rect(0, 0, 1920, 1080);
        return _tiling.Calculate(ws, area);
    }

    /// <summary>Nearest tiling window of the same workspace in the given direction.</summary>
    private WindowContainer? FindNeighbour(WindowContainer window, MoveDirection direction)
    {
        var ws = _state.WorkspaceOf(window);
        if (ws is null) return null;

        var layout = LayoutOf(ws);
        var self = layout.FirstOrDefault(l => l.Window == window);
        if (self.Window is null)
        {
            // Floating / minimized window: fall back to the first tiling window.
            return layout.Count > 0 ? layout[0].Window : null;
        }

        return layout
            .Where(l => l.Window != window && IsInDirection(self.Rect, l.Rect, direction))
            .OrderBy(l => Distance(self.Rect, l.Rect, direction))
            .Select(l => l.Window)
            .FirstOrDefault();
    }

    private WindowContainer? ClosestToEdge(WorkspaceContainer ws, MonitorContainer monitor, MoveDirection direction)
    {
        var layout = LayoutOf(ws);
        if (layout.Count == 0) return null;
        var area = monitor.WorkingArea;
        return direction switch
        {
            MoveDirection.Right => layout.MinBy(l => l.Rect.X - area.X).Window,
            MoveDirection.Left  => layout.MinBy(l => area.Right - l.Rect.Right).Window,
            MoveDirection.Down  => layout.MinBy(l => l.Rect.Y - area.Y).Window,
            _                   => layout.MinBy(l => area.Bottom - l.Rect.Bottom).Window,
        };
    }

    private MonitorContainer? FindMonitor(MonitorContainer from, MoveDirection direction)
    {
        var a = from.Bounds;
        return _state.AllMonitors
            .Where(m => m != from && IsInDirection(a, m.Bounds, direction))
            .OrderBy(m => Distance(a, m.Bounds, direction))
            .FirstOrDefault();
    }

    private static bool IsInDirection(Rect from, Rect to, MoveDirection direction) => direction switch
    {
        MoveDirection.Left  => to.Right  <= from.X + 1      && OverlapsY(from, to),
        MoveDirection.Right => to.X      >= from.Right - 1  && OverlapsY(from, to),
        MoveDirection.Up    => to.Bottom <= from.Y + 1      && OverlapsX(from, to),
        MoveDirection.Down  => to.Y      >= from.Bottom - 1 && OverlapsX(from, to),
        _ => false
    };

    private static bool OverlapsX(Rect a, Rect b) => a.X < b.Right && b.X < a.Right;
    private static bool OverlapsY(Rect a, Rect b) => a.Y < b.Bottom && b.Y < a.Bottom;

    private static long Distance(Rect from, Rect to, MoveDirection direction)
    {
        long primary = direction switch
        {
            MoveDirection.Left  => from.X - to.Right,
            MoveDirection.Right => to.X - from.Right,
            MoveDirection.Up    => from.Y - to.Bottom,
            _                   => to.Y - from.Bottom,
        };
        long secondary = direction is MoveDirection.Left or MoveDirection.Right
            ? Math.Abs((from.Y + from.Height / 2) - (to.Y + to.Height / 2))
            : Math.Abs((from.X + from.Width / 2) - (to.X + to.Width / 2));
        return primary * 100_000 + secondary;
    }
}
