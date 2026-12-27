using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

/// <summary>
/// One line of a command's opened output (feature 0022, AC-3): Geist Mono at the tail's size, one row high and never
/// wrapped, so the list scrolls sideways to a long line's end; a note ("The rest of the output wasn't kept.") in the secondary ink. Only
/// the rows in and near the viewport have views, so a large output never becomes one label, as the file view's lines.
/// </summary>
public sealed class OutputLineRowTemplate : IVirtualRowTemplate
{
    private static readonly object Line = new();

    private readonly bool _inThread;

    private OutputLineRowTemplate(bool inThread) => _inThread = inThread;

    public static OutputLineRowTemplate Instance { get; } = new(inThread: false);

    /// <summary>In a thread, whose selection goes through the lines (feature 0048).</summary>
    public static OutputLineRowTemplate InThread { get; } = new(inThread: true);

    /// <summary>The label of a line's view.</summary>
    internal static SelectableLabel LabelOf(View line) => ((RowView)line).Text;

    public object KeyOf(object row) => Line;

    public View Create(object key) => new RowView(_inThread);

    private sealed class RowView : ContentView
    {
        private readonly SelectableLabel _text;

        public RowView(bool inThread)
        {
            _text = new SelectableLabel { LineBreakMode = LineBreakMode.NoWrap, IsPartOfSelection = inThread };
            _text.SetDynamicResource(StyleProperty, TextStyles.ToolTail);
            Content = _text;
        }

        public SelectableLabel Text => _text;

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            OutputLine? line = BindingContext as OutputLine;
            _text.SelectedPart = null;

            // An empty line keeps its height: a label with no text measures to nothing on GTK.
            _text.Text = line is { Text.Length: > 0 } ? line.Text : " ";
            _text.SetDynamicResource(Label.TextColorProperty, line is { IsNote: true } ? "Color.TextSecondary" : "Color.TextPrimary");
        }
    }
}
