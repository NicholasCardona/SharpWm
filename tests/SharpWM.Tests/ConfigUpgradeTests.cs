using SharpWM.Config;

namespace SharpWM.Tests;

public class ConfigUpgradeTests
{
    private static string TempPath()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sharpwm-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "config.yaml");
    }

    [Fact]
    public void MissingFile_IsCreatedWithDefaults()
    {
        var path = TempPath();
        var log = new List<string>();

        var config = ConfigLoader.LoadOrCreate(path, log.Add);

        Assert.True(File.Exists(path));
        Assert.Empty(ConfigLoader.MissingDefaultBindings(config));
        Assert.Contains(log, l => l.StartsWith("Default configuration created"));
    }

    [Fact]
    public void UnmodifiedOldDefault_IsReplacedAndBackedUp()
    {
        var path = TempPath();
        var old = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "old-default-config.yaml"));
        File.WriteAllText(path, old);
        var log = new List<string>();

        var config = ConfigLoader.LoadOrCreate(path, log.Add);

        Assert.Equal(old, File.ReadAllText(path + ".bak"));
        Assert.Equal(ConfigLoader.DefaultConfigText, File.ReadAllText(path));
        Assert.Contains(config.Keybindings, k => k.AllBindings.Contains("alt+left"));
        Assert.Contains(log, l => l.StartsWith("Configuration updated"));
    }

    [Fact]
    public void CustomizedConfig_IsKept_AndMissingDefaultsAreListed()
    {
        var path = TempPath();
        const string custom = """
            keybindings:
              - binding: "alt+h"
                command: "focus --direction left"
            """;
        File.WriteAllText(path, custom);
        var log = new List<string>();

        ConfigLoader.LoadOrCreate(path, log.Add);

        Assert.Equal(custom, File.ReadAllText(path));
        Assert.False(File.Exists(path + ".bak"));
        var hint = Assert.Single(log, l => l.StartsWith("Default keybindings not in your config"));
        Assert.Contains("alt+left → focus --direction left", hint);
        Assert.DoesNotContain("alt+h ", hint);
    }

    [Fact]
    public void MissingDefaultBindings_IgnoresCaseAndModifierOrder()
    {
        var config = new WmConfig
        {
            Keybindings = [new KeybindingConfig { Binding = "SHIFT+Alt+Left", Command = "noop" }],
        };

        var missing = ConfigLoader.MissingDefaultBindings(config);

        Assert.DoesNotContain(missing, m => m.Binding == "alt+shift+left");
        Assert.Contains(missing, m => m.Binding == "alt+t");
    }

    [Fact]
    public void DefaultConfigChange_MustRegisterThePreviousFingerprint()
    {
        // When this fails because the default configuration changed: add the old value
        // below to ConfigLoader.PreviousDefaults (so untouched configs get upgraded),
        // then put the new value here.
        Assert.Equal("e01addd8cb0dccad4aa9f38923ae3cdc253db234e35a2e4d7c160f47bca8adc4",
            ConfigLoader.Fingerprint(ConfigLoader.DefaultConfigText));
    }

    [Fact]
    public void Default_StartsAndStopsZebar()
    {
        var config = ConfigLoader.LoadOrCreate(TempPath(), _ => { });

        Assert.Equal(["shell-exec zebar"], config.General.StartupCommands);
        Assert.Equal(["shell-exec taskkill /IM zebar.exe /F"], config.General.ShutdownCommands);
        Assert.Equal(40, config.Gaps.OuterEdges().Top);
    }
}
