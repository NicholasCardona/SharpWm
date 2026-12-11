namespace SharpWM.Common;

/// <summary>How a new tiled window is placed next to the focused one.</summary>
public enum AutoTilingMode
{
    /// <summary>Next to the focused window, in its container's direction (Alt+V decides).</summary>
    Off,
    /// <summary>
    /// Splits the focused window along its longer side; the new window always
    /// goes right / below. Directions alternate automatically.
    /// </summary>
    Dwindle,
    /// <summary>
    /// Like dwindle, but the new window turns around (right, below, left,
    /// above…): with a 0.618 split ratio it draws a golden spiral.
    /// </summary>
    Spiral,
}
