using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class WorkspaceNavigationTests
{
    private static MonitorContainer Monitor(string name, int x, bool primary = false) =>
        new() { DeviceName = name, Bounds = new Rect(x, 0, 1000, 800), IsPrimary = primary };

    private static (WindowManager wm, WmState state, FakeWindowApi api) Build(WmConfig? config = null, params MonitorContainer[] monitors)
    {
        var state = new WmState();
        WmStartup.Initialize(state, config ?? new WmConfig(),
            monitors.Length > 0 ? monitors : [Monitor("D1", 0, primary: true)]);
        var api = new FakeWindowApi();
        return (new WindowManager(state, api, new TilingEngine(0, 0)), state, api);
    }

    private static string Focused(WmState s) => s.FocusedWorkspace!.Name;

    // ── Parser ───────────────────────────────────────────────────

    [Fact]
    public void Parse_MoveWorkspace() =>
        Assert.Equal(new MoveWorkspaceCommand(MoveDirection.Right), CommandParser.Parse("move-workspace --direction right"));

    // ── next / prev / recent ─────────────────────────────────────

    [Fact]
    public void FocusNext_CyclesInConfigOrder()
    {
        var (wm, state, _) = Build();

        wm.ExecuteCommand("focus --workspace next");
        Assert.Equal("2", Focused(state));

        wm.ExecuteCommand("focus --workspace 5");
        wm.ExecuteCommand("focus --workspace next");
        Assert.Equal("1", Focused(state));
    }

    [Fact]
    public void FocusPrev_WrapsAround()
    {
        var (wm, state, _) = Build();

        wm.ExecuteCommand("focus --workspace prev");

        Assert.Equal("5", Focused(state));
    }

    [Fact]
    public void FocusRecent_GoesBackAndForth()
    {
        var (wm, state, _) = Build();
        wm.ExecuteCommand("focus --workspace 3");

        wm.ExecuteCommand("focus --workspace recent");
        Assert.Equal("1", Focused(state));

        wm.ExecuteCommand("focus --workspace recent");
        Assert.Equal("3", Focused(state));
    }

    [Fact]
    public void FocusRecent_WithoutHistory_IsNoOp()
    {
        var (wm, state, _) = Build();

        Assert.True(wm.ExecuteCommand("focus --workspace recent").Success);
        Assert.Equal("1", Focused(state));
    }

    [Fact]
    public void MoveToNext_MovesWindow()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1);
        wm.ManageExisting([1], 1);

        wm.ExecuteCommand("move --workspace next");

        Assert.Equal("2", state.WorkspaceOf(state.FindWindow(1)!)!.Name);
    }

    [Fact]
    public void WorkspaceNamedNext_TakesPrecedence()
    {
        var config = new WmConfig { Workspaces = [new() { Name = "a" }, new() { Name = "b" }, new() { Name = "next" }] };
        var (wm, state, _) = Build(config);

        wm.ExecuteCommand("focus --workspace next");

        Assert.Equal("next", Focused(state));
    }

    // ── bind_to_monitor / display_name ───────────────────────────

    [Fact]
    public void BindToMonitor_PlacesWorkspacesOnTheirMonitor()
    {
        var config = new WmConfig
        {
            Workspaces =
            [
                new() { Name = "1" },
                new() { Name = "2", BindToMonitor = 1 },
                new() { Name = "3", BindToMonitor = 2 },
                new() { Name = "4", BindToMonitor = 2 },
            ]
        };
        var left = Monitor("LEFT", 0);
        var right = Monitor("RIGHT", 1000, primary: true);

        var (_, state, _) = Build(config, right, left);

        // Unbound workspaces go to the primary monitor (RIGHT).
        Assert.Equal(["2"], left.Workspaces.Select(w => w.Name));
        Assert.Equal(["1", "3", "4"], right.Workspaces.Select(w => w.Name));
        Assert.Equal("2", left.ActiveWorkspace!.Name);
        Assert.Equal("1", right.ActiveWorkspace!.Name);
    }

    [Fact]
    public void BindToMonitor_OutOfRange_IsIgnored()
    {
        var config = new WmConfig { Workspaces = [new() { Name = "1", BindToMonitor = 7 }, new() { Name = "2" }] };

        var (_, state, _) = Build(config);

        Assert.Equal(2, state.AllWorkspaces.Count());
    }

    [Fact]
    public void DisplayName_IsUsedInLabel()
    {
        var config = new WmConfig { Workspaces = [new() { Name = "1", DisplayName = "Web" }] };

        var (_, state, _) = Build(config);

        Assert.Equal("1 (Web)", state.GetWorkspace("1")!.Label);
    }

    [Fact]
    public void Load_ParsesBindToMonitor()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """
            workspaces:
              - name: "1"
                bind_to_monitor: 2
            """);

        Assert.Equal(2, ConfigLoader.Load(path).Workspaces[0].BindToMonitor);
    }

    // ── move-workspace ───────────────────────────────────────────

    [Fact]
    public void MoveWorkspace_MovesItWithWindowsToAdjacentMonitor()
    {
        var left = Monitor("LEFT", 0, primary: true);
        var right = Monitor("RIGHT", 1000);
        var (wm, state, api) = Build(null, left, right);
        api.AddWindow(1, bounds: new Rect(100, 100, 300, 300));
        wm.ManageExisting([1], 1);
        var ws = state.WorkspaceOf(state.FindWindow(1)!)!;

        var result = wm.ExecuteCommand("move-workspace --direction right");

        Assert.True(result.Success);
        Assert.Equal(right, ws.Parent);
        Assert.True(ws.IsActive);
        Assert.NotNull(left.ActiveWorkspace);
        Assert.NotEqual(ws, left.ActiveWorkspace);
        Assert.Equal(1000, api.Bounds[1].X);
        Assert.Equal(1, state.FocusedWindow!.Handle);
    }

    [Fact]
    public void MoveWorkspace_LastWorkspaceOnMonitor_Fails()
    {
        var left = Monitor("LEFT", 0, primary: true);
        var right = Monitor("RIGHT", 1000);
        var config = new WmConfig { Workspaces = [new() { Name = "1" }, new() { Name = "2" }] };
        var (wm, state, _) = Build(config, left, right);
        state.SetFocusedMonitor(right);

        Assert.False(wm.ExecuteCommand("move-workspace --direction left").Success);
    }

    // ── Empty workspaces follow the focused monitor ──────────────

    [Fact]
    public void FocusEmptyWorkspace_FromOtherMonitor_OpensItThere()
    {
        var (wm, state, _) = Build(null, Monitor("D1", 0, primary: true), Monitor("D2", 1000));
        // D1: 1 (active), 3, 4, 5 — D2: 2 (active)
        wm.ExecuteCommand("focus --workspace 2");
        Assert.Equal("D2", state.FocusedMonitor!.DeviceName);

        wm.ExecuteCommand("focus --workspace 3");

        var d2 = state.GetMonitor("D2")!;
        Assert.Equal("3", d2.ActiveWorkspace!.Name);
        Assert.Equal("1", state.GetMonitor("D1")!.ActiveWorkspace!.Name);
        Assert.Equal(d2, state.FocusedMonitor);
    }

    [Fact]
    public void FocusWorkspaceWithWindows_StaysOnItsMonitor()
    {
        var (wm, state, api) = Build(null, Monitor("D1", 0, primary: true), Monitor("D2", 1000));
        api.AddWindow(1, bounds: new Rect(100, 100, 300, 300));
        wm.ManageExisting([1], foreground: 1);
        wm.ExecuteCommand("move --workspace 3");
        wm.ExecuteCommand("focus --workspace 2");

        wm.ExecuteCommand("focus --workspace 3");

        Assert.Equal("3", state.GetMonitor("D1")!.ActiveWorkspace!.Name);
        Assert.Equal("2", state.GetMonitor("D2")!.ActiveWorkspace!.Name);
    }

    [Fact]
    public void FocusEmptyWorkspace_BoundToMonitor_StaysThere()
    {
        var config = new WmConfig
        {
            Workspaces =
            [
                new WorkspaceConfig { Name = "1", BindToMonitor = 1 },
                new WorkspaceConfig { Name = "2", BindToMonitor = 2 },
                new WorkspaceConfig { Name = "3", BindToMonitor = 1 },
            ],
        };
        var (wm, state, _) = Build(config, Monitor("D1", 0, primary: true), Monitor("D2", 1000));
        wm.ExecuteCommand("focus --workspace 2");

        wm.ExecuteCommand("focus --workspace 3");

        Assert.Equal("3", state.GetMonitor("D1")!.ActiveWorkspace!.Name);
        Assert.Equal("2", state.GetMonitor("D2")!.ActiveWorkspace!.Name);
    }

    [Fact]
    public void MoveWindowToEmptyWorkspace_PutsItOnTheFocusedMonitor()
    {
        var (wm, state, api) = Build(null, Monitor("D1", 0, primary: true), Monitor("D2", 1000));
        api.AddWindow(1, bounds: new Rect(1100, 100, 300, 300));
        wm.ManageExisting([1], foreground: 1);

        wm.ExecuteCommand("move --workspace 3");
        wm.ExecuteCommand("focus --workspace 3");

        Assert.Equal("3", state.GetMonitor("D2")!.ActiveWorkspace!.Name);
        Assert.Equal(1, state.FocusedWindow!.Handle);
    }
}
