using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

public sealed partial class ComposerView : ContentView
{
    /// <summary>The first-run card sits 10 px over the composer; the stack's own gap is 8 (FirstRun.dc.html).</summary>
    public static readonly Thickness FirstRunCardMargin = new(0, 0, 0, Metrics.NewThreadStates.CardToComposer - Metrics.Composer.NewThreadOuterGap);

    private const uint SpinTurnMilliseconds = 800;
    private const string SpinAnimation = "spin";
    private const double FullTurn = 360;

    private ComposerViewModel? _composer;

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

    /// <summary>The drawn button of the chip <paramref name="id"/>, when it has a choice: where its list is anchored.</summary>
    public Controls.ContentButton? ChipButton(string id) =>
        ChipRow.Children.OfType<Controls.ContentButton>().FirstOrDefault(button => button.BindingContext is ComposerChipView chip && chip.Id == id);

    /// <summary>Puts keyboard focus in the input: where Escape in the Changes panel sends it (feature 0005, section 10.4).</summary>
    public bool FocusInput() => Input.Focus();

    /// <summary>The composer's input has focus: where focus goes back to when the panel its shortcut opened closes (DQ-114).</summary>
    public bool HasInputFocus => Input.IsFocused;

    public static double MinimumInputHeight(ComposerForm form) =>
        form == ComposerForm.NewThread ? Metrics.Composer.NewThreadInputMinHeight : Metrics.Composer.ReplyInputMinHeight;

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (_composer is not null)
        {
            _composer.PropertyChanged -= OnComposerChanged;
        }

        _composer = BindingContext as ComposerViewModel;
        if (BindingContext is not ComposerViewModel composer)
        {
            return;
        }

        composer.PropertyChanged += OnComposerChanged;
        StartNow.AcceptsPointerPress = composer.AcceptsStartNowPress;
        ResumeQueue.AcceptsPointerPress = composer.AcceptsStartNowPress;

        bool isNew = composer.IsNewThreadForm;
        Box.Padding = isNew ? Metrics.Composer.NewThreadPadding : Metrics.Composer.ReplyPadding;
        Rows.RowSpacing = isNew ? Metrics.Composer.NewThreadGap : Metrics.Composer.Gap;
        InputScroll.HeightRequest = MinimumInputHeight(composer.Form);
        DesignId.SetId(InputScroll, isNew ? NewThreadInputId : ReplyInputId);
        Spin(composer.ShowsSpinner);
    }

    private void OnComposerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ComposerViewModel.ShowsSpinner) && _composer is not null)
        {
            Spin(_composer.ShowsSpinner);
        }
    }

    // The spinner turns once every 800 ms while it shows (DQ-54); a static three-quarter ring where turning is not drawn.
    private void Spin(bool on)
    {
        Spinner.AbortAnimation(SpinAnimation);
        Spinner.Rotation = 0;
        if (on)
        {
            new Animation(turn => Spinner.Rotation = turn, 0, FullTurn).Commit(Spinner, SpinAnimation, length: SpinTurnMilliseconds, repeat: () => true);
        }
    }
}
