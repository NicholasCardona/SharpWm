using SharpWM.Common;
using SharpWM.Core;

namespace SharpWM.Tests;

public class CommandDispatcherTests
{
    private static (WmState state, CommandDispatcher dispatcher) BuildSetup(
        string[] workspaceNames,
        int windowCount = 2)
    {
        var state = new WmState();
        var monitor = new MonitorContainer
        {
            DeviceName = "DISPLAY1",
            Bounds = new Rect(0, 0, 1920, 1080)
        };

        for (int i = 0; i < workspaceNames.Length; i++)
        {
            var ws = new WorkspaceContainer
            {
                Name = workspaceNames[i],
                IsActive = i == 0
            };

            if (i == 0)
            {
                for (int w = 0; w < windowCount; w++)
                    ws.AddChild(new WindowContainer
                    {
                        Handle = 100 + w,
                        Title  = $"Window {w}"
                    });
            }

            monitor.AddChild(ws);
        }

        state.AddMonitor(monitor);
        var firstWindow = state.AllWindows.FirstOrDefault();
        state.SetFocus(firstWindow);

        return (state, new CommandDispatcher(state));
    }

    // ── FocusWorkspace ───────────────────────────────────────────

    [Fact]
    public void FocusWorkspace_ActivatesTargetWorkspace()
    {
        var (state, dispatcher) = BuildSetup(["1", "2"]);

        var result = dispatcher.Dispatch(new FocusWorkspaceCommand("2"));

        Assert.True(result.Success);
        Assert.True(state.GetWorkspace("2")!.IsActive);
        Assert.False(state.GetWorkspace("1")!.IsActive);
    }

    [Fact]
    public void FocusWorkspace_ReturnsFailure_WhenNotFound()
    {
        var (_, dispatcher) = BuildSetup(["1"]);

        var result = dispatcher.Dispatch(new FocusWorkspaceCommand("99"));

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
    }

    // ── MoveToWorkspace ──────────────────────────────────────────

    [Fact]
    public void MoveToWorkspace_MovesWindowToTargetWorkspace()
    {
        var (state, dispatcher) = BuildSetup(["1", "2"]);
        var window = state.FocusedWindow!;

        var result = dispatcher.Dispatch(new MoveToWorkspaceCommand("2"));

        Assert.True(result.Success);
        Assert.Contains(window, state.GetWorkspace("2")!.Children);
        Assert.DoesNotContain(window, state.GetWorkspace("1")!.Children);
    }

    [Fact]
    public void MoveToWorkspace_NoOp_WhenNoFocusedWindow()
    {
        var (state, dispatcher) = BuildSetup(["1", "2"]);
        state.SetFocus(null);

        var result = dispatcher.Dispatch(new MoveToWorkspaceCommand("2"));

        Assert.True(result.Success);
        Assert.Empty(state.GetWorkspace("2")!.Children);
    }

    // ── SetTilingDirection ───────────────────────────────────────

    [Fact]
    public void SetTilingDirection_SingleWindow_ChangesWorkspaceDirection()
    {
        var (state, dispatcher) = BuildSetup(["1"], windowCount: 1);

        dispatcher.Dispatch(new SetTilingDirectionCommand(Direction.Vertical));

        Assert.Equal(Direction.Vertical, state.GetWorkspace("1")!.TilingDirection);
    }

    [Fact]
    public void SetTilingDirection_MultipleWindows_WrapsFocusedInSplit()
    {
        var (state, dispatcher) = BuildSetup(["1"], windowCount: 2);
        var focused = state.FocusedWindow!;

        dispatcher.Dispatch(new SetTilingDirectionCommand(Direction.Vertical));

        var split = Assert.IsType<SplitContainer>(focused.Parent);
        Assert.Equal(Direction.Vertical, split.Direction);
        Assert.Equal(Direction.Horizontal, state.GetWorkspace("1")!.TilingDirection);
        Assert.Equal(2, state.GetWorkspace("1")!.Children.Count);
    }

    [Fact]
    public void ToggleTilingDirection_FlipsParentDirection()
    {
        var (state, dispatcher) = BuildSetup(["1"], windowCount: 1);

        dispatcher.Dispatch(new ToggleTilingDirectionCommand());

        Assert.Equal(Direction.Vertical, state.GetWorkspace("1")!.TilingDirection);
    }

    // ── CloseWindow ──────────────────────────────────────────────

    [Fact]
    public void CloseWindow_WithoutApi_RemovesWindowAndClearsFocus()
    {
        var (state, dispatcher) = BuildSetup(["1"], windowCount: 1);
        var window = state.FocusedWindow!;

        var result = dispatcher.Dispatch(new CloseWindowCommand());

        Assert.True(result.Success);
        Assert.Null(state.FocusedWindow);
        Assert.DoesNotContain(window, state.AllWindows);
    }

    [Fact]
    public void CloseWindow_WithApi_AsksWindowToCloseAndKeepsItUntilDestroyed()
    {
        var (state, _) = BuildSetup(["1"], windowCount: 1);
        var api = new FakeWindowApi();
        var dispatcher = new CommandDispatcher(state, api);
        var window = state.FocusedWindow!;

        dispatcher.Dispatch(new CloseWindowCommand());

        Assert.Contains(window.Handle, api.Closed);
        Assert.Contains(window, state.AllWindows);
    }

