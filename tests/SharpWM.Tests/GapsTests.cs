using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;

namespace SharpWM.Tests;

public class GapsTests
{
    private static GapsConfig Load(string yaml)
    {
        var path = Path.GetTempFileName();
        File.WriteAllText(path, yaml);
        return ConfigLoader.Load(path).Gaps;
    }

    [Fact]
    public void Defaults_WhenMissing()
    {
        var gaps = new GapsConfig();

        Assert.Equal(8, gaps.InnerPixels());
        Assert.Equal(Edges.Uniform(8), gaps.OuterEdges());
    }

    [Fact]
    public void PixelStrings()
    {
        var gaps = Load("""
            gaps:
              inner: '2px'
              outer: "10px"
            """);

        Assert.Equal(2, gaps.InnerPixels());
        Assert.Equal(Edges.Uniform(10), gaps.OuterEdges());
    }

    [Fact]
    public void OuterPerSide_GlazeWmKeys()
    {
        var gaps = Load("""
            gaps:
              inner_gap: '2px'
              outer_gap:
                top: '40px'
                right: '5px'
                bottom: '5px'
                left: '5px'
            """);

        Assert.Equal(2, gaps.InnerPixels());
        Assert.Equal(new Edges(40, 5, 5, 5), gaps.OuterEdges());
    }

    [Fact]
    public void OuterPerSide_MissingSidesAreZero()
    {
        var gaps = Load("""
            gaps:
              outer: { top: 40 }
            """);

        Assert.Equal(new Edges(40, 0, 0, 0), gaps.OuterEdges());
    }

    [Theory]
    [InlineData("gaps:\n  inner: abc")]
    [InlineData("gaps:\n  inner: -3")]
    [InlineData("gaps:\n  outer: { top: 40, middle: 3 }")]
    [InlineData("gaps:\n  outer: { top: 4em }")]
    public void Invalid_Throws(string yaml)
    {
        var gaps = Load(yaml);
        Assert.Throws<ConfigException>(() => { gaps.InnerPixels(); gaps.OuterEdges(); });
    }

    [Fact]
    public void TilingEngine_AppliesPerSideOuterGaps()
    {
        var ws = new WorkspaceContainer { Name = "1" };
        ws.AddChild(new WindowContainer { Handle = 1 });
        ws.AddChild(new WindowContainer { Handle = 2 });

        var layout = new TilingEngine(2, new Edges(40, 5, 5, 5)).Calculate(ws, new Rect(0, 0, 1920, 1080));

        Assert.Equal(new Rect(5, 40, 954, 1035), layout[0].Rect);
        Assert.Equal(new Rect(961, 40, 954, 1035), layout[1].Rect);
        Assert.Equal(1915, layout[1].Rect.Right);
    }
}
