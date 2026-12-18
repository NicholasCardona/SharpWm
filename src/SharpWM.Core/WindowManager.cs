using SharpWM.Common;

namespace SharpWM.Core;

/// <summary>
/// Native window events the window manager reacts to.
/// </summary>
public enum WindowEventKind
{
    Shown,
    Hidden,
    Destroyed,
    Focused,
    MinimizeStart,
    MinimizeEnd,
    MoveSizeEnd,
}

/// <summary>
/// Glue between the container tree and the real windows: reacts to OS events,
/// executes commands and keeps the screen in sync with <see cref="WmState"/>
/// (tiling the active workspaces, hiding the inactive ones).
/// Not thread-safe: everything must run on the thread that owns the message loop.
/// </summary>
public sealed class WindowManager
{
    private readonly WmState _state;
    private readonly IWindowApi _api;
    private TilingEngine _tiling;
    private CommandDispatcher _dispatcher;
    private readonly Action<string> _log;
    private WindowRules _rules;

    // Windows sent by a rule to a hidden workspace: their first focus event must
    // not pull that workspace into view.
    private readonly HashSet<nint> _routedAway = [];

    // Windows hidden by the WM because they belong to an inactive workspace.
    private readonly HashSet<nint> _hiddenByUs = [];
    // Hide/show events we caused ourselves and must ignore when they come back.
    private readonly Dictionary<nint, int> _pendingHides = [];
    private readonly Dictionary<nint, int> _pendingShows = [];

    private nint _lastFocusedHandle;

    // Windows currently laid out as fullscreen (to restore floating ones on exit).
    private readonly HashSet<WindowContainer> _fullscreen = [];

    // Size differences below this (px) are rounding noise, not a user resize.
    private const int MouseResizeThreshold = 4;

    public WmState State => _state;

    /// <summary>Current layout engine (replaced on reload-config).</summary>
    public TilingEngine Tiling => _tiling;

    /// <summary>
    /// Executed by the "reload-config" command: reloads the configuration
    /// (set by the host, which owns the config file and the hotkeys).
    /// </summary>
    public Func<CommandResult>? ReloadConfig { get; set; }

    /// <summary>Raised when the "exit" command is executed.</summary>
    public event Action? ExitRequested;

    private readonly IProcessLauncher? _launcher;

    private WmSettings _settings;

    public WindowManager(WmState state, IWindowApi api, TilingEngine tiling, Action<string>? log = null,
        WindowRules? rules = null, IProcessLauncher? launcher = null, WmSettings? settings = null)
    {
        _settings   = settings ?? new WmSettings();
        _launcher   = launcher;
        _rules      = rules ?? WindowRules.Empty;
        _state      = state;
        _api        = api;
        _tiling     = tiling;
        _dispatcher = new CommandDispatcher(state, api, tiling);
        _log        = log ?? (_ => { });
    }

    // ── Startup ──────────────────────────────────────────────────

    /// <summary>
    /// Adopts the windows that already exist when the WM starts.
    /// </summary>
    public void ManageExisting(IEnumerable<nint> handles, nint foreground)
    {
        foreach (var handle in handles)
        {
            if (_state.FindWindow(handle) is not null) continue;
            var window = Inspect(handle, out var ruleWorkspace);
            if (window is null) continue;

            var bounds = _api.GetBounds(handle);
            var monitor = MonitorAt(bounds) ?? _state.FocusedMonitor;
            var ws = ruleWorkspace ?? monitor?.ActiveWorkspace;
            if (ws is null) continue;

            ws.AddChild(window);
            _log($"Managed: '{window.Title}' [{window.ProcessName}] <{window.ClassName}> → workspace {ws.Label}{(window.IsFloating ? " (floating)" : "")}");
        }

        var fg = _state.FindWindow(foreground) is { } f && _state.WorkspaceOf(f) is { IsActive: true }
            ? f
            : _state.AllWindows.FirstOrDefault(w => !w.IsMinimized && _state.WorkspaceOf(w) is { IsActive: true });
        _state.SetFocus(fg);
        _lastFocusedHandle = fg?.Handle ?? 0;
        Redraw();
    }

