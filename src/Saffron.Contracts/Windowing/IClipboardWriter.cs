namespace Saffron.Contracts.Windowing;

/// <summary>
/// Puts text on the system clipboard: Copy details on a start-up page (DQ-24). Implemented by a head; a head without
/// one registers none, and the button is not offered. Call on the UI thread.
/// </summary>
public interface IClipboardWriter
{
    void SetText(string text);
}
