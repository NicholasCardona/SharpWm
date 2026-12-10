using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class ReloadConfigTests
{
    private static WmConfig Config(params string[] names) =>
        new() { Workspaces = names.Select(n => new WorkspaceConfig { Name = n }).ToList() };

    private static (WindowManager wm, WmState state, FakeWindowApi api) Build(WmConfig config)
    {
        var state = new WmState();
        WmStartup.Initialize(state, config,
            [new MonitorContainer { DeviceName = "D1", Bounds = new Rect(0, 0, 1000, 800), IsPrimary = true }]);
        var api = new FakeWindowApi();
        return (new WindowManager(state, api, new TilingEngine(0, 0)), state, api);
    }

    [Fact]
    public void Parse_ReloadConfig() =>
        Assert.IsType<ReloadConfigCommand>(CommandParser.Parse("reload-config"));

    [Fact]
    public void ReloadCommand_InvokesHostCallback()
    {
        var (wm, _, _) = Build(Config("1"));
        int calls = 0;
        wm.ReloadConfig = () => { calls++; return CommandResult.Ok(); };

        Assert.True(wm.ExecuteCommand("reload-config").Success);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ReloadCommand_WithoutHost_Fails()
    {
        var (wm, _, _) = Build(Config("1"));

        Assert.False(wm.ExecuteCommand("reload-config").Success);
    }

    [Fact]
    public void Reconfigure_AppliesNewGapsImmediately()
    {
        var (wm, _, api) = Build(Config("1"));
        api.AddWindow(1);
        wm.ManageExisting([1], 1);
        Assert.Equal(new Rect(0, 0, 1000, 800), api.Bounds[1]);

        wm.Reconfigure(new TilingEngine(0, 20), WindowRules.Empty);

        Assert.Equal(new Rect(20, 20, 960, 760), api.Bounds[1]);
    }

    [Fact]
    public void Reconfigure_NewRulesApplyToNewWindows()
    {
        var (wm, state, api) = Build(Config("1"));
        wm.Reconfigure(new TilingEngine(0, 0),
            WindowRules.From([new WindowRuleConfig { MatchProcess = "calc", Action = "float" }]));

        api.AddWindow(1); api.Processes[1] = "calc";
        wm.HandleEvent(WindowEventKind.Shown, 1);

        Assert.True(state.FindWindow(1)!.IsFloating);
    }

    [Fact]
    public void SyncWorkspaces_AddsNewAndUpdatesDisplayNames()
    {
        var (_, state, _) = Build(Config("1", "2"));
        var config = new WmConfig
        {
            Workspaces = [new() { Name = "1", DisplayName = "Web" }, new() { Name = "2" }, new() { Name = "3" }]
        };

        var kept = WmStartup.SyncWorkspaces(state, config);

        Assert.Empty(kept);
        Assert.NotNull(state.GetWorkspace("3"));
        Assert.False(state.GetWorkspace("3")!.IsActive);
        Assert.Equal("1 (Web)", state.GetWorkspace("1")!.Label);
        Assert.Equal(["1", "2", "3"], state.OrderedWorkspaces.Select(w => w.Name));
    }

    [Fact]
    public void SyncWorkspaces_RemovesEmptyHiddenWorkspaces_KeepsUsedOnes()
    {
        var (wm, state, api) = Build(Config("1", "2", "3"));
        api.AddWindow(1);
        wm.ManageExisting([1], 1);
        wm.ExecuteCommand("move --workspace 2");

        var kept = WmStartup.SyncWorkspaces(state, Config("1"));

        Assert.Equal(["2"], kept);
        Assert.NotNull(state.GetWorkspace("2"));  // has a window
        Assert.Null(state.GetWorkspace("3"));     // empty and hidden
    }

    [Fact]
    public void SyncWorkspaces_KeepsVisibleWorkspace()
    {
        var (_, state, _) = Build(Config("1", "2"));

        var kept = WmStartup.SyncWorkspaces(state, Config("2"));

        Assert.Equal(["1"], kept);
        Assert.True(state.GetWorkspace("1")!.IsActive);
    }

    [Fact]
    public void FocusRecent_AfterRecentWasRemoved_IsNoOp()
    {
        var (wm, state, _) = Build(Config("1", "2", "3"));
        wm.ExecuteCommand("focus --workspace 3");
        wm.ExecuteCommand("focus --workspace 1"); // recent = 3

        WmStartup.SyncWorkspaces(state, Config("1", "2"));

        Assert.True(wm.ExecuteCommand("focus --workspace recent").Success);
        Assert.Equal("1", state.FocusedWorkspace!.Name);
    }
}