    // ── Events ───────────────────────────────────────────────────

    public void HandleEvent(WindowEventKind kind, nint handle)
    {
        switch (kind)
        {
            case WindowEventKind.Shown:         OnShown(handle); break;
            case WindowEventKind.Hidden:        OnHidden(handle); break;
            case WindowEventKind.Destroyed:     Unmanage(handle, "destroyed"); break;
            case WindowEventKind.Focused:       OnFocused(handle); break;
            case WindowEventKind.MinimizeStart: OnMinimize(handle, true); break;
            case WindowEventKind.MinimizeEnd:   OnMinimize(handle, false); break;
            case WindowEventKind.MoveSizeEnd:   OnMoveSizeEnd(handle); break;
        }
    }

    private void OnShown(nint handle)
    {
        if (Consume(_pendingShows, handle)) return;

        var existing = _state.FindWindow(handle);
        if (existing is not null)
        {
            // The application re-showed a window that lives on a hidden workspace
            // (e.g. restored from the tray): bring its workspace into view.
            var ws = _state.WorkspaceOf(existing);
            if (ws is not null && !ws.IsActive)
            {
                _hiddenByUs.Remove(handle);
                ActivateWorkspaceOf(existing);
                Redraw();
            }
            return;
        }

        TryManage(handle);
    }

    private void OnHidden(nint handle)
    {
        if (Consume(_pendingHides, handle)) return;
        if (_hiddenByUs.Contains(handle)) return;
        Unmanage(handle, "hidden");
    }

    private void OnFocused(nint handle)
    {
        var window = _state.FindWindow(handle) ?? TryManage(handle);
        if (window is null) return;

        if (_routedAway.Remove(handle) && _state.WorkspaceOf(window) is { IsActive: false })
        {
            // Focus stolen by a window a rule sent elsewhere: give it back.
            _lastFocusedHandle = 0;
            SyncFocus();
            return;
        }

        _lastFocusedHandle = handle;
        if (_state.FocusedWindow == window) return;

        _state.SetFocus(window);
        var ws = _state.WorkspaceOf(window);
        if (ws is not null && !ws.IsActive)
        {
            ActivateWorkspaceOf(window);
            Redraw();
        }
        else if (ws is not null && window.IsTiling && ws.Windows.Any(w => w.IsFullscreen && w != window))
        {
            Redraw(); // leaves fullscreen
        }
    }

    private void OnMinimize(nint handle, bool minimized)
    {
        var window = _state.FindWindow(handle);
        if (window is null || window.IsMinimized == minimized) return;

        window.IsMinimized = minimized;
        if (minimized)
        {
            window.IsFullscreen = false;
            // Hand focus to another window of the workspace instead of leaving it on the minimized one.
            if (_state.FocusedWindow == window && _state.WorkspaceOf(window) is { } ws)
            {
                var next = ws.Windows.FirstOrDefault(w => w != window && w.IsTiling)
                           ?? ws.Windows.FirstOrDefault(w => w != window && !w.IsMinimized);
                _state.SetFocus(next);
                if (next is null && ws.Parent is MonitorContainer m) _state.SetFocusedMonitor(m);
            }
        }
        if (!minimized)
            _state.SetFocus(window);
        Redraw();
    }

