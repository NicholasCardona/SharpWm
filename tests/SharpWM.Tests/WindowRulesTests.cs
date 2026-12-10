using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class WindowRulesTests
{
    private static WindowRules Rules(params WindowRuleConfig[] rules) => WindowRules.From(rules);

    // ── Compilation / validation ─────────────────────────────────

    [Fact]
    public void From_Throws_WhenNoMatcher() =>
        Assert.Throws<ConfigException>(() => Rules(new WindowRuleConfig { Action = "float" }));

    [Fact]
    public void From_Throws_WhenNoEffect() =>
        Assert.Throws<ConfigException>(() => Rules(new WindowRuleConfig { MatchProcess = "x" }));

    [Fact]
    public void From_Throws_OnInvalidAction() =>
        Assert.Throws<ConfigException>(() => Rules(new WindowRuleConfig { MatchProcess = "x", Action = "explode" }));

    [Fact]
    public void From_Throws_OnInvalidRegex() =>
        Assert.Throws<ConfigException>(() => Rules(new WindowRuleConfig { MatchTitle = "(", Action = "float" }));

    // ── Evaluation ───────────────────────────────────────────────

    [Fact]
    public void Evaluate_MatchesCaseInsensitiveRegex()
    {
        var rules = Rules(new WindowRuleConfig { MatchProcess = "^spotify$", Action = "float" });

        Assert.Equal(WindowKind.Float, rules.Evaluate("Spotify", "Chrome_WidgetWin_0", "Spotify Premium").Kind);
        Assert.Null(rules.Evaluate("SpotifyHelper", "x", "y").Kind);
    }

    [Fact]
    public void Evaluate_AllSpecifiedFieldsMustMatch()
    {
        var rules = Rules(new WindowRuleConfig { MatchProcess = "explorer", MatchClass = "CabinetWClass", Action = "float" });

        Assert.Equal(WindowKind.Float, rules.Evaluate("explorer", "CabinetWClass", "Docs").Kind);
        Assert.Null(rules.Evaluate("explorer", "Shell_TrayWnd", "").Kind);
    }

    [Fact]
    public void Evaluate_FirstRuleWinsPerProperty()
    {
        var rules = Rules(
            new WindowRuleConfig { MatchProcess = "code", Workspace = "2" },
            new WindowRuleConfig { MatchProcess = "code", Action = "float", Workspace = "3" });

        var outcome = rules.Evaluate("Code", "c", "t");

        Assert.Equal("2", outcome.Workspace);
        Assert.Equal(WindowKind.Float, outcome.Kind);
    }

    [Fact]
    public void Load_ParsesWindowRulesFromYaml()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """
            window_rules:
              - match_process: "^Spotify$"
                workspace: "5"
              - match_title: "Picture in picture"
                action: float
            """);

        var config = ConfigLoader.Load(path);

        Assert.Equal(2, config.WindowRules.Count);
        Assert.Equal("^Spotify$", config.WindowRules[0].MatchProcess);
        Assert.Equal("5", config.WindowRules[0].Workspace);
        Assert.Equal("float", config.WindowRules[1].Action);
        Assert.Equal(2, WindowRules.From(config.WindowRules).Count);
    }

    // ── Integration with WindowManager ───────────────────────────

    private static (WindowManager wm, WmState state, FakeWindowApi api) Build(params WindowRuleConfig[] rules)
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig(),
            [new MonitorContainer { DeviceName = "D1", Bounds = new Rect(0, 0, 1920, 1080), IsPrimary = true }]);
        var api = new FakeWindowApi();
        return (new WindowManager(state, api, new TilingEngine(0, 0), rules: WindowRules.From(rules)), state, api);
    }

    [Fact]
    public void Rule_Ignore_PreventsManagement()
    {
        var (wm, state, api) = Build(new WindowRuleConfig { MatchProcess = "overlay", Action = "ignore" });
        api.AddWindow(1); api.Processes[1] = "overlay";

        wm.HandleEvent(WindowEventKind.Shown, 1);

        Assert.Empty(state.AllWindows);
    }

    [Fact]
    public void Rule_Float_IsNotTiled()
    {
        var (wm, state, api) = Build(new WindowRuleConfig { MatchTitle = "calc", Action = "float" });
        api.AddWindow(1); api.Titles[1] = "Calculator";
        var original = api.Bounds[1];

        wm.HandleEvent(WindowEventKind.Shown, 1);

        Assert.True(state.FindWindow(1)!.IsFloating);
        Assert.Equal(original, api.Bounds[1]);
    }

    [Fact]
    public void Rule_Tile_ForcesTilingOfFloatingWindow()
    {
        var (wm, state, api) = Build(new WindowRuleConfig { MatchClass = "#32770", Action = "tile" });
        api.AddWindow(1, WindowKind.Float); api.Classes[1] = "#32770";

        wm.HandleEvent(WindowEventKind.Shown, 1);

        Assert.False(state.FindWindow(1)!.IsFloating);
    }

    [Fact]
    public void Rule_Workspace_SendsWindowToHiddenWorkspace_WithoutSwitching()
    {
        var (wm, state, api) = Build(new WindowRuleConfig { MatchProcess = "spotify", Workspace = "5" });
        api.AddWindow(1);
        wm.ManageExisting([1], 1);

        api.AddWindow(2); api.Processes[2] = "Spotify";
        wm.HandleEvent(WindowEventKind.Shown, 2);
        wm.HandleEvent(WindowEventKind.Focused, 2); // the OS focuses the new window

        Assert.Equal("5", state.WorkspaceOf(state.FindWindow(2)!)!.Name);
        Assert.True(state.GetWorkspace("1")!.IsActive);
        Assert.DoesNotContain(2, api.Visible);
        Assert.Equal(1, state.FocusedWindow!.Handle);
        Assert.Equal(1, api.Focused[^1]);
    }

    [Fact]
    public void Rule_Workspace_AppliesToExistingWindowsAtStartup()
    {
        var (wm, state, api) = Build(new WindowRuleConfig { MatchProcess = "spotify", Workspace = "3" });
        api.AddWindow(1); api.AddWindow(2); api.Processes[2] = "spotify";

        wm.ManageExisting([1, 2], foreground: 2);

        Assert.Equal("3", state.WorkspaceOf(state.FindWindow(2)!)!.Name);
        Assert.Equal(1, state.FocusedWindow!.Handle);
        Assert.DoesNotContain(2, api.Visible);
    }
}