    // ── FocusCommand ─────────────────────────────────────────────

    [Fact]
    public void Focus_Right_MovesToNextWindow()
    {
        var (state, dispatcher) = BuildSetup(["1"], windowCount: 3);
        var first = state.FocusedWindow!;

        dispatcher.Dispatch(new FocusCommand(MoveDirection.Right));

        Assert.NotEqual(first, state.FocusedWindow);
    }

    // ── MoveWindowCommand ────────────────────────────────────────

    [Fact]
    public void MoveWindow_SwapsWindowPositions()
    {
        var (state, dispatcher) = BuildSetup(["1"], windowCount: 2);
        var ws = state.GetWorkspace("1")!;
        var first  = (WindowContainer)ws.Children[0];
        var second = (WindowContainer)ws.Children[1];
        state.SetFocus(first);

        dispatcher.Dispatch(new MoveWindowCommand(MoveDirection.Right));

        Assert.Equal(second, ws.Children[0]);
        Assert.Equal(first,  ws.Children[1]);
    }

    [Fact]
    public void Focus_Left_AtLeftEdge_IsNoOp()
    {
        var (state, dispatcher) = BuildSetup(["1"], windowCount: 3);
        var first = state.FocusedWindow!;

        dispatcher.Dispatch(new FocusCommand(MoveDirection.Left));

        Assert.Equal(first, state.FocusedWindow);
    }

    [Fact]
    public void Focus_UsesGeometry_WithNestedSplits()
    {
        // Layout:  [ A | B ]
        //          [   | C ]   (B and C stacked vertically on the right)
        var (state, dispatcher) = BuildSetup(["1"], windowCount: 2);
        var ws = state.GetWorkspace("1")!;
        var a = (WindowContainer)ws.Children[0];
        var b = (WindowContainer)ws.Children[1];
        var split = new SplitContainer { Direction = Direction.Vertical };
        ws.ReplaceChild(b, split);
        split.AddChild(b);
        var c = new WindowContainer { Handle = 200 };
        split.AddChild(c);

        state.SetFocus(c);
        dispatcher.Dispatch(new FocusCommand(MoveDirection.Up));
        Assert.Equal(b, state.FocusedWindow);

        dispatcher.Dispatch(new FocusCommand(MoveDirection.Left));
        Assert.Equal(a, state.FocusedWindow);

        dispatcher.Dispatch(new FocusCommand(MoveDirection.Right));
        Assert.Contains(state.FocusedWindow, new[] { b, c });
    }

    [Fact]
    public void FocusWorkspace_RestoresLastFocusedWindow()
    {
        var (state, dispatcher) = BuildSetup(["1", "2"], windowCount: 3);
        var ws1 = state.GetWorkspace("1")!;
        var third = (WindowContainer)ws1.Children[2];
        state.SetFocus(third);

        dispatcher.Dispatch(new FocusWorkspaceCommand("2"));
        Assert.Null(state.FocusedWindow);

        dispatcher.Dispatch(new FocusWorkspaceCommand("1"));
        Assert.Equal(third, state.FocusedWindow);
    }

    [Fact]
    public void MoveToWorkspace_FocusesRemainingWindowInSource()
    {
        var (state, dispatcher) = BuildSetup(["1", "2"], windowCount: 2);
        var moved = state.FocusedWindow!;

        dispatcher.Dispatch(new MoveToWorkspaceCommand("2"));

        Assert.NotNull(state.FocusedWindow);
        Assert.NotEqual(moved, state.FocusedWindow);
        Assert.Equal(state.GetWorkspace("1"), state.WorkspaceOf(state.FocusedWindow!));
    }

    [Fact]
    public void MoveToWorkspace_RemovesEmptySplitContainers()
    {
        var (state, dispatcher) = BuildSetup(["1", "2"], windowCount: 2);
        dispatcher.Dispatch(new SetTilingDirectionCommand(Direction.Vertical)); // wraps focused in split

        dispatcher.Dispatch(new MoveToWorkspaceCommand("2"));

        Assert.DoesNotContain(state.GetWorkspace("1")!.Children, c => c is SplitContainer);
    }

    [Fact]
    public void ToggleFloating_FlipsFlag()
    {
        var (state, dispatcher) = BuildSetup(["1"], windowCount: 1);

        dispatcher.Dispatch(new ToggleFloatingCommand());
        Assert.True(state.FocusedWindow!.IsFloating);

        dispatcher.Dispatch(new ToggleFloatingCommand());
        Assert.False(state.FocusedWindow!.IsFloating);
    }

    // ── Unknown command ──────────────────────────────────────────

    [Fact]
    public void Dispatch_ReturnsFailure_ForUnknownCommand()
    {
        var (_, dispatcher) = BuildSetup(["1"]);

        var result = dispatcher.Dispatch(new UnknownCommand());

        Assert.False(result.Success);
    }

    private record UnknownCommand : ICommand;
}