    private void OnMoveSizeEnd(nint handle)
    {
        var window = _state.FindWindow(handle);
        if (window is null) return;

        if (window.IsFullscreen)
        {
            // A fullscreen window dragged with the mouse goes back into the tiling layout
            // (and swaps with the window it is dropped on).
            window.IsFullscreen = false;
            window.IsFloating = false;
        }
        else if (window.IsFloating)
        {
            window.LastFloatingBounds = _api.GetBounds(handle);
            return;
        }

        // A tiled window was dragged or resized with the mouse:
        // - dropped on another tiled window of the same workspace → swap them;
        // - resized by its borders → turn the size change into new weights.
        // Then snap everything back into the layout.
        var ws = _state.WorkspaceOf(window);
        if (ws?.Parent is MonitorContainer monitor)
        {
            var bounds = _api.GetBounds(handle);
            var layout = _tiling.Calculate(ws, monitor.WorkingArea);
            int cx = bounds.X + bounds.Width / 2, cy = bounds.Y + bounds.Height / 2;
            var drop = layout.FirstOrDefault(l => l.Window != window && l.Rect.Contains(cx, cy));
            var self = layout.FirstOrDefault(l => l.Window == window);

            if (drop.Window is not null)
            {
                WmState.SwapWindows(window, drop.Window);
            }
            else if (self.Window is not null)
            {
                int dw = bounds.Width - self.Rect.Width;
                int dh = bounds.Height - self.Rect.Height;
                if (Math.Abs(dw) > MouseResizeThreshold)
                    LayoutResizer.ResizeByPixels(_tiling, window, Direction.Horizontal, dw);
                if (Math.Abs(dh) > MouseResizeThreshold)
                    LayoutResizer.ResizeByPixels(_tiling, window, Direction.Vertical, dh);
            }
        }

        Redraw();
    }

    // ── Commands ─────────────────────────────────────────────────

    /// <summary>Parses and executes a command string (from a keybinding).</summary>
    public CommandResult ExecuteCommand(string commandText)
    {
        ICommand command;
        try
        {
            command = CommandParser.Parse(commandText);
        }
        catch (ArgumentException ex)
        {
            return CommandResult.Fail(ex.Message);
        }
        return Execute(command);
    }

    public CommandResult Execute(ICommand command)
    {
        switch (command)
        {
            case ExitCommand:
                ExitRequested?.Invoke();
                return CommandResult.Ok();
            case RedrawCommand:
                Redraw();
                return CommandResult.Ok();
            case ExecCommand exec:
                return Exec(exec);
            case ReloadConfigCommand:
                return ReloadConfig?.Invoke() ?? CommandResult.Fail("reload-config is not available");
        }

        var before = _state.FocusedWorkspace;
        var result = _dispatcher.Dispatch(command);
        if (result.Success)
        {
            Redraw();
            if (_state.FocusedWorkspace is { } after && after != before)
                _log($"Workspace {after.Label}");
        }
        return result;
    }

    /// <summary>
    /// Applies new layout settings and window rules (after a config reload),
    /// then redraws. Rules only affect windows opened from now on.
    /// </summary>
    public void Reconfigure(TilingEngine tiling, WindowRules rules, WmSettings? settings = null)
    {
        if (settings is not null) _settings = settings;
        _tiling     = tiling;
        _rules      = rules;
        _dispatcher = new CommandDispatcher(_state, _api, tiling);
        Redraw();
    }

    /// <summary>
    /// Called when the display configuration changed: reconciles the monitors
    /// with <paramref name="detected"/> and re-applies the layout.
    /// </summary>
    public void UpdateMonitors(IReadOnlyList<MonitorContainer> detected)
    {
        var result = MonitorSync.Apply(_state, detected);
        if (!result.HasChanges) return;

        foreach (var name in result.Added)   _log($"Monitor connected: {name}");
        foreach (var name in result.Removed) _log($"Monitor disconnected: {name} (its workspaces moved to the primary monitor)");
        foreach (var name in result.Updated) _log($"Monitor changed: {name}");

        _lastFocusedHandle = 0; // windows moved around: re-assert focus
        Redraw();
    }

    private CommandResult Exec(ExecCommand exec)
    {
        if (_launcher is null)
            return CommandResult.Fail("exec is not available");
        try
        {
            _launcher.Launch(exec.File, exec.Arguments);
            _log($"Started: {exec.File} {exec.Arguments}".TrimEnd());
            return CommandResult.Ok();
        }
        catch (Exception ex)
        {
            return CommandResult.Fail($"Cannot start '{exec.File}': {ex.Message}");
        }
    }

