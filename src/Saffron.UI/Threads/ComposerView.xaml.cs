using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

public sealed partial class ComposerView : ContentView
{
    /// <summary>The placeholder sits where the text view's own inset puts the first character.</summary>
    public static readonly Thickness PlaceholderInset = new(Metrics.Composer.InputInsetHorizontal, Metrics.Composer.InputInsetVertical);

    private const string NewThreadInputId = "textarea:#nt-task";
    private const string ReplyInputId = "input:#dr-msg";

    public ComposerView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// A key pressed in a composer's input, offered by the platform before the input types it. Returns true
    /// when the composer used it (Enter to send), so it must not also be typed.
    /// </summary>
    public static bool HandleKey(BindableObject editor, KeyChord chord) =>
        editor.BindingContext is ComposerViewModel composer && composer.HandleKey(chord);

    /// <summary>
    /// The input's natural height changed (the platform measures it: a multi-line paste is laid out late on
    /// GTK). The input's scroll view takes that height between the form's minimum and the six-line maximum.
    /// Returns true when everything fits, so the platform shows the text from the top.
    /// </summary>
    public static bool ApplyNaturalHeight(BindableObject editor, double natural)
    {
        if (editor is not Editor { Parent.Parent: ScrollView scroll, BindingContext: ComposerViewModel composer })
        {
            return true;
        }

        double height = Math.Clamp(natural, MinimumInputHeight(composer.Form), Metrics.Composer.InputMaxHeight);
        if (Math.Abs(scroll.HeightRequest - height) > double.Epsilon)
        {
            scroll.HeightRequest = height;
        }

        return natural <= Metrics.Composer.InputMaxHeight;
    }

    /// <summary>Puts keyboard focus in the input: where Escape in the Changes panel sends it (feature 0005, section 10.4).</summary>
    public bool FocusInput() => Input.Focus();

    public static double MinimumInputHeight(ComposerForm form) =>
        form == ComposerForm.NewThread ? Metrics.Composer.NewThreadInputMinHeight : Metrics.Composer.ReplyInputMinHeight;

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (BindingContext is not ComposerViewModel composer)
        {
            return;
        }

        bool isNew = composer.IsNewThreadForm;
        Box.Padding = isNew ? Metrics.Composer.NewThreadPadding : Metrics.Composer.ReplyPadding;
        Rows.RowSpacing = isNew ? Metrics.Composer.NewThreadGap : Metrics.Composer.Gap;
        InputScroll.HeightRequest = MinimumInputHeight(composer.Form);
        DesignId.SetId(InputScroll, isNew ? NewThreadInputId : ReplyInputId);
    }
}
