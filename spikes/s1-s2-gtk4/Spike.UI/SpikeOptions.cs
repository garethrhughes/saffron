namespace Spike.UI;

/// <summary>Switches read once at start-up by the head (from environment variables).</summary>
public static class SpikeOptions
{
    /// <summary>dark | light | flexoki-dark</summary>
    public static string Theme { get; set; } = "dark";

    /// <summary>
    /// false: "naive" pass, stock MAUI properties only (LineHeight = the CSS number).
    /// true: "corrected" pass, the TextStyles helper applies the per-platform corrections.
    /// </summary>
    public static bool Corrected { get; set; }

    /// <summary>true when the app draws its own window chrome, so the header shows the window controls.</summary>
    public static bool OwnDecorations { get; set; }
}