    // ── Layout ───────────────────────────────────────────────────

    /// <summary>
    /// Applies the state to the screen: shows and tiles the windows of the active
    /// workspaces, hides the ones of inactive workspaces, syncs the OS focus.
    /// </summary>
    public void Redraw()
    {
        foreach (var monitor in _state.AllMonitors)
        {
            // Hide first, then show: avoids briefly stacking two workspaces.
            foreach (var ws in monitor.Workspaces.Where(w => !w.IsActive))
                foreach (var window in ws.Windows)
                    HideWindow(window);

            var active = monitor.ActiveWorkspace;
            if (active is null) continue;

            foreach (var window in active.Windows)
                ShowWindow(window);

            // Focusing another tiled window of the workspace leaves fullscreen
            // (floating ones, e.g. dialogs, stay on top of it).
            var fullscreen = active.Windows.FirstOrDefault(w => w.IsFullscreen);
            var focused = _state.FocusedWindow;
            if (fullscreen is not null && focused is { IsTiling: true } && focused != fullscreen
                && _state.WorkspaceOf(focused) == active)
            {
                fullscreen.IsFullscreen = false;
                fullscreen = null;
            }

            foreach (var (window, rect) in _tiling.Calculate(active, monitor.WorkingArea))
                if (window != fullscreen)
                    _api.SetBounds(window.Handle, rect);

            if (fullscreen is not null)
            {
                _api.SetBounds(fullscreen.Handle, monitor.WorkingArea);
                _fullscreen.Add(fullscreen);
            }
        }

        // Floating windows that left fullscreen go back where they were.
        foreach (var window in _fullscreen.Where(w => !w.IsFullscreen).ToList())
        {
            _fullscreen.Remove(window);
            if (window.IsFloating && !window.LastFloatingBounds.IsEmpty && window.Parent is not null)
                _api.SetBounds(window.Handle, window.LastFloatingBounds);
        }

        SyncFocus();
    }

    /// <summary>Shows every window hidden by the WM. Call before exiting.</summary>
    public void RestoreAll()
    {
        foreach (var handle in _hiddenByUs.ToList())
            _api.Show(handle);
        _hiddenByUs.Clear();
    }

    private void SyncFocus()
    {
        var focused = _state.FocusedWindow;
        if (focused is null || focused.Handle == _lastFocusedHandle) return;
        // Focusing a minimized window would restore it.
        if (focused.IsMinimized) return;
        if (_state.WorkspaceOf(focused) is not { IsActive: true }) return;

        _lastFocusedHandle = focused.Handle;
        _api.Focus(focused.Handle);
    }

    private void HideWindow(WindowContainer window)
    {
        if (!_hiddenByUs.Add(window.Handle)) return;
        Increment(_pendingHides, window.Handle);
        // A hidden window loses the OS focus: it must be re-focused when shown again.
        if (_lastFocusedHandle == window.Handle) _lastFocusedHandle = 0;
        _api.Hide(window.Handle);
    }

    private void ShowWindow(WindowContainer window)
    {
        if (!_hiddenByUs.Remove(window.Handle)) return;
        Increment(_pendingShows, window.Handle);
        _api.Show(window.Handle);
    }

    // ── Tree helpers ─────────────────────────────────────────────

