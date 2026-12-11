using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class FullscreenTests
{
    private static readonly Rect Work = new(0, 0, 1000, 760);

    private static (WindowManager wm, WmState state, FakeWindowApi api) Build(int windows)
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig(),
            [new MonitorContainer { DeviceName = "D1", Bounds = new Rect(0, 0, 1000, 800), WorkingArea = Work, IsPrimary = true }]);
        var api = new FakeWindowApi();
        var wm = new WindowManager(state, api, new TilingEngine(10, 10));
        var handles = Enumerable.Range(1, windows).Select(i => (nint)i).ToList();
        foreach (var h in handles) api.AddWindow(h);
        wm.ManageExisting(handles, handles[0]);
        return (wm, state, api);
    }

    [Fact]
    public void Parse_ToggleFullscreen() =>
        Assert.IsType<ToggleFullscreenCommand>(CommandParser.Parse("toggle-fullscreen"));

    [Fact]
    public void ToggleFullscreen_CoversWorkingArea_WithoutGaps_OthersKeepTheirSlot()
    {
        var (wm, _, api) = Build(2);
        var before = api.Bounds[2];

        wm.ExecuteCommand("toggle-fullscreen");

        Assert.Equal(Work, api.Bounds[1]);
        Assert.Equal(before, api.Bounds[2]);
    }

    [Fact]
    public void ToggleFullscreen_Twice_RestoresTiledSlot()
    {
        var (wm, _, api) = Build(2);
        var slot = api.Bounds[1];

        wm.ExecuteCommand("toggle-fullscreen");
        wm.ExecuteCommand("toggle-fullscreen");

        Assert.Equal(slot, api.Bounds[1]);
    }

    [Fact]
    public void FocusingAnotherWindow_LeavesFullscreen()
    {
        var (wm, state, api) = Build(2);
        wm.ExecuteCommand("toggle-fullscreen");

        wm.HandleEvent(WindowEventKind.Focused, 2); // user clicks window 2

        Assert.False(state.FindWindow(1)!.IsFullscreen);
        Assert.NotEqual(Work, api.Bounds[1]);
    }

    [Fact]
    public void FocusingFloatingDialog_KeepsFullscreen()
    {
        var (wm, state, api) = Build(1);
        wm.ExecuteCommand("toggle-fullscreen");

        api.AddWindow(9, WindowKind.Float, new Rect(300, 300, 200, 100));
        wm.HandleEvent(WindowEventKind.Shown, 9);
        wm.HandleEvent(WindowEventKind.Focused, 9);

        Assert.True(state.FindWindow(1)!.IsFullscreen);
        Assert.Equal(Work, api.Bounds[1]);
    }

    [Fact]
    public void OnlyOneFullscreenWindowPerWorkspace()
    {
        var (wm, state, _) = Build(2);
        state.FindWindow(1)!.IsFullscreen = true;
        state.SetFocus(state.FindWindow(2));

        wm.ExecuteCommand("toggle-fullscreen");

        Assert.False(state.FindWindow(1)!.IsFullscreen);
        Assert.True(state.FindWindow(2)!.IsFullscreen);
    }

    [Fact]
    public void FloatingWindow_ReturnsToItsBounds_AfterFullscreen()
    {
        var (wm, _, api) = Build(1);
        api.AddWindow(5, WindowKind.Float, new Rect(200, 200, 300, 200));
        wm.HandleEvent(WindowEventKind.Shown, 5);

        wm.ExecuteCommand("toggle-fullscreen");
        Assert.Equal(Work, api.Bounds[5]);

        wm.ExecuteCommand("toggle-fullscreen");
        Assert.Equal(new Rect(200, 200, 300, 200), api.Bounds[5]);
    }

    [Fact]
    public void Minimize_LeavesFullscreen()
    {
        var (wm, state, _) = Build(1);
        wm.ExecuteCommand("toggle-fullscreen");

        wm.HandleEvent(WindowEventKind.MinimizeStart, 1);

        Assert.False(state.FindWindow(1)!.IsFullscreen);
    }

    [Fact]
    public void ToggleMinimized_MinimizesAndFocusesAnotherWindow()
    {
        var (wm, state, api) = Build(2);

        Assert.True(wm.ExecuteCommand("toggle-minimized").Success);
        Assert.Contains((nint)1, api.Minimized);
        wm.HandleEvent(WindowEventKind.MinimizeStart, 1); // what Windows sends back

        Assert.Equal((nint)2, state.FocusedWindow!.Handle);
        Assert.Equal((nint)2, api.Focused.Last());
        Assert.Equal(new Rect(10, 10, 980, 740), api.Bounds[2]); // the other window takes the space
    }

    [Fact]
    public void ToggleFloating_OnFullscreen_GoesBackToTiling()
    {
        var (wm, state, api) = Build(2);
        var slot = api.Bounds[1];
        wm.ExecuteCommand("toggle-fullscreen");

        wm.ExecuteCommand("toggle-floating"); // Alt+T

        var w = state.FindWindow(1)!;
        Assert.False(w.IsFullscreen);
        Assert.False(w.IsFloating);
        Assert.Equal(slot, api.Bounds[1]);
    }

    [Fact]
    public void ToggleFloating_OnFloatingFullscreen_MakesItTiling()
    {
        var (wm, state, api) = Build(2);
        wm.ExecuteCommand("toggle-floating");
        wm.ExecuteCommand("toggle-fullscreen");

        wm.ExecuteCommand("toggle-floating");

        var w = state.FindWindow(1)!;
        Assert.False(w.IsFullscreen);
        Assert.False(w.IsFloating);
        Assert.Equal(new Rect(10, 10, 485, 740), api.Bounds[1]);
    }

    [Fact]
    public void Move_OnFullscreen_TilesAndMoves()
    {
        var (wm, state, api) = Build(2);
        wm.ExecuteCommand("toggle-fullscreen");

        wm.ExecuteCommand("move --direction right");

        Assert.False(state.FindWindow(1)!.IsFullscreen);
        Assert.Equal(new Rect(505, 10, 485, 740), api.Bounds[1]); // now on the right
        Assert.Equal(new Rect(10, 10, 485, 740), api.Bounds[2]);
    }

    [Fact]
    public void MouseDrag_OnFullscreen_GoesBackToTiling()
    {
        var (wm, state, api) = Build(2);
        wm.ExecuteCommand("toggle-fullscreen");

        api.Bounds[1] = new Rect(600, 100, 300, 300); // dragged onto window 2
        wm.HandleEvent(WindowEventKind.MoveSizeEnd, 1);

        Assert.False(state.FindWindow(1)!.IsFullscreen);
        Assert.Equal(new Rect(505, 10, 485, 740), api.Bounds[1]); // swapped with 2
    }
}
