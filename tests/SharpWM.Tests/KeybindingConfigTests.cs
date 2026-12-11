using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class KeybindingConfigTests
{
    [Fact]
    public void Load_ParsesBindingsAndCommandsLists_GlazeWmStyle()
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, """
            keybindings:
              - commands: ['focus --direction left']
                bindings: ['alt+h', 'alt+left']
              - commands: ['move --workspace 1', 'focus --workspace 1']
                bindings: ['alt+shift+1']
              - binding: "alt+q"
                command: "close"
            """);

        var kbs = ConfigLoader.Load(path).Keybindings;

        Assert.Equal(["alt+h", "alt+left"], kbs[0].AllBindings);
        Assert.Equal(["focus --direction left"], kbs[0].AllCommands);
        Assert.Equal(["move --workspace 1", "focus --workspace 1"], kbs[1].AllCommands);
        Assert.Equal(["alt+q"], kbs[2].AllBindings);
        Assert.Equal(["close"], kbs[2].AllCommands);
    }

    [Fact]
    public void AllBindings_MergesSingleAndList_WithoutDuplicates()
    {
        var kb = new KeybindingConfig { Binding = "alt+h", Bindings = ["ALT+H", "alt+left", " "] };

        Assert.Equal(["alt+h", "alt+left"], kb.AllBindings);
    }

    [Theory]
    [InlineData("alt+left", KeyModifiers.Alt, 0x25u)]
    [InlineData("alt+shift+down", KeyModifiers.Alt | KeyModifiers.Shift, 0x28u)]
    public void ArrowKeys_Parse(string binding, KeyModifiers mods, uint vk) =>
        Assert.Equal((mods, vk), KeybindingParser.Parse(binding));

    [Fact]
    public void DefaultConfig_HasArrowKeysForFocusAndMove()
    {
        // The default config is written by LoadDefault; parse its text through Load instead.
        var field = typeof(ConfigLoader).GetField("DefaultConfig",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var path = Path.GetTempFileName();
        File.WriteAllText(path, (string)field.GetValue(null)!);

        var all = ConfigLoader.Load(path).Keybindings.SelectMany(k => k.AllBindings).ToList();

        foreach (var b in new[] { "alt+left", "alt+right", "alt+up", "alt+down",
                                  "alt+shift+left", "alt+shift+right", "alt+shift+up", "alt+shift+down" })
            Assert.Contains(b, all);
        Assert.Equal(all.Count, all.Distinct().Count());
    }

    // ── GlazeWM command aliases ──────────────────────────────────

    [Theory]
    [InlineData("focus --next-workspace", "next")]
    [InlineData("focus --prev-workspace", "prev")]
    [InlineData("focus --recent-workspace", "recent")]
    public void Parse_FocusWorkspaceShortcuts(string raw, string name) =>
        Assert.Equal(new FocusWorkspaceCommand(name), CommandParser.Parse(raw));

    [Fact]
    public void Parse_MoveNextWorkspace() =>
        Assert.Equal(new MoveToWorkspaceCommand("next"), CommandParser.Parse("move --next-workspace"));

    [Theory]
    [InlineData("toggle-tiling-direction", typeof(ToggleTilingDirectionCommand))]
    [InlineData("toggle-floating --centered", typeof(ToggleFloatingCommand))]
    [InlineData("toggle-tiling", typeof(ToggleFloatingCommand))]
    [InlineData("toggle-minimized", typeof(ToggleMinimizedCommand))]
    [InlineData("wm-exit", typeof(ExitCommand))]
    [InlineData("wm-reload-config", typeof(ReloadConfigCommand))]
    [InlineData("wm-redraw", typeof(RedrawCommand))]
    public void Parse_GlazeWmAliases(string raw, Type expected) =>
        Assert.IsType(expected, CommandParser.Parse(raw));

    [Fact]
    public void Parse_ShellExec() =>
        Assert.Equal(new ExecCommand("wt", "-p cmd"), CommandParser.Parse("shell-exec wt -p cmd"));

    [Fact]
    public void ToggleMinimized_MinimizesFocusedWindow()
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig(),
            [new MonitorContainer { DeviceName = "D1", Bounds = new Rect(0, 0, 1000, 800), IsPrimary = true }]);
        var api = new FakeWindowApi();
        var wm = new WindowManager(state, api, new TilingEngine());
        api.AddWindow(1);
        wm.ManageExisting([1], 1);

        wm.ExecuteCommand("toggle-minimized");

        Assert.Contains(1, api.Minimized);
    }
}
