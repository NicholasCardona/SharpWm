using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class ExecTests
{
    private sealed class FakeLauncher : IProcessLauncher
    {
        public List<(string File, string Args)> Launched { get; } = [];
        public bool Fail { get; set; }

        public void Launch(string file, string arguments)
        {
            if (Fail) throw new InvalidOperationException("not found");
            Launched.Add((file, arguments));
        }
    }

    [Theory]
    [InlineData("exec wt", "wt", "")]
    [InlineData("exec notepad C:\\notes.txt", "notepad", "C:\\notes.txt")]
    [InlineData("exec   code  --new-window   ", "code", "--new-window")]
    [InlineData("exec \"C:\\Program Files\\App\\app.exe\" --flag x", "C:\\Program Files\\App\\app.exe", "--flag x")]
    [InlineData("EXEC ms-settings:", "ms-settings:", "")]
    public void Parse_Exec(string raw, string file, string args) =>
        Assert.Equal(new ExecCommand(file, args), CommandParser.Parse(raw));

    [Theory]
    [InlineData("exec")]
    [InlineData("exec   ")]
    [InlineData("exec \"unterminated")]
    [InlineData("exec \"\" x")]
    public void Parse_Exec_Invalid(string raw) =>
        Assert.Throws<ArgumentException>(() => CommandParser.Parse(raw));

    private static (WindowManager wm, FakeLauncher launcher) Build(bool withLauncher = true)
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig(),
            [new MonitorContainer { DeviceName = "D1", Bounds = new Rect(0, 0, 1000, 800), IsPrimary = true }]);
        var launcher = new FakeLauncher();
        return (new WindowManager(state, new FakeWindowApi(), new TilingEngine(), launcher: withLauncher ? launcher : null), launcher);
    }

    [Fact]
    public void Exec_LaunchesProgram()
    {
        var (wm, launcher) = Build();

        var result = wm.ExecuteCommand("exec wt -p PowerShell");

        Assert.True(result.Success);
        Assert.Equal([("wt", "-p PowerShell")], launcher.Launched);
    }

    [Fact]
    public void Exec_ReportsLaunchFailure()
    {
        var (wm, launcher) = Build();
        launcher.Fail = true;

        var result = wm.ExecuteCommand("exec doesnotexist");

        Assert.False(result.Success);
        Assert.Contains("doesnotexist", result.Error);
    }

    [Fact]
    public void Exec_WithoutLauncher_Fails()
    {
        var (wm, _) = Build(withLauncher: false);

        Assert.False(wm.ExecuteCommand("exec wt").Success);
    }
}
