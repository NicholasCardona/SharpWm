using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class WindowManagerTests
{
    private static readonly Rect Screen = new(0, 0, 1920, 1080);
    private static readonly Rect WorkArea = new(0, 0, 1920, 1040); // taskbar at the bottom

    private static (WindowManager wm, WmState state, FakeWindowApi api) Build(int monitors = 1)
    {
        var state = new WmState();
        var list = Enumerable.Range(0, monitors).Select(i => new MonitorContainer
        {
            DeviceName  = $"DISPLAY{i + 1}",
            Bounds      = Screen with { X = i * 1920 },
            WorkingArea = WorkArea with { X = i * 1920 },
            IsPrimary   = i == 0,
        }).ToList();

        WmStartup.Initialize(state, new WmConfig(), list);
        var api = new FakeWindowApi();
        var wm = new WindowManager(state, api, new TilingEngine(0, 0));
        return (wm, state, api);
    }

    // ── Startup ──────────────────────────────────────────────────

    [Fact]
    public void ManageExisting_AdoptsAndTilesManageableWindows()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1);
        api.AddWindow(2);
        api.AddWindow(3, WindowKind.Ignore);

        wm.ManageExisting([1, 2, 3], foreground: 2);

        Assert.Equal(2, state.AllWindows.Count());
        Assert.Equal(2, state.FocusedWindow!.Handle);
        Assert.Equal(new Rect(0, 0, 960, 1040), api.Bounds[1]);
        Assert.Equal(new Rect(960, 0, 960, 1040), api.Bounds[2]);
    }

    [Fact]
    public void ManageExisting_AssignsWindowsToTheMonitorTheyAreOn()
    {
        var (wm, state, api) = Build(monitors: 2);
        api.AddWindow(1, bounds: new Rect(100, 100, 400, 400));
        api.AddWindow(2, bounds: new Rect(2100, 100, 400, 400));

        wm.ManageExisting([1, 2], foreground: 1);

        Assert.Equal("DISPLAY1", state.MonitorOf(state.FindWindow(1)!)!.DeviceName);
        Assert.Equal("DISPLAY2", state.MonitorOf(state.FindWindow(2)!)!.DeviceName);
        Assert.Equal(1920, api.Bounds[2].X);
    }

    [Fact]
    public void Tiling_UsesWorkingAreaNotMonitorBounds()
    {
        var (wm, _, api) = Build();
        api.AddWindow(1);

        wm.ManageExisting([1], 1);

        Assert.Equal(WorkArea, api.Bounds[1]);
    }

    // ── Events ───────────────────────────────────────────────────

    [Fact]
    public void Shown_NewWindow_IsManagedFocusedAndTiled()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1);
        wm.ManageExisting([1], 1);

        api.AddWindow(2);
        wm.HandleEvent(WindowEventKind.Shown, 2);

        Assert.Equal(2, state.FocusedWindow!.Handle);
        Assert.Equal(960, api.Bounds[1].Width);
        Assert.Equal(960, api.Bounds[2].Width);
    }

    [Fact]
    public void Shown_IgnoredWindow_IsNotManaged()
    {
        var (wm, state, api) = Build();
        api.AddWindow(5, WindowKind.Ignore);

        wm.HandleEvent(WindowEventKind.Shown, 5);

        Assert.Empty(state.AllWindows);
    }

    [Fact]
    public void Shown_NewWindow_IsInsertedAfterFocusedWindow()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], foreground: 1);

        api.AddWindow(3);
        wm.HandleEvent(WindowEventKind.Shown, 3);

        var order = state.GetWorkspace("1")!.Windows.Select(w => w.Handle).ToList();
        Assert.Equal([1, 3, 2], order);
    }

    [Fact]
    public void Destroyed_RemovesWindowAndRetilesTheRest()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 2);

        wm.HandleEvent(WindowEventKind.Destroyed, 2);

        Assert.Null(state.FindWindow(2));
        Assert.Equal(1, state.FocusedWindow!.Handle);
        Assert.Equal(WorkArea, api.Bounds[1]);
    }

    [Fact]
    public void Minimized_WindowIsExcludedFromLayout_AndComesBackOnRestore()
    {
        var (wm, _, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 1);

        wm.HandleEvent(WindowEventKind.MinimizeStart, 2);
        Assert.Equal(WorkArea, api.Bounds[1]);

        wm.HandleEvent(WindowEventKind.MinimizeEnd, 2);
        Assert.Equal(960, api.Bounds[1].Width);
        Assert.Equal(960, api.Bounds[2].Width);
    }

    [Fact]
    public void Focused_UnmanagedWindow_GetsManaged()
    {
        var (wm, state, api) = Build();
        api.AddWindow(7);

        wm.HandleEvent(WindowEventKind.Focused, 7);

        Assert.Equal(7, state.FocusedWindow!.Handle);
    }

    [Fact]
    public void MoveSizeEnd_DroppedOnOtherWindow_SwapsThem()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 1);

        // User drags window 1 over the right half of the screen.
        api.Bounds[1] = new Rect(1200, 200, 500, 500);
        wm.HandleEvent(WindowEventKind.MoveSizeEnd, 1);

        var order = state.GetWorkspace("1")!.Windows.Select(w => w.Handle).ToList();
        Assert.Equal([2, 1], order);
        Assert.Equal(960, api.Bounds[1].X);
    }

    [Fact]
    public void MoveSizeEnd_DroppedNowhere_SnapsBack()
    {
        var (wm, _, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 1);

        // Moved (same size) but not dropped onto another window.
        api.Bounds[1] = new Rect(30, 40, 960, 1040);
        wm.HandleEvent(WindowEventKind.MoveSizeEnd, 1);

        Assert.Equal(new Rect(0, 0, 960, 1040), api.Bounds[1]);
    }

    // ── Workspaces ───────────────────────────────────────────────

    [Fact]
    public void FocusWorkspace_HidesOldWindows_AndShowsThemBack()
    {
        var (wm, _, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 1);

        wm.ExecuteCommand("focus --workspace 2");
        Assert.DoesNotContain(1, api.Visible);
        Assert.DoesNotContain(2, api.Visible);

        wm.ExecuteCommand("focus --workspace 1");
        Assert.Contains(1, api.Visible);
        Assert.Contains(2, api.Visible);
        Assert.Equal(1, api.Focused[^1]);
    }

    [Fact]
    public void HideEventsCausedByWm_DoNotUnmanageWindows()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1);
        wm.ManageExisting([1], 1);

        wm.ExecuteCommand("focus --workspace 2");
        wm.HandleEvent(WindowEventKind.Hidden, 1); // echo of our own ShowWindow(SW_HIDE)

        Assert.NotNull(state.FindWindow(1));
    }

    [Fact]
    public void HiddenByApplication_UnmanagesWindow()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 1);

        wm.HandleEvent(WindowEventKind.Hidden, 2); // e.g. app minimized to tray

        Assert.Null(state.FindWindow(2));
        Assert.Equal(WorkArea, api.Bounds[1]);
    }

    [Fact]
    public void ShowEventsCausedByWm_AreIgnored()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1);
        wm.ManageExisting([1], 1);
        wm.ExecuteCommand("focus --workspace 2");
        wm.ExecuteCommand("focus --workspace 1");

        wm.HandleEvent(WindowEventKind.Shown, 1);

        Assert.True(state.GetWorkspace("1")!.IsActive);
        Assert.Single(state.AllWindows);
    }

    [Fact]
    public void MoveToWorkspace_HidesWindow_AndFocusesNext()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 2);

        wm.ExecuteCommand("move --workspace 3");

        Assert.DoesNotContain(2, api.Visible);
        Assert.Equal(1, state.FocusedWindow!.Handle);
        Assert.Equal(1, api.Focused[^1]);
        Assert.Equal(WorkArea, api.Bounds[1]);
    }

    [Fact]
    public void FocusingWindowOnHiddenWorkspace_SwitchesToIt()
    {
        var (wm, state, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 2);
        wm.ExecuteCommand("move --workspace 2");

        wm.HandleEvent(WindowEventKind.Focused, 2);

        Assert.True(state.GetWorkspace("2")!.IsActive);
        Assert.Contains(2, api.Visible);
        Assert.DoesNotContain(1, api.Visible);
    }

    [Fact]
    public void RestoreAll_ShowsEveryHiddenWindow()
    {
        var (wm, _, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 1);
        wm.ExecuteCommand("move --workspace 2");
        wm.ExecuteCommand("focus --workspace 3");

        wm.RestoreAll();

        Assert.Contains(1, api.Visible);
        Assert.Contains(2, api.Visible);
    }

    // ── Commands ─────────────────────────────────────────────────

    [Fact]
    public void Close_SendsCloseToFocusedWindow()
    {
        var (wm, _, api) = Build();
        api.AddWindow(1);
        wm.ManageExisting([1], 1);

        wm.ExecuteCommand("close");

        Assert.Equal([1], api.Closed);
    }

    [Fact]
    public void FocusDirection_MovesOsFocus()
    {
        var (wm, _, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 1);

        wm.ExecuteCommand("focus --direction right");

        Assert.Equal(2, api.Focused[^1]);
    }

    [Fact]
    public void FocusDirection_CrossesMonitors()
    {
        var (wm, state, api) = Build(monitors: 2);
        api.AddWindow(1, bounds: new Rect(100, 100, 400, 400));
        api.AddWindow(2, bounds: new Rect(2100, 100, 400, 400));
        wm.ManageExisting([1, 2], 1);

        wm.ExecuteCommand("focus --direction right");

        Assert.Equal(2, state.FocusedWindow!.Handle);
    }

    [Fact]
    public void TilingDirectionToggle_ThenNewWindow_StacksVertically()
    {
        var (wm, _, api) = Build();
        api.AddWindow(1); api.AddWindow(2);
        wm.ManageExisting([1, 2], 2);

        wm.ExecuteCommand("tiling-direction toggle");
        api.AddWindow(3);
        wm.HandleEvent(WindowEventKind.Shown, 3);

        // [ 1 | 2 ]
        // [   | 3 ]
        Assert.Equal(new Rect(0, 0, 960, 1040), api.Bounds[1]);
        Assert.Equal(new Rect(960, 0, 960, 520), api.Bounds[2]);
        Assert.Equal(new Rect(960, 520, 960, 520), api.Bounds[3]);
    }

    [Fact]
    public void Exit_RaisesExitRequested()
    {
        var (wm, _, _) = Build();
        bool exited = false;
        wm.ExitRequested += () => exited = true;

        wm.ExecuteCommand("exit");

        Assert.True(exited);
    }

    [Fact]
    public void InvalidCommand_ReturnsFailure()
    {
        var (wm, _, _) = Build();

        Assert.False(wm.ExecuteCommand("dance --now").Success);
    }
}
