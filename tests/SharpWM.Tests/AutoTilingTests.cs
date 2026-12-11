using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class AutoTilingTests
{
    private static readonly Rect Screen = new(0, 0, 1000, 800);

    private static (WindowManager wm, WmState state, FakeWindowApi api) Build(
        AutoTilingMode mode, double ratio = 0.5, WmConfig? config = null)
    {
        var state = new WmState();
        WmStartup.Initialize(state, config ?? new WmConfig(),
            [new MonitorContainer { DeviceName = "D1", Bounds = Screen, IsPrimary = true }]);
        var api = new FakeWindowApi();
        var wm = new WindowManager(state, api, new TilingEngine(0, 0),
            settings: new WmSettings { AutoTiling = mode, SplitRatio = ratio });
        return (wm, state, api);
    }

    private static void Open(WindowManager wm, FakeWindowApi api, nint handle)
    {
        api.AddWindow(handle);
        wm.HandleEvent(WindowEventKind.Shown, handle);
    }

    [Fact]
    public void Dwindle_AlternatesDirection_NewWindowRightThenBelow()
    {
        var (wm, _, api) = Build(AutoTilingMode.Dwindle);
        Open(wm, api, 1);
        Open(wm, api, 2);
        Open(wm, api, 3);
        Open(wm, api, 4);

        Assert.Equal(new Rect(0, 0, 500, 800), api.Bounds[1]);
        Assert.Equal(new Rect(500, 0, 500, 400), api.Bounds[2]);
        Assert.Equal(new Rect(500, 400, 250, 400), api.Bounds[3]);
        Assert.Equal(new Rect(750, 400, 250, 400), api.Bounds[4]);
    }

    [Fact]
    public void Spiral_TurnsClockwise()
    {
        var (wm, _, api) = Build(AutoTilingMode.Spiral);
        for (nint h = 1; h <= 5; h++) Open(wm, api, h);

        Assert.Equal(new Rect(0, 0, 500, 800), api.Bounds[1]);      // left
        Assert.Equal(new Rect(500, 0, 500, 400), api.Bounds[2]);    // top-right
        Assert.Equal(new Rect(750, 400, 250, 400), api.Bounds[3]);  // 3: bottom-right
        // 4 went left of 3, then 5 split 4 vertically and went above it
        Assert.Equal(new Rect(500, 600, 250, 200), api.Bounds[4]);
        Assert.Equal(new Rect(500, 400, 250, 200), api.Bounds[5]);
    }

    [Fact]
    public void GoldenRatio_FocusedKeeps618()
    {
        var (wm, _, api) = Build(AutoTilingMode.Spiral, 0.618);
        Open(wm, api, 1);
        Open(wm, api, 2);
        Open(wm, api, 3);

        Assert.Equal(618, api.Bounds[1].Width);
        Assert.Equal(382, api.Bounds[2].Width);
        // 2 was taller than wide → split vertically, 2 keeps 61.8% of the height
        Assert.Equal(494, api.Bounds[2].Height);
        Assert.Equal(306, api.Bounds[3].Height);
    }

    [Fact]
    public void ManualTilingDirection_IsRespected()
    {
        var (wm, state, api) = Build(AutoTilingMode.Dwindle);
        Open(wm, api, 1);
        Open(wm, api, 2);           // [1 | 2], 2 focused (500x800 → would split vertically)
        wm.ExecuteCommand("tiling-direction horizontal");  // same as parent: no-op
        wm.ExecuteCommand("tiling-direction vertical");    // explicit: wraps 2 in a vertical split
        wm.ExecuteCommand("tiling-direction horizontal");  // change mind: that split becomes horizontal
        Open(wm, api, 3);

        // Dwindle would split 2 (500x800) vertically; the explicit direction wins.
        Assert.Equal(800, api.Bounds[3].Height);
        var split = Assert.IsType<SplitContainer>(state.FindWindow(3)!.Parent);
        Assert.Equal(Direction.Horizontal, split.Direction);
    }

    [Fact]
    public void Off_KeepsPreviousBehaviour()
    {
        var (wm, _, api) = Build(AutoTilingMode.Off);
        for (nint h = 1; h <= 3; h++) Open(wm, api, h);

        Assert.All(new nint[] { 1, 2, 3 }, h => Assert.Equal(800, api.Bounds[h].Height));
    }

    [Fact]
    public void WorkspaceOverride_WinsOverGlobal()
    {
        var config = new WmConfig { Workspaces = [new() { Name = "1", AutoTiling = "off" }, new() { Name = "2" }] };
        var (wm, _, api) = Build(AutoTilingMode.Spiral, config: config);
        for (nint h = 1; h <= 3; h++) Open(wm, api, h);

        Assert.All(new nint[] { 1, 2, 3 }, h => Assert.Equal(800, api.Bounds[h].Height));
    }

    [Fact]
    public void FloatingWindows_AreNotSplit()
    {
        var (wm, _, api) = Build(AutoTilingMode.Spiral);
        Open(wm, api, 1);
        api.AddWindow(2, WindowKind.Float, new Rect(10, 10, 100, 100));
        wm.HandleEvent(WindowEventKind.Shown, 2);

        Assert.Equal(Screen, api.Bounds[1]);
    }

    // ── Config ───────────────────────────────────────────────────

    [Fact]
    public void Settings_FromYaml()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """
            general:
              auto_tiling: spiral
              split_ratio: 0.618
            workspaces:
              - name: "1"
                auto_tiling: dwindle
            """);
        var config = ConfigLoader.Load(path);

        var settings = WmSettings.From(config);

        Assert.Equal(AutoTilingMode.Spiral, settings.AutoTiling);
        Assert.Equal(0.618, settings.SplitRatio);
        Assert.Equal("dwindle", config.Workspaces[0].AutoTiling);
    }

    [Theory]
    [InlineData("zigzag", 0.5)]
    [InlineData("spiral", 0.95)]
    public void Settings_Invalid_Throws(string mode, double ratio) =>
        Assert.Throws<ConfigException>(() => WmSettings.From(new WmConfig
        {
            General = new GeneralConfig { AutoTiling = mode, SplitRatio = ratio }
        }));

    [Fact]
    public void DefaultConfig_EachNewWindowTakesHalfOfTheRemainingSpace()
    {
        var path = Path.Combine(Path.GetTempPath(), "sharpwm-tests", Guid.NewGuid().ToString("N"), "config.yaml");
        var config = ConfigLoader.LoadOrCreate(path, _ => { });
        var settings = WmSettings.From(config);
        Assert.Equal(AutoTilingMode.Spiral, settings.AutoTiling);

        var (wm, _, api) = Build(settings.AutoTiling, settings.SplitRatio);
        Open(wm, api, 1);
        Open(wm, api, 2);
        Open(wm, api, 3);

        Assert.Equal(new Rect(0, 0, 500, 800), api.Bounds[1]);   // half of the screen
        Assert.Equal(new Rect(500, 0, 500, 400), api.Bounds[2]); // half of the rest, turned vertical
        Assert.Equal(new Rect(500, 400, 500, 400), api.Bounds[3]);
    }
}
