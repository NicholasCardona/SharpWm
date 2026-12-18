using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

/// <summary>Behaviour that comes from the default config.yaml.</summary>
public class DefaultConfigBehaviourTests
{
    private static WmConfig DefaultConfig()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sharpwm-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "config.yaml");
        File.WriteAllText(path, ConfigLoader.DefaultConfigText);
        return ConfigLoader.Load(path);
    }

    private static (WindowManager wm, WmState state, FakeWindowApi api, WmConfig config) Build()
    {
        var config = DefaultConfig();
        var state = new WmState();
        WmStartup.Initialize(state, config, [new MonitorContainer
        {
            DeviceName = "D1", IsPrimary = true,
            Bounds = new Rect(0, 0, 1000, 800), WorkingArea = new Rect(0, 0, 1000, 800),
        }]);
        var api = new FakeWindowApi();
        var wm = new WindowManager(state, api, new TilingEngine(0, 0), rules: WindowRules.From(config.WindowRules));
        return (wm, state, api, config);
    }

    [Theory]
    [InlineData("explorer", "OperationStatusWindow", "Copia in corso")]
    [InlineData("setup", "Chrome_WidgetWin_1", "Visual Studio Installer")]
    [InlineData("vs_installershell", "Chrome_WidgetWin_1", "Visual Studio Installer")]
    [InlineData("OneDriveStandaloneUpdater", "Foo", "OneDrive")]
    [InlineData("msiexec", "MsiDialogCloseClass", "Setup")]
    public void ProgressDialogs_AndInstallers_Float(string process, string cls, string title)
    {
        var (wm, state, api, _) = Build();
        api.AddWindow(1);
        api.Processes[1] = process;
        api.Classes[1] = cls;
        api.Titles[1] = title;

        wm.ManageExisting([1], 1);

        Assert.True(state.FindWindow(1)!.IsFloating);
    }

    [Theory]
    [InlineData("notepad", "Notepad", "Senza titolo - Blocco note")]
    [InlineData("devenv", "HwndWrapper", "SharpWM - Microsoft Visual Studio")]
    [InlineData("explorer", "CabinetWClass", "Download")]
    public void NormalWindows_Tile(string process, string cls, string title)
    {
        var (wm, state, api, _) = Build();
        api.AddWindow(1);
        api.Processes[1] = process;
        api.Classes[1] = cls;
        api.Titles[1] = title;

        wm.ManageExisting([1], 1);

        Assert.False(state.FindWindow(1)!.IsFloating);
    }

    [Fact]
    public void AltShiftNumber_MovesTheWindow_AndFollowsIt()
    {
        var (wm, state, api, config) = Build();
        api.AddWindow(1);
        api.AddWindow(2);
        wm.ManageExisting([1, 2], 2);

        var binding = config.Keybindings.Single(k => k.AllBindings.Contains("alt+shift+3"));
        foreach (var command in binding.AllCommands)
            wm.ExecuteCommand(command);

        Assert.Equal("3", state.FocusedWorkspace!.Name);
        Assert.Equal(2, state.FocusedWindow!.Handle);
        Assert.Contains(2, api.Visible);
        Assert.DoesNotContain(1, api.Visible);
    }
}
