using SharpWM.Common;
using SharpWM.Core;

namespace SharpWM.Tests;

public class CommandParserTests
{
    [Fact]
    public void Parse_FocusWorkspace() =>
        Assert.Equal(new FocusWorkspaceCommand("1"), CommandParser.Parse("focus --workspace 1"));

    [Fact]
    public void Parse_FocusDirection() =>
        Assert.Equal(new FocusCommand(MoveDirection.Left), CommandParser.Parse("focus --direction left"));

    [Fact]
    public void Parse_MoveWorkspace() =>
        Assert.Equal(new MoveToWorkspaceCommand("2"), CommandParser.Parse("move --workspace 2"));

    [Fact]
    public void Parse_MoveDirection() =>
        Assert.Equal(new MoveWindowCommand(MoveDirection.Right), CommandParser.Parse("move --direction right"));

    [Fact]
    public void Parse_Close() =>
        Assert.IsType<CloseWindowCommand>(CommandParser.Parse("close"));

    [Fact]
    public void Parse_Throws_ForUnknownCommand() =>
        Assert.Throws<ArgumentException>(() => CommandParser.Parse("unknown --foo bar"));

    [Fact]
    public void Parse_Throws_ForEmptyString() =>
        Assert.Throws<ArgumentException>(() => CommandParser.Parse(""));

    [Theory]
    [InlineData("up", MoveDirection.Up)]
    [InlineData("down", MoveDirection.Down)]
    [InlineData("LEFT", MoveDirection.Left)]
    public void Parse_FocusDirection_AllDirections(string value, MoveDirection expected) =>
        Assert.Equal(new FocusCommand(expected), CommandParser.Parse($"focus --direction {value}"));

    [Fact]
    public void Parse_TilingDirection_Toggle() =>
        Assert.IsType<ToggleTilingDirectionCommand>(CommandParser.Parse("tiling-direction toggle"));

    [Theory]
    [InlineData("tiling-direction vertical")]
    [InlineData("tiling-direction --direction vertical")]
    public void Parse_TilingDirection_Explicit(string raw) =>
        Assert.Equal(new SetTilingDirectionCommand(Direction.Vertical), CommandParser.Parse(raw));

    [Fact]
    public void Parse_ToggleFloating() =>
        Assert.IsType<ToggleFloatingCommand>(CommandParser.Parse("toggle-floating"));

    [Fact]
    public void Parse_Exit() =>
        Assert.IsType<ExitCommand>(CommandParser.Parse("exit"));

    [Fact]
    public void Parse_Throws_ForInvalidDirection() =>
        Assert.Throws<ArgumentException>(() => CommandParser.Parse("focus --direction sideways"));
}
