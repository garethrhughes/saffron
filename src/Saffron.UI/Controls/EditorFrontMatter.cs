using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Saffron.UI.Controls;

/// <summary>
/// Colours an <see cref="Editor"/>'s front matter as AgentsMarkdown.dc.html does: the <c>---</c> lines in
/// <see cref="FenceColorProperty"/>, each key (a nested one too) in <see cref="KeyColorProperty"/>, the rest in the
/// editor's own text colour; nothing in the Markdown body. The UI only declares it; each head colours the text (on Linux,
/// with text tags on the front matter's lines only). Colours come from the palette through dynamic resources, so a theme
/// change recolours it.
/// </summary>
public static class EditorFrontMatter
{
    public static readonly BindableProperty ColoursProperty =
        BindableProperty.CreateAttached("Colours", typeof(bool), typeof(EditorFrontMatter), false);

    public static readonly BindableProperty FenceColorProperty =
        BindableProperty.CreateAttached("FenceColor", typeof(Color), typeof(EditorFrontMatter), null);

    public static readonly BindableProperty KeyColorProperty =
        BindableProperty.CreateAttached("KeyColor", typeof(Color), typeof(EditorFrontMatter), null);

    public static bool GetColours(BindableObject editor) => (bool)editor.GetValue(ColoursProperty);

    public static void SetColours(BindableObject editor, bool value) => editor.SetValue(ColoursProperty, value);

    public static Color? GetFenceColor(BindableObject editor) => (Color?)editor.GetValue(FenceColorProperty);

    public static void SetFenceColor(BindableObject editor, Color? value) => editor.SetValue(FenceColorProperty, value);

    public static Color? GetKeyColor(BindableObject editor) => (Color?)editor.GetValue(KeyColorProperty);

    public static void SetKeyColor(BindableObject editor, Color? value) => editor.SetValue(KeyColorProperty, value);
}
