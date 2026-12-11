using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

/// <summary>"move --direction": restructure the layout first, then cross to the next monitor.</summary>
public class MoveDirectionTests
{
    private static (WindowManager wm, WmState state, FakeWindowApi api) Build(int windows)
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig(),
        [
            new MonitorContainer { DeviceName = "D1", Bounds = new Rect(0, 0, 1000, 800), IsPrimary = true },
            new MonitorContainer { DeviceName = "D2", Bounds = new Rect(0, -800, 1000, 800) }, // above, like a stacked setup
        ]);
        var api = new FakeWindowApi();
        var wm = new WindowManager(state, api, new TilingEngine(0, 0));
        var handles = Enumerable.Range(1, windows).Select(i => (nint)i).ToList();
        foreach (var h in handles) api.AddWindow(h, bounds: new Rect(10, 10, 100, 100));
        wm.ManageExisting(handles, handles[^1]);
        return (wm, state, api);
    }

    private static void Focus(WindowManager wm, nint handle) => wm.HandleEvent(WindowEventKind.Focused, handle);

    [Fact]
    public void SideBySide_MoveUp_StacksThem_ThenGoesToTheMonitorAbove()
    {
        var (wm, state, api) = Build(2);
        Assert.Equal(new Rect(500, 0, 500, 800), api.Bounds[2]);

        wm.ExecuteCommand("move --direction up");

        Assert.Equal(new Rect(0, 0, 1000, 400), api.Bounds[2]);   // on top, full width
        Assert.Equal(new Rect(0, 400, 1000, 400), api.Bounds[1]); // below
        Assert.Equal("D1", state.MonitorOf(state.FindWindow(2)!)!.DeviceName);

        wm.ExecuteCommand("move --direction up");

        Assert.Equal("D2", state.MonitorOf(state.FindWindow(2)!)!.DeviceName);
        Assert.Equal(new Rect(0, -800, 1000, 800), api.Bounds[2]);
        Assert.Equal(new Rect(0, 0, 1000, 800), api.Bounds[1]);
        Assert.Equal(2, state.FocusedWindow!.Handle);
    }

    [Fact]
    public void SideBySide_MoveDown_PutsTheWindowBelow()
    {
        var (wm, _, api) = Build(2);
        Focus(wm, 1);

        wm.ExecuteCommand("move --direction down");

        Assert.Equal(new Rect(0, 0, 1000, 400), api.Bounds[2]);
        Assert.Equal(new Rect(0, 400, 1000, 400), api.Bounds[1]);
    }

    [Fact]
    public void ThreeColumns_MoveMiddleUp_TakesTheWholeTop_OthersStaySideBySide()
    {
        var (wm, _, api) = Build(3);
        Focus(wm, 2);

        wm.ExecuteCommand("move --direction up");

        Assert.Equal(new Rect(0, 0, 1000, 400), api.Bounds[2]);
        Assert.Equal(new Rect(0, 400, 500, 400), api.Bounds[1]);
        Assert.Equal(new Rect(500, 400, 500, 400), api.Bounds[3]);
    }

    [Fact]
    public void Stacked_MoveRight_GoesBackSideBySide()
    {
        var (wm, _, api) = Build(2);
        wm.ExecuteCommand("move --direction up"); // 2 over 1

        wm.ExecuteCommand("move --direction right");

        Assert.Equal(new Rect(0, 0, 500, 800), api.Bounds[1]);
        Assert.Equal(new Rect(500, 0, 500, 800), api.Bounds[2]);
    }

    [Fact]
    public void SwapsWithTheNeighbourAlongTheSameAxis()
    {
        var (wm, _, api) = Build(2);

        wm.ExecuteCommand("move --direction left");

        Assert.Equal(new Rect(0, 0, 500, 800), api.Bounds[2]);
        Assert.Equal(new Rect(500, 0, 500, 800), api.Bounds[1]);
    }

    [Fact]
    public void LeavesASplit_Sideways()
    {
        // 1 | (2 / 3)
        var (wm, _, api) = Build(2);
        wm.ExecuteCommand("tiling-direction vertical");
        api.AddWindow(3, bounds: new Rect(10, 10, 100, 100));
        wm.HandleEvent(WindowEventKind.Shown, 3);
        Assert.Equal(new Rect(500, 400, 500, 400), api.Bounds[3]);

        wm.ExecuteCommand("move --direction left");

        // 1 | 3 | 2
        Assert.Equal(0, api.Bounds[1].X);
        Assert.Equal(800, api.Bounds[3].Height);
        Assert.True(api.Bounds[1].X < api.Bounds[3].X && api.Bounds[3].X < api.Bounds[2].X);
    }

    [Fact]
    public void InsideASplit_SwapsVertically()
    {
        var (wm, _, api) = Build(2);
        wm.ExecuteCommand("tiling-direction vertical");
        api.AddWindow(3, bounds: new Rect(10, 10, 100, 100));
        wm.HandleEvent(WindowEventKind.Shown, 3);

        wm.ExecuteCommand("move --direction up");

        Assert.Equal(new Rect(500, 0, 500, 400), api.Bounds[3]);
        Assert.Equal(new Rect(500, 400, 500, 400), api.Bounds[2]);
    }

    [Fact]
    public void AloneOnTheWorkspace_GoesToTheMonitorInThatDirection()
    {
        var (wm, state, _) = Build(1);

        wm.ExecuteCommand("move --direction up");

        Assert.Equal("D2", state.MonitorOf(state.FindWindow(1)!)!.DeviceName);
    }

    [Fact]
    public void NoMonitorThere_IsANoOp()
    {
        var (wm, state, api) = Build(1);
        var before = api.Bounds[1];

        Assert.True(wm.ExecuteCommand("move --direction down").Success);

        Assert.Equal("D1", state.MonitorOf(state.FindWindow(1)!)!.DeviceName);
        Assert.Equal(before, api.Bounds[1]);
    }

    [Fact]
    public void ThreeColumns_OneUp_ThenAnotherDown_GivesThreeRows()
    {
        var (wm, _, api) = Build(3);
        Focus(wm, 2);
        wm.ExecuteCommand("move --direction up"); // 2 on top, 1|3 below

        Focus(wm, 1);
        wm.ExecuteCommand("move --direction down");

        // 2 / 3 / 1: three full-width rows of equal height
        Assert.Equal(0, api.Bounds[2].Y);
        Assert.True(api.Bounds[2].Y < api.Bounds[3].Y && api.Bounds[3].Y < api.Bounds[1].Y);
        foreach (nint h in new nint[] { 1, 2, 3 })
        {
            Assert.Equal(1000, api.Bounds[h].Width);
            Assert.InRange(api.Bounds[h].Height, 266, 267);
        }
    }

    [Fact]
    public void ThreeRows_OneLeft_ThenAnotherRight_GivesThreeColumns()
    {
        var (wm, _, api) = Build(3);
        Focus(wm, 2); wm.ExecuteCommand("move --direction up");
        Focus(wm, 1); wm.ExecuteCommand("move --direction down"); // rows: 2 / 3 / 1
        Assert.Equal(1000, api.Bounds[3].Width);

        Focus(wm, 3);
        wm.ExecuteCommand("move --direction left");  // 3 takes the whole left side, 2 / 1 on the right
        Assert.Equal(800, api.Bounds[3].Height);

        Focus(wm, 1);
        wm.ExecuteCommand("move --direction right"); // 1 leaves the stack → three columns 3 | 2 | 1

        Assert.True(api.Bounds[3].X < api.Bounds[2].X && api.Bounds[2].X < api.Bounds[1].X);
        foreach (nint h in new nint[] { 1, 2, 3 })
        {
            Assert.Equal(800, api.Bounds[h].Height);
            Assert.InRange(api.Bounds[h].Width, 333, 334);
        }
    }
}
