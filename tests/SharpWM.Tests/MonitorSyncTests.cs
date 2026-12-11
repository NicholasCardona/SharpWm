using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class MonitorSyncTests
{
    private static MonitorContainer Mon(string name, int x, bool primary = false, int workHeight = 760) =>
        new()
        {
            DeviceName = name, IsPrimary = primary,
            Bounds = new Rect(x, 0, 1000, 800),
            WorkingArea = new Rect(x, 0, 1000, workHeight),
        };

    private static (WindowManager wm, WmState state, FakeWindowApi api) Build(params MonitorContainer[] monitors)
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig(), monitors);
        var api = new FakeWindowApi();
        return (new WindowManager(state, api, new TilingEngine(0, 0)), state, api);
    }

    [Fact]
    public void WorkingAreaChange_RetilesWindows()
    {
        var (wm, _, api) = Build(Mon("A", 0, primary: true));
        api.AddWindow(1);
        wm.ManageExisting([1], 1);
        Assert.Equal(760, api.Bounds[1].Height);

        // Taskbar made taller.
        wm.UpdateMonitors([Mon("A", 0, primary: true, workHeight: 700)]);

        Assert.Equal(700, api.Bounds[1].Height);
    }

    [Fact]
    public void MonitorRemoved_WorkspacesMoveToPrimary_WindowsHiddenThere()
    {
        var a = Mon("A", 0, primary: true);
        var b = Mon("B", 1000);
        var (wm, state, api) = Build(a, b);
        api.AddWindow(1, bounds: new Rect(100, 100, 300, 300));
        api.AddWindow(2, bounds: new Rect(1100, 100, 300, 300));
        wm.ManageExisting([1, 2], foreground: 2);
        var wsOfB = state.WorkspaceOf(state.FindWindow(2)!)!;

        wm.UpdateMonitors([Mon("A", 0, primary: true)]);

        Assert.Single(state.AllMonitors);
        Assert.Equal(a, wsOfB.Parent);
        Assert.False(wsOfB.IsActive);
        Assert.DoesNotContain(2, api.Visible);
        Assert.Contains(1, api.Visible);
        Assert.Equal(1, state.FocusedWindow!.Handle); // focus moved to a visible window
        Assert.Equal(5, state.AllWorkspaces.Count());
    }

    [Fact]
    public void MonitorAdded_GetsAnInactiveWorkspace()
    {
        var a = Mon("A", 0, primary: true);
        var (wm, state, api) = Build(a);
        api.AddWindow(1);
        wm.ManageExisting([1], 1);

        wm.UpdateMonitors([Mon("A", 0, primary: true), Mon("B", 1000)]);

        var b = state.GetMonitor("B")!;
        Assert.NotNull(b.ActiveWorkspace);
        Assert.Equal("2", b.ActiveWorkspace!.Name); // first empty inactive workspace
        Assert.Equal("1", a.ActiveWorkspace!.Name);
        Assert.Equal(5, state.AllWorkspaces.Count());
    }

    [Fact]
    public void MonitorAdded_WithoutSpareWorkspaces_CreatesOne()
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig { Workspaces = [new() { Name = "1" }] }, [Mon("A", 0, primary: true)]);
        var wm = new WindowManager(state, new FakeWindowApi(), new TilingEngine(0, 0));

        wm.UpdateMonitors([Mon("A", 0, primary: true), Mon("B", 1000)]);

        Assert.NotNull(state.GetMonitor("B")!.ActiveWorkspace);
        Assert.Equal(2, state.AllWorkspaces.Count());
    }

    [Fact]
    public void Unplug_ThenReplug_RoundTrip()
    {
        var (wm, state, api) = Build(Mon("A", 0, primary: true), Mon("B", 1000));
        api.AddWindow(1, bounds: new Rect(1100, 100, 300, 300));
        wm.ManageExisting([1], 1);

        wm.UpdateMonitors([Mon("A", 0, primary: true)]);
        wm.UpdateMonitors([Mon("A", 0, primary: true), Mon("B", 1000)]);

        Assert.Equal(2, state.AllMonitors.Count());
        Assert.All(state.AllMonitors, m => Assert.NotNull(m.ActiveWorkspace));
        Assert.Single(state.AllWindows);
    }

    [Fact]
    public void EmptyDetection_IsIgnored()
    {
        var (wm, state, _) = Build(Mon("A", 0, primary: true));

        wm.UpdateMonitors([]);

        Assert.Single(state.AllMonitors);
    }

    [Fact]
    public void PrimaryMonitorRemoved_OtherBecomesTarget()
    {
        var (wm, state, _) = Build(Mon("A", 0, primary: true), Mon("B", 1000));

        wm.UpdateMonitors([Mon("B", 0, primary: true)]);

        var b = state.GetMonitor("B")!;
        Assert.True(b.IsPrimary);
        Assert.Equal(0, b.Bounds.X);
        Assert.Equal(5, b.Workspaces.Count());
    }

    [Fact]
    public void Replug_WorkspacesGoBackToTheirMonitor()
    {
        var (wm, state, api) = Build(Mon("A", 0, primary: true), Mon("B", 1000));
        api.AddWindow(1, bounds: new Rect(100, 100, 300, 300));
        api.AddWindow(2, bounds: new Rect(1100, 100, 300, 300));
        wm.ManageExisting([1, 2], foreground: 1);
        Assert.Equal("2", state.GetMonitor("B")!.ActiveWorkspace!.Name);

        wm.UpdateMonitors([Mon("A", 0, primary: true)]);
        wm.UpdateMonitors([Mon("A", 0, primary: true), Mon("B", 1000)]);

        var a = state.GetMonitor("A")!;
        var b = state.GetMonitor("B")!;
        Assert.Equal("1", a.ActiveWorkspace!.Name);
        Assert.Equal("2", b.ActiveWorkspace!.Name);
        Assert.DoesNotContain(a.Workspaces, w => w.Name == "2");
        Assert.Contains(1, api.Visible);
        Assert.Contains(2, api.Visible);
        Assert.All(state.AllWorkspaces, w => Assert.Null(w.HomeMonitor));
    }

    [Fact]
    public void Replug_UnderAnotherName_SamePosition_GetsTheWorkspacesBack()
    {
        var (wm, state, api) = Build(Mon("A", 0, primary: true), Mon("B", 1000));
        api.AddWindow(2, bounds: new Rect(1100, 100, 300, 300));
        wm.ManageExisting([2], foreground: 2);

        wm.UpdateMonitors([Mon("A", 0, primary: true)]);
        wm.UpdateMonitors([Mon("A", 0, primary: true), Mon("C", 1000)]);

        Assert.Equal("2", state.GetMonitor("C")!.ActiveWorkspace!.Name);
        Assert.Equal("1", state.GetMonitor("A")!.ActiveWorkspace!.Name);
    }

    [Fact]
    public void Replug_WhileTheWorkspaceIsShownOnPrimary_PrimaryShowsAnotherOne()
    {
        var (wm, state, api) = Build(Mon("A", 0, primary: true), Mon("B", 1000));
        api.AddWindow(2, bounds: new Rect(1100, 100, 300, 300));
        wm.ManageExisting([2], foreground: 2);

        wm.UpdateMonitors([Mon("A", 0, primary: true)]);
        wm.ExecuteCommand("focus --workspace 2");
        wm.UpdateMonitors([Mon("A", 0, primary: true), Mon("B", 1000)]);

        Assert.Equal("2", state.GetMonitor("B")!.ActiveWorkspace!.Name);
        Assert.NotNull(state.GetMonitor("A")!.ActiveWorkspace);
        Assert.Single(state.AllMonitors.SelectMany(m => m.Workspaces), w => w.Name == "2");
    }
}
