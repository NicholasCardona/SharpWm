using System.Globalization;
using SharpWM.Common;

namespace SharpWM.Config;

/// <summary>
/// Gaps between windows (<c>inner</c>) and between windows and the screen edge
/// (<c>outer</c>). Values are pixels, written as <c>8</c> or <c>'8px'</c>.
/// <c>outer</c> can also give each side:
/// <code>
/// outer: { top: 40px, right: 5px, bottom: 5px, left: 5px }
/// </code>
/// The GlazeWM key names <c>inner_gap</c> / <c>outer_gap</c> are accepted too.
/// </summary>
public sealed class GapsConfig
{
    public object? Inner { get; init; }
    public object? Outer { get; init; }
    public object? InnerGap { get; init; }
    public object? OuterGap { get; init; }

    public const int Default = 8;

    /// <summary>Inner gap in pixels. Throws <see cref="ConfigException"/> on invalid values.</summary>
    public int InnerPixels() => ParsePixels(Inner ?? InnerGap, "gaps.inner") ?? Default;

    /// <summary>Outer gap of each side. Throws <see cref="ConfigException"/> on invalid values.</summary>
    public Edges OuterEdges()
    {
        var raw = Outer ?? OuterGap;
        if (raw is IDictionary<object, object> map)
        {
            int Side(string name)
            {
                var entry = map.FirstOrDefault(kv => string.Equals(kv.Key?.ToString(), name, StringComparison.OrdinalIgnoreCase));
                return ParsePixels(entry.Value, $"gaps.outer.{name}") ?? 0;
            }

            var unknown = map.Keys.Select(k => k?.ToString() ?? "")
                .FirstOrDefault(k => k is not ("top" or "right" or "bottom" or "left"));
            if (unknown is not null)
                throw new ConfigException($"gaps.outer: unknown side '{unknown}' (expected top, right, bottom, left)");

            return new Edges(Side("top"), Side("right"), Side("bottom"), Side("left"));
        }
        return Edges.Uniform(ParsePixels(raw, "gaps.outer") ?? Default);
    }

    private static int? ParsePixels(object? value, string where)
    {
        switch (value)
        {
            case null:
                return null;
            case int i when i >= 0:
                return i;
            case string s:
                var text = s.Trim().ToLowerInvariant();
                if (text.EndsWith("px")) text = text[..^2].Trim();
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 0)
                    return n;
                break;
        }
        throw new ConfigException($"{where}: invalid gap '{value}' (expected pixels, e.g. 8 or '8px')");
    }
}
