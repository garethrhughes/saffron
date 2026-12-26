using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Threads;

public sealed partial class ComposerView : ContentView
{
    /// <summary>The first-run card sits 10 px over the composer; the stack's own gap is 8 (FirstRun.dc.html).</summary>
    public static readonly Thickness FirstRunCardMargin = new(0, 0, 0, Metrics.NewThreadStates.CardToComposer - Metrics.Composer.NewThreadOuterGap);

    /// <summary>Each attachment chip has its gap after and under it as padding (GTK's FlexLayout counts an item's margin twice), so the last ones' is taken back.</summary>
    public static readonly Thickness AttachedMargin = new(0, 0, -Metrics.Terminal.ChipGap, -Metrics.Terminal.ChipGap);

    private const uint SpinTurnMilliseconds = 800;
    private const string SpinAnimation = "spin";
    private const double FullTurn = 360;

    private ComposerViewModel? _composer;
    private int _attachedShown;

    private const string NewThreadInputId = "textarea:#nt-task";
    private const string ReplyInputId = "input:#dr-msg";

    public ComposerView()
    {
        InitializeComponent();
        BindableLayout.SetItemTemplate(Attached, new DataTemplate(() => new ContentView
        {
            Padding = new Thickness(0, 0, Metrics.Terminal.ChipGap, Metrics.Terminal.ChipGap),
            Content = new Terminal.AttachmentChipView(() => _composer?.AttachmentsGuard?.AcceptsPointerPress() != false, () => Dispatcher.Dispatch(() => FocusInput())),
        }));
        Attached.SizeChanged += (_, _) => FitAttached();

        // A chip that goes may leave the layout as high as before: the scroll view stretches it to its own height.
        Attached.ChildRemoved += (_, _) => FitAttached();
    }

    // A scroll view on GTK asks for more height than its content, and never stops at a most: both are said here, from the chips as they are drawn.
    private void FitAttached()
    {
        // Measured, not read: a chip's own frame comes some turns after its layout's.
        double line = Attached.Children.OfType<IView>().Select(chip => chip.Measure(double.PositiveInfinity, double.PositiveInfinity).Height).DefaultIfEmpty(0).Max();

        // Asked, not read, too: the layout is never lower than the scroll view, so its own height would keep the box too high once it was.
        double all = Attached.Width > 0 ? ((IView)Attached).Measure(Attached.Width, double.PositiveInfinity).Height : 0;
        double height = AttachedHeight(all, line);
        if (height > 0 && Math.Abs(AttachedScroll.HeightRequest - height) > 0.5)
        {
            AttachedScroll.HeightRequest = height;
        }

        // The one just attached is the last: it is brought into view.
        int count = Attached.Children.Count;
        if (count > _attachedShown && all > height)
        {
            Dispatcher.Dispatch(() => _ = AttachedScroll.ScrollToAsync(0, all - height, animated: false));
        }

        _attachedShown = count;
    }

    /// <summary>How high the chips are drawn: all of them, up to two lines and a half, whose half says that there are more.</summary>
    /// <param name="line">The height of a line of them, its gap included.</param>
    public static double AttachedHeight(double all, double line) => Math.Min(all, line * Metrics.Terminal.ChipLines);

    /// <summary>
    /// A key pressed in a composer's input, offered by the platform before the input types it. Returns true
    /// when the composer used it (Enter to send), so it must not also be typed.
    /// </summary>
    public static bool HandleKey(BindableObject editor, KeyChord chord) =>
        editor.BindingContext is ComposerViewModel composer && composer.HandleKey(chord);

    /// <summary>
    /// The input's natural height changed (the platform measures it: a multi-line paste is laid out late on
    /// GTK). The input's scroll view takes that height between the form's minimum and its six lines.
    /// Returns true when everything fits, so the platform shows the text from the top.
    /// </summary>
    public static bool ApplyNaturalHeight(BindableObject editor, double natural)
    {
        if (editor is not Editor { Parent: ScrollView scroll, BindingContext: ComposerViewModel composer })
        {
            return true;
        }

        double most = MaximumInputHeight(composer.Form);
        double height = Math.Clamp(natural, MinimumInputHeight(composer.Form), most);
        if (Math.Abs(scroll.HeightRequest - height) > double.Epsilon)
        {
            scroll.HeightRequest = height;
        }

        return natural <= most;
    }

    /// <summary>The drawn button of the chip <paramref name="id"/>, when it has a choice: where its list is anchored.</summary>
    public ContentButton? ChipButton(string id) =>
        ChipRow.Children.OfType<ContentButton>().FirstOrDefault(button => button.BindingContext is ComposerChipView chip && chip.Id == id);

    /// <summary>Puts keyboard focus in the input: where Escape in the Changes panel sends it (feature 0005, section 10.4).</summary>
    public bool FocusInput() => Input.Focus();

    /// <summary>The composer's input has focus: where focus goes back to when the panel its shortcut opened closes (DQ-114).</summary>
    public bool HasInputFocus => Input.IsFocused;

    public static double MinimumInputHeight(ComposerForm form) =>
        form == ComposerForm.NewThread ? Metrics.Composer.NewThreadInputMinHeight : Metrics.Composer.ReplyInputMinHeight;

    /// <summary>Six lines of the form's text.</summary>
    public static double MaximumInputHeight(ComposerForm form) =>
        form == ComposerForm.NewThread ? Metrics.Composer.NewThreadInputMaxHeight : Metrics.Composer.ReplyInputMaxHeight;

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
        ControlClasses.SetClass(Input, isNew ? ControlClasses.NewThreadInput : ControlClasses.ReplyInput);

        // The placeholder sits where the text view's own inset puts the first character.
        Placeholder.Margin = new Thickness(Metrics.Composer.InputInsetHorizontal, isNew ? Metrics.Composer.NewThreadInputInsetVertical : Metrics.Composer.ReplyInputInsetVertical);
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
