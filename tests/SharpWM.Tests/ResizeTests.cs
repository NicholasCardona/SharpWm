using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class ResizeTests
{
    private static readonly Rect Area = new(0, 0, 1000, 800);

    private static (WindowManager wm, WmState state, FakeWindowApi api) Build(int windows)
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig(),
            [new MonitorContainer { DeviceName = "D1", Bounds = Area, IsPrimary = true }]);
        var api = new FakeWindowApi();
        var wm = new WindowManager(state, api, new TilingEngine(0, 0));
        var handles = Enumerable.Range(1, windows).Select(i => (nint)i).ToList();
        foreach (var h in handles) api.AddWindow(h);
        wm.ManageExisting(handles, handles[0]);
        return (wm, state, api);
    }

    // ── Parser ───────────────────────────────────────────────────

    [Theory]
    [InlineData("resize --width +5%", Direction.Horizontal, 5, false)]
    [InlineData("resize --height -10%", Direction.Vertical, -10, false)]
    [InlineData("resize --width +50px", Direction.Horizontal, 50, true)]
    [InlineData("resize --width 2.5", Direction.Horizontal, 2.5, false)]
    public void Parse_Resize(string raw, Direction axis, double amount, bool px) =>
        Assert.Equal(new ResizeCommand(axis, amount, px), CommandParser.Parse(raw));

    [Theory]
    [InlineData("resize --depth +5%")]
    [InlineData("resize --width abc")]
    [InlineData("resize --width 0%")]
    public void Parse_Resize_Invalid(string raw) =>
        Assert.Throws<ArgumentException>(() => CommandParser.Parse(raw));

    // ── Tiling engine weights ────────────────────────────────────

    [Fact]
    public void TilingEngine_RespectsWeights()
    {
        var ws = new WorkspaceContainer { Name = "1" };
        ws.AddChild(new WindowContainer { Handle = 1 });
        ws.AddChild(new WindowContainer { Handle = 2 });
        ws.Children[0].Weight = 3;
        ws.Children[1].Weight = 1;

        var layout = new TilingEngine(0, 0).Calculate(ws, Area);

        Assert.Equal(750, layout[0].Rect.Width);
        Assert.Equal(250, layout[1].Rect.Width);
        Assert.Equal(1000, layout[1].Rect.Right);
    }

    // ── Resize command ───────────────────────────────────────────

    [Fact]
    public void Resize_Width_GrowsFocusedAndShrinksNeighbour()
    {
        var (wm, _, api) = Build(2);

        wm.ExecuteCommand("resize --width +10%");

        Assert.Equal(600, api.Bounds[1].Width);
        Assert.Equal(400, api.Bounds[2].Width);
        Assert.Equal(600, api.Bounds[2].X);
    }

    [Fact]
    public void Resize_Pixels()
    {
        var (wm, _, api) = Build(2);

        wm.ExecuteCommand("resize --width -100px");

        Assert.Equal(400, api.Bounds[1].Width);
    }

    [Fact]
    public void Resize_IsClampedToMinimumSize()
    {
        var (wm, _, api) = Build(2);

        wm.ExecuteCommand("resize --width +500%");

        Assert.Equal(950, api.Bounds[1].Width);
        Assert.Equal(50, api.Bounds[2].Width);
    }

    [Fact]
    public void Resize_Height_WithoutVerticalSiblings_IsNoOp()
    {
        var (wm, _, api) = Build(2);

        wm.ExecuteCommand("resize --height +10%");

        Assert.Equal(800, api.Bounds[1].Height);
        Assert.Equal(500, api.Bounds[1].Width);
    }

    [Fact]
    public void Resize_Height_InNestedSplit()
    {
        // [ 1 | 2 ]
        // [   | 3 ]
        var (wm, _, api) = Build(2);
        wm.ExecuteCommand("focus --direction right");
        wm.ExecuteCommand("tiling-direction vertical");
        api.AddWindow(3);
        wm.HandleEvent(WindowEventKind.Shown, 3);

        wm.ExecuteCommand("resize --height +10%"); // window 3 is focused

        Assert.Equal(480, api.Bounds[3].Height);
        Assert.Equal(320, api.Bounds[2].Height);
        Assert.Equal(500, api.Bounds[1].Width);
    }

    [Fact]
    public void Resize_Width_InVerticalSplit_ResizesWholeColumn()
    {
        var (wm, _, api) = Build(2);
        wm.ExecuteCommand("focus --direction right");
        wm.ExecuteCommand("tiling-direction vertical");
        api.AddWindow(3);
        wm.HandleEvent(WindowEventKind.Shown, 3);

        wm.ExecuteCommand("resize --width +10%");

        Assert.Equal(400, api.Bounds[1].Width);
        Assert.Equal(600, api.Bounds[2].Width);
        Assert.Equal(600, api.Bounds[3].Width);
    }

    [Fact]
    public void NewWindow_AfterResize_GetsAverageShare()
    {
        var (wm, _, api) = Build(2);
        wm.ExecuteCommand("resize --width +20%"); // 700 / 300

        api.AddWindow(3);
        wm.HandleEvent(WindowEventKind.Shown, 3);

        // Weights 1.4, 0.6 and the new one gets the average (1.0): 1.4/3, 1/3, 0.6/3
        Assert.Equal(467, api.Bounds[1].Width);
        Assert.Equal(333, api.Bounds[3].Width);
        Assert.Equal(200, api.Bounds[2].Width);
    }

    [Fact]
    public void Swap_KeepsSlotSizes()
    {
        var (wm, _, api) = Build(2);
        wm.ExecuteCommand("resize --width +20%"); // window 1: 700

        wm.ExecuteCommand("move --direction right");

        Assert.Equal(700, api.Bounds[2].Width);
        Assert.Equal(300, api.Bounds[1].Width);
        Assert.Equal(700, api.Bounds[1].X);
    }

    [Fact]
    public void Balance_ResetsSizes()
    {
        var (wm, _, api) = Build(2);
        wm.ExecuteCommand("resize --width +20%");

        wm.ExecuteCommand("balance");

        Assert.Equal(500, api.Bounds[1].Width);
    }

    [Fact]
    public void MouseResize_UpdatesWeights()
    {
        var (wm, _, api) = Build(2);

        // User drags the right border of window 1 from x=500 to x=650.
        api.Bounds[1] = new Rect(0, 0, 650, 800);
        wm.HandleEvent(WindowEventKind.MoveSizeEnd, 1);

        Assert.Equal(650, api.Bounds[1].Width);
        Assert.Equal(350, api.Bounds[2].Width);
    }
}
