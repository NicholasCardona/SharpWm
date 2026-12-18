using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

/// <summary>A minimized window stays minimized when its workspace is shown again.</summary>
public class MinimizedWorkspaceTests
{
    private static (WindowManager wm, WmState state, FakeWindowApi api) Build()
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig(), [new MonitorContainer
        {
            DeviceName = "D1", IsPrimary = true,
            Bounds = new Rect(0, 0, 1000, 800), WorkingArea = new Rect(0, 0, 1000, 800),
        }]);
        var api = new FakeWindowApi();
        return (new WindowManager(state, api, new TilingEngine(0, 0)), state, api);
    }

    private static void Minimize(WindowManager wm, FakeWindowApi api, nint handle)
    {
        wm.ExecuteCommand("toggle-minimized");
        wm.HandleEvent(WindowEventKind.MinimizeStart, handle);
    }

    [Fact]
    public void OnlyWindow_Minimized_StaysMinimized_AfterSwitchingBack()
    {
        var (wm, state, api) = Build();
        wm.ExecuteCommand("focus --workspace 2");
        api.AddWindow(1);
        wm.HandleEvent(WindowEventKind.Shown, 1);
        Assert.Equal(1, state.FocusedWindow!.Handle);

        Minimize(wm, api, 1);
        wm.ExecuteCommand("focus --workspace 1");
        api.Focused.Clear();
        wm.ExecuteCommand("focus --workspace 2");

        Assert.DoesNotContain((nint)1, api.Focused); // focusing would restore it
        Assert.Null(state.FocusedWindow);
        Assert.Equal("2", state.FocusedWorkspace!.Name);
        Assert.True(state.FindWindow(1)!.IsMinimized);
    }

    [Fact]
    public void MinimizedWindow_WithOthers_AnotherOneGetsFocus()
    {
        var (wm, state, api) = Build();
        wm.ExecuteCommand("focus --workspace 2");
        api.AddWindow(1);
        wm.HandleEvent(WindowEventKind.Shown, 1);
        api.AddWindow(2);
        wm.HandleEvent(WindowEventKind.Shown, 2);

        Minimize(wm, api, 2);
        wm.ExecuteCommand("focus --workspace 1");
        api.Focused.Clear();
        wm.ExecuteCommand("focus --workspace 2");

        Assert.Equal(1, state.FocusedWindow!.Handle);
        Assert.DoesNotContain((nint)2, api.Focused);
    }
}
