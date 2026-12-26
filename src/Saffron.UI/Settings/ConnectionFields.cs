using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Settings;

/// <summary>
/// The size of the arguments' fields (feature 0040): all of the text, wrapped lines too, so that no argument is out of sight unnoticed. Such an
/// editor has <c>AutoSize="TextChanges"</c>: with the default MAUI measures it once for a width and gives that answer again, whatever the text.
/// </summary>
public static class ConnectionFields
{
    /// <summary>
    /// The height an arguments field's text needs changed, as the platform measured it. The scroll view around it takes that height, from its least
    /// to <see cref="Metrics.Connections.ArgumentLinesMost"/> lines, then it scrolls. True when all of it fits; null for another editor.
    /// </summary>
    public static bool? ApplyNaturalHeight(BindableObject editor, double natural)
    {
        if (editor is not Editor { Parent: ScrollView scroll } || ControlClasses.GetClass(editor) != ControlClasses.ConnectionArguments)
        {
            return null;
        }

        double most = Metrics.Connections.ArgumentLinesMost * Metrics.Connections.ArgumentLine;
        double height = Math.Clamp(natural, scroll.MinimumHeightRequest, most);
        if (Math.Abs(scroll.HeightRequest - height) > double.Epsilon)
        {
            scroll.HeightRequest = height;
        }

        return natural <= most;
    }
}
