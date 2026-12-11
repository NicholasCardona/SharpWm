using System.Text.Json;
using System.Text.Json.Nodes;
using SharpWM.Common;

namespace SharpWM.Core.Ipc;

/// <summary>
/// Implements the GlazeWM IPC protocol on top of <see cref="WindowManager"/>, so
/// GlazeWM status bars (Zebar) work with SharpWM unchanged.
/// Not thread-safe: call every member on the WM thread.
/// </summary>
/// <remarks>
/// Client messages are plain text: <c>query &lt;what&gt;</c>, <c>command [--id &lt;id&gt;] &lt;cmd&gt;</c>,
/// <c>sub --events &lt;e1 e2 …|all&gt;</c>, <c>unsub --id &lt;id&gt;</c>. Every reply echoes the
/// original text in <c>clientMessage</c>; events carry the subscription id.
/// </remarks>
public sealed class GlazeIpc
{
    public const string Version = "3.9.1";

    private static readonly HashSet<string> KnownEvents =
    [
        "all", "application_exiting", "binding_modes_changed", "focus_changed", "focused_container_moved",
        "monitor_added", "monitor_updated", "monitor_removed", "tiling_direction_changed", "user_config_changed",
        "window_managed", "window_unmanaged", "workspace_activated", "workspace_deactivated", "workspace_updated",
        "pause_changed",
    ];

    private readonly WindowManager _wm;
    private readonly IWindowApi _api;
    private readonly Dictionary<IIpcClient, Dictionary<Guid, HashSet<string>>> _subscriptions = [];
    private Snapshot _last;

    public GlazeIpc(WindowManager wm, IWindowApi api)
    {
        _wm = wm;
        _api = api;
        _last = TakeSnapshot();
    }

    private WmState State => _wm.State;

    // ── Client messages ──────────────────────────────────────────

    /// <summary>Handles one client message and returns the JSON reply to send back.</summary>
    public string Handle(IIpcClient client, string message)
    {
        JsonNode? data;
        try
        {
            data = Dispatch(client, message.Trim());
        }
        catch (IpcException ex)
        {
            return Reply(message, null, ex.Message);
        }
        return Reply(message, data, null);
    }

    public void RemoveClient(IIpcClient client) => _subscriptions.Remove(client);

    public int SubscriptionCount => _subscriptions.Values.Sum(s => s.Count);

    private JsonNode? Dispatch(IIpcClient client, string message)
    {
        var words = message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) throw new IpcException("Empty message.");

