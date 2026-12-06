using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace Saffron.UI.Controls;

/// <summary>
/// A line gutter beside an <see cref="Editor"/> (AgentsMarkdown, DQ-88): each line's number, a bar beside the lines in
/// <see cref="ChangedProperty"/>, and the line in <see cref="MarkedProperty"/> tinted with its own bar. The UI only declares
/// it; each head draws it (on Linux, in the text view's own gutter, so it follows wrapping and scrolling). Colours come
/// from the palette through dynamic resources, so a theme change redraws it.
/// </summary>
public static class EditorGutter
{
    public static readonly BindableProperty ShowsProperty =
        BindableProperty.CreateAttached("Shows", typeof(bool), typeof(EditorGutter), false);

    public static readonly BindableProperty ChangedProperty =
        BindableProperty.CreateAttached("Changed", typeof(IReadOnlyList<int>), typeof(EditorGutter), Array.Empty<int>());

    public static readonly BindableProperty MarkedProperty =
        BindableProperty.CreateAttached("Marked", typeof(int?), typeof(EditorGutter), null);

    public static readonly BindableProperty NumberColorProperty =
        BindableProperty.CreateAttached("NumberColor", typeof(Color), typeof(EditorGutter), null);

    public static readonly BindableProperty BarColorProperty =
        BindableProperty.CreateAttached("BarColor", typeof(Color), typeof(EditorGutter), null);

    public static readonly BindableProperty MarkedColorProperty =
        BindableProperty.CreateAttached("MarkedColor", typeof(Color), typeof(EditorGutter), null);

    public static bool GetShows(BindableObject editor) => (bool)editor.GetValue(ShowsProperty);

    public static void SetShows(BindableObject editor, bool value) => editor.SetValue(ShowsProperty, value);

    public static IReadOnlyList<int> GetChanged(BindableObject editor) => (IReadOnlyList<int>)editor.GetValue(ChangedProperty);

    public static void SetChanged(BindableObject editor, IReadOnlyList<int> value) => editor.SetValue(ChangedProperty, value);

    public static int? GetMarked(BindableObject editor) => (int?)editor.GetValue(MarkedProperty);

    public static void SetMarked(BindableObject editor, int? value) => editor.SetValue(MarkedProperty, value);

    public static Color? GetNumberColor(BindableObject editor) => (Color?)editor.GetValue(NumberColorProperty);

    public static void SetNumberColor(BindableObject editor, Color? value) => editor.SetValue(NumberColorProperty, value);

    public static Color? GetBarColor(BindableObject editor) => (Color?)editor.GetValue(BarColorProperty);

    public static void SetBarColor(BindableObject editor, Color? value) => editor.SetValue(BarColorProperty, value);

    public static Color? GetMarkedColor(BindableObject editor) => (Color?)editor.GetValue(MarkedColorProperty);

    public static void SetMarkedColor(BindableObject editor, Color? value) => editor.SetValue(MarkedColorProperty, value);
}
