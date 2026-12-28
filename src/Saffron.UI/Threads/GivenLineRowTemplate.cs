using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// One line of a Stages row's "What it was given" (infosec's final review of 4c, M-3; DQ-195): Geist Mono 12, DQ-195's diff
/// line in the secondary ink, a cut line's marker on the line itself. Only the rows in and near the viewport have views,
/// so a large message never becomes one label, as the file view's lines (<see cref="FileLineRowTemplate"/>).
/// </summary>
public sealed class GivenLineRowTemplate : IVirtualRowTemplate
{
    private static readonly object Line = new();

    public static GivenLineRowTemplate Instance { get; } = new();

    public object KeyOf(object row) => Line;

    public View Create(object key) => new RowView();

    private sealed class RowView : LineView
    {
        // Tab stops at it, as it did: the list is no stop itself.
        private readonly SelectableLabel _text = new() { IsPartOfSelection = true, LineBreakMode = LineBreakMode.CharacterWrap };

        public RowView()
        {
            _text.SetDynamicResource(StyleProperty, TextStyles.StageGiven);

            // Wrapped at any character, as the file view's lines (review of 3206997, Minor 3); GTK's label would draw a hyphen at a
            // break inside a word that is not in the text.
            _text.StyleClass = [ControlClasses.NoHyphens];
            Content = _text;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            GivenLine? line = BindingContext as GivenLine;

            // An empty line keeps its height: a label with no text measures to nothing on GTK.
            _text.Text = line is { Text.Length: > 0 } ? line.Text : " ";
            _text.SetDynamicResource(Label.TextColorProperty, line is { IsDiffLine: true } ? "Color.TextSecondary" : "Color.TextPrimary");
            Shows(line, line is null ? [] : [new PartLabel(LineTexts.Line, _text, line.Text.Length)]);
        }
    }
}