        switch (words[0])
        {
            case "query":
                if (words.Length != 2) throw new IpcException("Usage: query <monitors|workspaces|windows|focused|...>");
                return Query(words[1]);

            case "command":
                return RunCommand(message["command".Length..].Trim());

            case "sub":
            {
                var events = OptionValues(words, "--events", "-e");
                if (events.Count == 0) throw new IpcException("Usage: sub --events <event...>");
                var unknown = events.FirstOrDefault(e => !KnownEvents.Contains(e));
                if (unknown is not null) throw new IpcException($"Unknown event '{unknown}'.");

                var id = Guid.NewGuid();
                if (!_subscriptions.TryGetValue(client, out var subs))
                    _subscriptions[client] = subs = [];
                subs[id] = [.. events];
                return new JsonObject { ["subscriptionId"] = id.ToString() };
            }

            case "unsub":
            {
                var ids = OptionValues(words, "--id", "-i");
                if (ids.Count != 1 || !Guid.TryParse(ids[0], out var id)
                    || !_subscriptions.TryGetValue(client, out var subs) || !subs.Remove(id))
                    throw new IpcException("No subscription with that id.");
                return null;
            }

            default:
                throw new IpcException($"Unknown message '{words[0]}'.");
        }
    }

    private static List<string> OptionValues(string[] words, string longName, string shortName)
    {
        int i = Array.FindIndex(words, w => w == longName || w == shortName);
        return i < 0 ? [] : words.Skip(i + 1).TakeWhile(w => !w.StartsWith('-')).ToList();
    }

    private JsonNode Query(string what)
    {
        switch (what)
        {
            case "monitors":
                return new JsonObject { ["monitors"] = new JsonArray([.. State.AllMonitors.Select(m => (JsonNode)MonitorJson(m))]) };
            case "workspaces":
                return new JsonObject { ["workspaces"] = new JsonArray([.. ListedWorkspaces().Select(w => (JsonNode)WorkspaceJson(w))]) };
            case "windows":
                return new JsonObject { ["windows"] = new JsonArray([.. State.AllWindows.Where(w => State.WorkspaceOf(w) is not null).Select(w => (JsonNode)WindowJson(w))]) };
            case "focused":
                return new JsonObject { ["focused"] = FocusedJson() };
            case "binding-modes":
                return new JsonObject { ["bindingModes"] = new JsonArray() };
            case "app-metadata":
                return new JsonObject { ["version"] = Version };
            case "paused":
                return new JsonObject { ["paused"] = false };
            case "tiling-direction":
            {
                var container = DirectionContainer();
                if (container is null) throw new IpcException("No focused workspace.");
                return new JsonObject
                {
                    ["tilingDirection"] = DirectionName(DirectionOf(container)),
                    ["directionContainer"] = ContainerJson(container),
                };
            }
            default:
                throw new IpcException($"Unknown query '{what}'.");
        }
    }

    private JsonNode RunCommand(string text)
    {
        // "command --id <container id> <cmd>": the subject must be the focused container
        // (SharpWM commands always act on the focused window).
        if (text.StartsWith("--id ", StringComparison.Ordinal) || text.StartsWith("-i ", StringComparison.Ordinal))
        {
            var parts = text.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) throw new IpcException("Usage: command --id <id> <command>");
            text = parts[2];
        }
        if (text.Length == 0) throw new IpcException("Usage: command <command>");

        var result = _wm.ExecuteCommand(text);
        if (!result.Success) throw new IpcException(result.Error ?? "Command failed.");

        Container? subject = (Container?)State.FocusedWindow ?? State.FocusedWorkspace;
        return new JsonObject { ["subjectContainerId"] = subject?.Id.ToString() };
    }

    private static string Reply(string clientMessage, JsonNode? data, string? error) =>
        new JsonObject
        {
            ["messageType"] = "client_response",
            ["clientMessage"] = clientMessage,
            ["data"] = data,
            ["error"] = error,
            ["success"] = error is null,
        }.ToJsonString();

    // ── Events ───────────────────────────────────────────────────

    /// <summary>
    /// Compares the state with the previous call and sends the matching events to
    /// subscribers. Call it after every batch of WM work.
    /// </summary>
    public void PublishChanges()
    {
        var now = TakeSnapshot();
        var before = _last;
        _last = now;
        if (_subscriptions.Count == 0) return;

        var events = new List<JsonObject>();

        foreach (var (id, name) in before.Monitors)
            if (!now.Monitors.ContainsKey(id))
                events.Add(Event("monitor_removed", ("removedId", id.ToString()), ("removedDeviceName", name)));
        foreach (var monitor in State.AllMonitors)
        {
            if (!before.Monitors.ContainsKey(monitor.Id))
                events.Add(Event("monitor_added", ("addedMonitor", MonitorJson(monitor))));
            else if (before.MonitorRects[monitor.Id] != now.MonitorRects[monitor.Id])
                events.Add(Event("monitor_updated", ("updatedMonitor", MonitorJson(monitor))));
        }

        foreach (var (id, handle) in before.Windows)
            if (!now.Windows.ContainsKey(id))
                events.Add(Event("window_unmanaged", ("unmanagedId", id.ToString()), ("unmanagedHandle", (long)handle)));
        foreach (var window in State.AllWindows)
            if (!before.Windows.ContainsKey(window.Id) && now.Windows.ContainsKey(window.Id))
                events.Add(Event("window_managed", ("managedWindow", WindowJson(window))));

        foreach (var (id, ws) in before.Workspaces)
            if (!now.Workspaces.ContainsKey(id))
                events.Add(Event("workspace_deactivated", ("deactivatedId", id.ToString()), ("deactivatedName", ws.Name)));
        foreach (var workspace in ListedWorkspaces())
        {
            if (!before.Workspaces.TryGetValue(workspace.Id, out var old))
                events.Add(Event("workspace_activated", ("activatedWorkspace", WorkspaceJson(workspace))));
            else if (old != now.Workspaces[workspace.Id])
                events.Add(Event("workspace_updated", ("updatedWorkspace", WorkspaceJson(workspace))));
        }

        if (before.Focus != now.Focus && FocusedJson() is { } focused)
            events.Add(Event("focus_changed", ("focusedContainer", focused)));

        if (before.TilingDirection != now.TilingDirection && now.TilingDirection is not null && DirectionContainer() is { } dc)
            events.Add(Event("tiling_direction_changed",
                ("newTilingDirection", DirectionName(DirectionOf(dc))), ("directionContainer", ContainerJson(dc))));

        foreach (var e in events) Broadcast(e);
    }

    /// <summary>Tells subscribers that the WM is shutting down.</summary>
    public void PublishExiting() => Broadcast(Event("application_exiting"));

    private void Broadcast(JsonObject eventData)
    {
        var type = (string)eventData["eventType"]!;
        foreach (var (client, subs) in _subscriptions)
        {
            foreach (var (id, events) in subs)
            {
                if (!events.Contains("all") && !events.Contains(type)) continue;
                client.Send(new JsonObject
                {
                    ["messageType"] = "event_subscription",
                    ["subscriptionId"] = id.ToString(),
                    ["data"] = eventData.DeepClone(),
                    ["error"] = null,
                    ["success"] = true,
                }.ToJsonString());
            }
        }
    }

    private static JsonObject Event(string type, params (string Key, JsonNode? Value)[] fields)
    {
        var e = new JsonObject { ["eventType"] = type };
        foreach (var (key, value) in fields) e[key] = value;
        return e;
    }

    private sealed record WorkspaceSnap(string Name, string? DisplayName, bool Displayed, bool Focused, Guid Monitor, string Children);

    private sealed record Snapshot(
        Dictionary<Guid, string> Monitors,
        Dictionary<Guid, Rect> MonitorRects,
        Dictionary<Guid, nint> Windows,
        Dictionary<Guid, WorkspaceSnap> Workspaces,
        string? Focus,
        string? TilingDirection);

    private Snapshot TakeSnapshot()
    {
        var focusedWs = State.FocusedWorkspace;
        var dc = DirectionContainer();
        return new Snapshot(
            State.AllMonitors.ToDictionary(m => m.Id, m => m.DeviceName),
            State.AllMonitors.ToDictionary(m => m.Id, m => m.WorkingArea),
            State.AllWindows.Where(w => State.WorkspaceOf(w) is not null).ToDictionary(w => w.Id, w => w.Handle),
            ListedWorkspaces().ToDictionary(w => w.Id, w => new WorkspaceSnap(
                w.Name, w.DisplayName, w.IsActive, w == focusedWs, w.Parent?.Id ?? Guid.Empty,
                string.Join(",", w.Descendants().Select(c => c.Id)))),
            FocusKey(),
            dc is null ? null : $"{dc.Id}:{DirectionName(DirectionOf(dc))}");
    }

    private string? FocusKey()
    {
        if (State.FocusedWindow is { } w) return $"{w.Id}:{w.Title}";
        return State.FocusedWorkspace?.Id.ToString();
    }

    // ── JSON shapes (as GlazeWM 3 sends them) ────────────────────

    /// <summary>
    /// Workspaces as GlazeWM shows them: a workspace exists only while it is
    /// displayed, has windows, or is configured with keep_alive.
    /// </summary>
    private IEnumerable<WorkspaceContainer> ListedWorkspaces(MonitorContainer? monitor = null) =>
        (monitor?.Workspaces ?? State.AllWorkspaces)
            .Where(w => w.IsActive || w.KeepAlive || w.Windows.Any())
            .OrderBy(w => w.Order);

    private JsonObject? FocusedJson()
    {
        if (State.FocusedWindow is { } window && State.WorkspaceOf(window) is not null) return WindowJson(window);
        return State.FocusedWorkspace is { } ws ? WorkspaceJson(ws) : null;
    }

    private JsonObject ContainerJson(Container container) => container switch
    {
        MonitorContainer m => MonitorJson(m),
        WorkspaceContainer w => WorkspaceJson(w),
        SplitContainer s => SplitJson(s),
        WindowContainer w => WindowJson(w),
        _ => throw new ArgumentException("Unsupported container."),
    };

    private JsonObject MonitorJson(MonitorContainer monitor)
    {
        var bounds = monitor.Bounds;
        var work = monitor.WorkingArea;
        var workspaces = ListedWorkspaces(monitor).ToList();
        return new JsonObject
        {
            ["id"] = monitor.Id.ToString(),
            ["type"] = "monitor",
            ["parentId"] = monitor.Parent?.Id.ToString(),
            ["childFocusOrder"] = Ids(workspaces.OrderByDescending(w => w.IsActive)),
            ["children"] = new JsonArray([.. workspaces.Select(w => (JsonNode)WorkspaceJson(w))]),
            ["hasFocus"] = monitor == State.FocusedMonitor,
            ["dpi"] = 96,
            ["scaleFactor"] = 1.0,
            ["width"] = bounds.Width,
            ["height"] = bounds.Height,
            ["x"] = bounds.X,
            ["y"] = bounds.Y,
            ["handle"] = 0,
            ["deviceName"] = monitor.DeviceName,
            ["devicePath"] = null,
            ["hardwareId"] = null,
            ["workingRect"] = RectJson(work),
        };
    }

    private JsonObject WorkspaceJson(WorkspaceContainer workspace)
    {
        var rect = RectOf(workspace);
        return new JsonObject
        {
            ["id"] = workspace.Id.ToString(),
            ["type"] = "workspace",
            ["parentId"] = workspace.Parent?.Id.ToString(),
            ["childFocusOrder"] = ChildFocusOrder(workspace, workspace.LastFocused),
            ["children"] = Children(workspace),
            ["hasFocus"] = workspace == State.FocusedWorkspace,
            ["isDisplayed"] = workspace.IsActive,
            ["name"] = workspace.Name,
            ["displayName"] = workspace.DisplayName,
            ["tilingDirection"] = DirectionName(workspace.TilingDirection),
            ["width"] = rect.Width,
            ["height"] = rect.Height,
            ["x"] = rect.X,
            ["y"] = rect.Y,
        };
    }

    private JsonObject SplitJson(SplitContainer split)
    {
        var rect = RectOf(split);
        return new JsonObject
        {
            ["id"] = split.Id.ToString(),
            ["type"] = "split",
            ["parentId"] = split.Parent?.Id.ToString(),
            ["childFocusOrder"] = ChildFocusOrder(split, State.WorkspaceOf(split)?.LastFocused),
            ["children"] = Children(split),
            ["hasFocus"] = false,
            ["tilingDirection"] = DirectionName(split.Direction),
            ["tilingSize"] = TilingSize(split),
            ["width"] = rect.Width,
            ["height"] = rect.Height,
            ["x"] = rect.X,
            ["y"] = rect.Y,
        };
    }

    private JsonObject WindowJson(WindowContainer window)
    {
        var rect = RectOf(window);
        var workspace = State.WorkspaceOf(window);
        JsonObject windowState = window switch
        {
            { IsMinimized: true } => new JsonObject { ["type"] = "minimized" },
            { IsFullscreen: true } => new JsonObject { ["type"] = "fullscreen", ["maximized"] = false, ["shownOnTop"] = false },
            { IsFloating: true } => new JsonObject { ["type"] = "floating", ["centered"] = false, ["shownOnTop"] = false },
            _ => new JsonObject { ["type"] = "tiling" },
        };
        var floating = window.LastFloatingBounds.IsEmpty ? rect : window.LastFloatingBounds;

        string className;
        try
        {
            className = _api.GetClassName(window.Handle);
            // Titles change (browser tabs, editors): report the current one.
            var title = _api.GetTitle(window.Handle);
            if (!string.IsNullOrEmpty(title)) window.Title = title;
        }
        catch (Exception) { className = string.Empty; }

        return new JsonObject
        {
            ["id"] = window.Id.ToString(),
            ["type"] = "window",
            ["parentId"] = window.Parent?.Id.ToString(),
            ["hasFocus"] = window == State.FocusedWindow,
            ["floatingPlacement"] = RectJson(floating),
            ["borderDelta"] = new JsonObject { ["left"] = 0, ["top"] = 0, ["right"] = 0, ["bottom"] = 0 },
            ["handle"] = (long)window.Handle,
            ["tilingSize"] = window.IsTiling ? TilingSize(window) : null,
            ["state"] = windowState,
            ["prevState"] = null,
            ["displayState"] = workspace?.IsActive == true && !window.IsMinimized ? "shown" : "hidden",
            ["title"] = window.Title,
            ["processName"] = window.ProcessName,
            ["className"] = className,
            ["width"] = rect.Width,
            ["height"] = rect.Height,
            ["x"] = rect.X,
            ["y"] = rect.Y,
        };
    }

    private JsonArray Children(Container container) =>
        new([.. container.Children.Select(c => (JsonNode)ContainerJson(c))]);

    private static JsonArray ChildFocusOrder(Container container, WindowContainer? lastFocused)
    {
        // The child that holds the last focused window comes first.
        var first = container.Children.FirstOrDefault(c => c == lastFocused || (lastFocused is not null && IsAncestor(c, lastFocused)));
        var ordered = first is null ? container.Children : container.Children.OrderByDescending(c => c == first).ToList();
        return Ids(ordered);
    }

    private static bool IsAncestor(Container ancestor, Container node)
    {
        for (var p = node.Parent; p is not null; p = p.Parent)
            if (p == ancestor) return true;
        return false;
    }

    private static JsonArray Ids(IEnumerable<Container> containers) =>
        new([.. containers.Select(c => (JsonNode)JsonValue.Create(c.Id.ToString()))]);

    private static double TilingSize(Container container)
    {
        if (container.Parent is null) return 1.0;
        var siblings = TilingEngine.TilingChildren(container.Parent);
        double total = siblings.Sum(c => c.Weight);
        return total > 0 && siblings.Contains(container) ? container.Weight / total : 1.0;
    }

    private Rect RectOf(Container container)
    {
        var workspace = container as WorkspaceContainer ?? State.WorkspaceOf(container);
        var monitor = workspace?.Parent as MonitorContainer;
        if (workspace is null || monitor is null) return Rect.Empty;

        if (container is WindowContainer w)
        {
            if (w.IsFullscreen) return monitor.WorkingArea;
            if (!w.IsTiling)
                return w.LastFloatingBounds.IsEmpty ? SafeBounds(w.Handle) : w.LastFloatingBounds;
        }
        return _wm.Tiling.CalculateContainers(workspace, monitor.WorkingArea).TryGetValue(container, out var rect)
            ? rect
            : monitor.WorkingArea;
    }

    private Rect SafeBounds(nint handle)
    {
        try { return _api.GetBounds(handle); }
        catch (Exception) { return Rect.Empty; }
    }

    private static JsonObject RectJson(Rect r) => new()
    {
        ["left"] = r.X,
        ["top"] = r.Y,
        ["right"] = r.Right,
        ["bottom"] = r.Bottom,
    };

    /// <summary>Container whose direction new windows follow: the focused window's parent, or the focused workspace.</summary>
    private Container? DirectionContainer() =>
        State.FocusedWindow is { Parent: SplitContainer or WorkspaceContainer } w && State.WorkspaceOf(w) is not null
            ? w.Parent
            : State.FocusedWorkspace;

    private static Direction DirectionOf(Container container) => container switch
    {
        SplitContainer s => s.Direction,
        WorkspaceContainer w => w.TilingDirection,
        _ => Direction.Horizontal,
    };

    private static string DirectionName(Direction direction) =>
        direction == Direction.Vertical ? "vertical" : "horizontal";

    private sealed class IpcException(string message) : Exception(message);
}
