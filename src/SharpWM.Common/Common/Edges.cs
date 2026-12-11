namespace SharpWM.Common;

/// <summary>A size for each side of a rectangle (e.g. outer gaps).</summary>
public readonly record struct Edges(int Top, int Right, int Bottom, int Left)
{
    public static Edges Uniform(int size) => new(size, size, size, size);

    public override string ToString() => $"(top {Top}, right {Right}, bottom {Bottom}, left {Left})";
}
