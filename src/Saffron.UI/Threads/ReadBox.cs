using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>
/// A text from outside in a box of its own, with a heading and Copy (ConnectionsUse.dc.html, DQ-296, DQ-308, DQ-313): what a call sends, what a server says. It is at most
/// so high and scrolls in itself, with a bar that stays, and wraps, so nothing of it is ever to the side or cut. One stop for the keyboard, before Copy: the arrows, Page Up
/// and Page Down, Home and End scroll it, with Control too. Saffron's own marks in it are in the quieter ink by their places alone. UI thread only.
/// </summary>
internal sealed class ReadBox : Border, IHoldsStops, ISelectionBox
{
    /// <summary>The most lines of a text that can be selected by GTK's label itself: with more, the window hangs for seconds when it is.</summary>
    private const int SelectableLines = 2_000;

    private readonly SelectableLabel _heading;
    private readonly ContentButton _copy;
    private readonly SelectableLabel _text;

    /// <summary>
    /// The room around the text: the backend gives what a scroll view holds no margin of its own. What is under the text is a part, as GTK scrolls to the end of the last part
    /// and leaves out a padding after it: the end of the content would never be reached.
    /// </summary>
    private readonly Grid _content = new() { RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(new GridLength(Metrics.ReadBox.TextBottom))] };
    private readonly Scroller _scroller;
    private MarkedText _shown = MarkedText.Empty;
    private Action<string>? _copyText;
    private double _asked = -1;
    private readonly int? _part;

    private readonly double _mostHeight = Metrics.ReadBox.MostHeight;

    /// <summary>The text alone, at most <paramref name="mostHeight"/> high: no border, heading or Copy, as something over it says whose it is (a blocked agent's words, DQ-236).</summary>
    public ReadBox(string designId, double mostHeight, int part)
        : this(designId, part)
    {
        _mostHeight = mostHeight;
        StrokeThickness = 0;
        ((VerticalStackLayout)Content!).Children.Take(2).Cast<View>().ToList().ForEach(over => over.IsVisible = false);
    }

    /// <param name="part">Its place among the parts of its row's text, when it is part of the thread's selection; null where it selects by itself.</param>
    /// <param name="hasHeading">The heading is a text of the row too, the one before.</param>
    public ReadBox(string designId, int? part = null, bool hasHeading = false)
    {
        _part = part;
        _heading = new SelectableLabel { IsPartOfSelection = hasHeading, VerticalOptions = LayoutOptions.Center, StyleClass = [ControlClasses.NoStop, ControlClasses.NoSelection] };
        _text = new SelectableLabel { LineBreakMode = LineBreakMode.CharacterWrap, IsPartOfSelection = part is not null };
        StrokeThickness = Metrics.ReadBox.Border;
        StrokeShape = new RoundRectangle { CornerRadius = Metrics.ReadBox.Radius };
        this.SetDynamicResource(StrokeProperty, "Color.BorderColor");
        _heading.SetDynamicResource(StyleProperty, TextStyles.CaptionMedium);
        _heading.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        Label copy = new() { Text = RunSentences.CopyBox, TextDecorations = TextDecorations.Underline, VerticalOptions = LayoutOptions.Center };
        copy.SetDynamicResource(StyleProperty, TextStyles.CaptionMedium);
        copy.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
        _copy = new ContentButton { Variant = ButtonVariant.Link, VerticalOptions = LayoutOptions.Center, Content = copy };
        _copy.Clicked += (_, _) => _copyText?.Invoke(_shown.Text);
        Grid top = new()
        {
            Padding = Metrics.ReadBox.HeadingPadding,
            ColumnSpacing = Metrics.ReadBox.HeadingGap,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
        };
        top.Add(_heading, 0);
        top.Add(_copy, 1);
        BoxView rule = new() { HeightRequest = Metrics.ReadBox.Border };
        rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");

        _text.SetDynamicResource(StyleProperty, TextStyles.OutsideText);
        _text.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        _content.Add(_text);
        Grid under = new() { HeightRequest = Metrics.ReadBox.TextBottom, InputTransparent = true };
        AutomationProperties.SetIsInAccessibleTree(under, false);
        _content.Add(under, 0, 1);
        _scroller = new Scroller(this) { Orientation = ScrollOrientation.Vertical, StyleClass = [ControlClasses.NoStop], Content = _content };

        // Never the scroller's own colour: the backend gives it to all of GTK's scroller, which then paints 40 px at each end over the text while there is more that way.
        Grid ground = new() { Children = { _scroller } };
        ground.SetDynamicResource(BackgroundColorProperty, "Color.TermBg");
        _scroller.Scrolled += (_, _) => Moved?.Invoke();
        _scroller.SizeChanged += (_, _) => Moved?.Invoke();
        _text.MeasureInvalidated += (_, _) => _scroller.Forget();
        Content = new VerticalStackLayout { Children = { top, rule, ground } };
        DesignId.SetId(this, designId);
        AutomationProperties.SetIsInAccessibleTree(this, true);
        KeyboardStop.SetIsRead(this, true);
        KeyboardStop.SetKeys(this, HandleKey);
    }

    /// <summary>What shows through it changed: it was scrolled or laid out.</summary>
    public event Action? Moved;

    /// <summary>Copy is a stop in it: its ring is not there while that has the keyboard.</summary>
    bool IHoldsStops.HoldsStops => _copy.IsVisible;

    /// <summary>What the content shows through.</summary>
    public View Pane => _scroller;

    bool ISelectionBox.Scrolls => IsScrolling;

    /// <summary>Whose text it is, over it.</summary>
    public SelectableLabel Heading => _heading;

    /// <summary>What its text is drawn in.</summary>
    public SelectableLabel Body => _text;

    public IEnumerable<PartLabel> Texts => _part is { } part && _shown.Text.Length > 0 ? [new PartLabel(part, _text, _shown.Text.Length)] : [];

    (int First, int Last) ISelectionBox.Parts => (_part ?? 0, _part ?? 0);

    bool ISelectionBox.ScrollBy(double x, double y)
    {
        double before = _scroller.ScrollY;
        return ShowFrom(before + y) != before;
    }

    /// <summary>How high all of the content is, laid out as it is.</summary>
    public double ContentHeight { get; private set; }

    /// <summary>Where the content shows from.</summary>
    public double Offset => _scroller.ScrollY;

    /// <summary>There is more than the box shows at once.</summary>
    public bool IsScrolling => ContentHeight > _mostHeight;

    /// <summary>What the user reads and Copy gives: the same string.</summary>
    public string Text => _shown.Text;

    /// <param name="name">What a screen reader is told: never the text itself, which it reads in the box.</param>
    /// <param name="copyName">Says that it is the text as it is shown: codes and marks make it another than what is sent.</param>
    public void Show(string heading, MarkedText text, string name, string copyName, Action<string>? copy)
    {
        _heading.Text = heading;
        _copyText = copy;
        _copy.IsVisible = copy is not null && text.Text.Length > 0;
        SemanticProperties.SetDescription(this, name);
        SemanticProperties.SetDescription(_copy, copyName);
        if (_shown.Text == text.Text && _shown.Marks.SequenceEqual(text.Marks))
        {
            return;
        }

        _shown = text;
        _text.StyleClass = _part is null && ApprovalCardRow.Lines(text.Text) > SelectableLines
            ? [ControlClasses.NoHyphens, ControlClasses.NoStop, ControlClasses.NoSelection] : [ControlClasses.NoHyphens, ControlClasses.NoStop];
        Fill(_text, text);

        // Another text is read from its beginning.
        if (_scroller.ScrollY > 0)
        {
            _ = _scroller.ScrollToAsync(0, 0, false);
        }
    }

    /// <summary>Scrolls so that the content shows from <paramref name="top"/>, or as near as its end lets it; returns from where.</summary>
    public double ShowFrom(double top)
    {
        double to = Math.Clamp(top, 0, Math.Max(0, ContentHeight - _scroller.Height));
        _asked = to;
        if (to != _scroller.ScrollY)
        {
            _ = _scroller.ScrollToAsync(0, to, false);
        }

        return to;
    }

    /// <summary><paramref name="text"/> in a label, with Saffron's marks in the quieter ink.</summary>
    public static void Fill(Label label, MarkedText text)
    {
        if (text.Marks.Count == 0)
        {
            label.FormattedText = null;
            label.Text = text.Text;
            return;
        }

        FormattedString words = new();
        int from = 0;
        foreach (TextMark mark in text.Marks)
        {
            if (mark.Start > from)
            {
                words.Spans.Add(new Span { Text = text.Text[from..mark.Start] });
            }

            Span quiet = new() { Text = text.Text.Substring(mark.Start, mark.Length) };
            quiet.SetDynamicResource(Span.TextColorProperty, "Color.TextSecondary");
            words.Spans.Add(quiet);
            from = mark.Start + mark.Length;
        }

        if (from < text.Text.Length)
        {
            words.Spans.Add(new Span { Text = text.Text[from..] });
        }

        label.FormattedText = words;
    }

    private bool HandleKey(KeyChord chord)
    {
        if (!IsScrolling || chord.Modifiers is not (KeyModifiers.None or KeyModifiers.Primary)
            || (chord.Modifiers == KeyModifiers.Primary && chord.Key is not (KeyboardStop.Home or KeyboardStop.End)))
        {
            return false;
        }

        // Keys can come faster than the scrolls they ask for: each goes on from the last.
        double from = _asked >= 0 && Math.Abs(_asked - _scroller.ScrollY) > 1 && ReferenceEquals(KeyboardStop.Focused, this) ? _asked : _scroller.ScrollY;
        double page = _scroller.Height - CardSight.Edge(_scroller.Height);
        double? to = chord.Key switch
        {
            KeyboardStop.Up => from - Metrics.ReadBox.Step,
            KeyboardStop.Down => from + Metrics.ReadBox.Step,
            KeyboardStop.PageUp => from - page,
            KeyboardStop.PageDown => from + page,
            KeyboardStop.Home => 0,
            KeyboardStop.End => ContentHeight,
            _ => null,
        };
        if (to is not double top)
        {
            return false;
        }

        ShowFrom(top);
        return true;
    }

    /// <summary>The backend measures a scroll view without what it holds: this one is as high as its text, up to the most, and leaves its bar room beside a longer one.</summary>
    private sealed class Scroller(ReadBox box) : ScrollView
    {
        // Thousands of lines take a while to lay out, and the row is measured again for each change on the card.
        private double _measuredAt = -1;

        public void Forget() => _measuredAt = -1;

        protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
        {
            if (double.IsInfinity(widthConstraint) || widthConstraint <= 0)
            {
                return base.MeasureOverride(widthConstraint, heightConstraint);
            }

            if (widthConstraint == _measuredAt)
            {
                return new Size(widthConstraint, Math.Min(box.ContentHeight, box._mostHeight));
            }

            box._content.Padding = Metrics.ReadBox.TextPadding;
            double height = ((IView)box._content).Measure(widthConstraint, double.PositiveInfinity).Height;
            if (height > box._mostHeight)
            {
                box._content.Padding = Metrics.ReadBox.TextPaddingBesideBar;
                height = Math.Max(height, ((IView)box._content).Measure(widthConstraint, double.PositiveInfinity).Height);
            }

            box.ContentHeight = height;
            _measuredAt = widthConstraint;
            _ = base.MeasureOverride(widthConstraint, heightConstraint);
            return new Size(widthConstraint, Math.Min(height, box._mostHeight));
        }
    }
}