    private WindowContainer? TryManage(nint handle)
    {
        if (handle == 0 || _state.FindWindow(handle) is not null) return null;

        var window = Inspect(handle, out var ruleWorkspace);
        if (window is null) return null;

        var ws = ruleWorkspace ?? _state.FocusedMonitor?.ActiveWorkspace;
        if (ws is null) return null;

        // Insert next to the focused window (respecting its split, or splitting it
        // when auto-tiling is on), otherwise append.
        var focused = _state.FocusedWindow;
        var mode = ws.AutoTiling ?? _settings.AutoTiling;
        if (focused is { IsTiling: true, Parent: { } parent } && _state.WorkspaceOf(focused) == ws)
        {
            if (mode != AutoTilingMode.Off && window.IsTiling)
                AutoTiler.Insert(_tiling, ws, focused, window, mode, _settings.SplitRatio);
            else
                parent.InsertChild(parent.Children.IndexOf(focused) + 1, window);
        }
        else
        {
            ws.AddChild(window);
        }

        if (ws.IsActive)
        {
            _state.SetFocus(window);
        }
        else
        {
            // Sent to a hidden workspace by a rule: keep the current focus.
            ws.LastFocused = window;
            _routedAway.Add(handle);
            _lastFocusedHandle = 0; // the OS focused the new window: take focus back
        }

        _log($"Managed: '{window.Title}' [{window.ProcessName}] <{window.ClassName}> → workspace {ws.Label}{(window.IsFloating ? " (floating)" : "")}");
        Redraw();
        return window;
    }

    /// <summary>
    /// Classifies a window and applies the window rules. Returns null when the
    /// window must not be managed; <paramref name="workspace"/> is the workspace
    /// a rule assigned it to, if any.
    /// </summary>
    private WindowContainer? Inspect(nint handle, out WorkspaceContainer? workspace)
    {
        workspace = null;
        var kind = _api.Classify(handle);
        if (kind == WindowKind.Ignore) return null;

        var title   = _api.GetTitle(handle);
        var process = _api.GetProcessName(handle);
        var cls     = _api.GetClassName(handle);
        var outcome = _rules.Count > 0
            ? _rules.Evaluate(process, cls, title)
            : default;

        if (outcome.Kind is { } forced) kind = forced;
        if (kind == WindowKind.Ignore) return null;

        if (outcome.Workspace is { } name)
        {
            workspace = _state.GetWorkspace(name);
            if (workspace is null)
                _log($"Window rule: workspace '{name}' not found");
        }

        return new WindowContainer
        {
            Handle      = handle,
            Title       = title,
            ProcessName = process,
            ClassName   = cls,
            IsFloating  = kind == WindowKind.Float,
            IsMinimized = _api.IsMinimized(handle),
        };
    }

    private void Unmanage(nint handle, string reason)
    {
        _routedAway.Remove(handle);
        _pendingHides.Remove(handle);
        _pendingShows.Remove(handle);
        _hiddenByUs.Remove(handle);

        var window = _state.FindWindow(handle);
        if (window is null) return;

        var ws = _state.WorkspaceOf(window);
        bool wasFocused = _state.FocusedWindow == window;
        _fullscreen.Remove(window);
        _state.DetachWindow(window);
        _log($"Unmanaged ({reason}): '{window.Title}'");

        if (wasFocused)
        {
            var next = _state.FocusCandidate(ws);
            _state.SetFocus(next);
            if (_lastFocusedHandle == handle) _lastFocusedHandle = 0;
        }

        Redraw();
    }

    private void ActivateWorkspaceOf(WindowContainer window)
    {
        var ws = _state.WorkspaceOf(window);
        if (ws is null) return;
        _state.ActivateWorkspace(ws);
        _state.SetFocus(window);
    }

    private MonitorContainer? MonitorAt(Rect bounds)
    {
        int cx = bounds.X + bounds.Width / 2, cy = bounds.Y + bounds.Height / 2;
        return _state.AllMonitors.FirstOrDefault(m => m.Bounds.Contains(cx, cy));
    }


    private static void Increment(Dictionary<nint, int> map, nint handle) =>
        map[handle] = map.GetValueOrDefault(handle) + 1;

    private static bool Consume(Dictionary<nint, int> map, nint handle)
    {
        if (!map.TryGetValue(handle, out var n) || n <= 0) return false;
        if (n == 1) map.Remove(handle); else map[handle] = n - 1;
        return true;
    }
}
