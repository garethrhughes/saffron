using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Selecting;

namespace Saffron.UI.Threads;

/// <summary>Feature 0008's rows as the designer answered DQ-86 and DQ-75: the returned block and the two dividers.</summary>
public sealed partial class TranscriptRowTemplate
{
    /// <summary>The design id of the returned block's box (ThreadReturned's section "Returned").</summary>
    public const string ReturnedBlockId = "section:Returned";

    /// <summary>The design id of a one_of value's mark, compared with ThreadReturned's cross.</summary>
    public const string ReturnedMarkId = "svg:returned-mark";

    /// <summary>The design id of the { } JSON toggle.</summary>
    public const string JsonToggleId = "button:{ } JSON";

    /// <summary>One returned field as the returned block draws it, for the Stages detail's Result tab (feature 0018, AC-6).</summary>
    internal static Grid ReturnedFieldView(ReturnedFieldRow field) => ReturnedRowView.FieldView(field, texts: null);

    /// <summary>
    /// The returned block (ThreadReturned): a box on surface-alt, the full width of the transcript. Its header row is
    /// "RETURNED", the field count and the { } JSON toggle at the right; then one row per field, its name in Geist Mono 12
    /// secondary in a 150 column and its value in 13.5 body text: a one_of value's mark and word in its meaning's ink, a
    /// number or boolean and paths in Geist Mono 12.5, a list one item per line, an object one line each with its names
    /// secondary; None and Not returned in secondary ink. The toggle swaps the rows for the raw JSON in Geist Mono 12.5,
    /// read-only. Nothing scrolls or is cut: the text wraps.
    /// </summary>
    private sealed class ReturnedRowView : SaidView
    {
        private readonly ContentButton _toggle;
        private readonly VerticalStackLayout _fields = new() { Spacing = 0 };
        private readonly Label _toggleLabel = new() { Text = ReturnedSentences.JsonToggle, VerticalOptions = LayoutOptions.Center };
        private readonly Border _toggleFace;
        private readonly ContentView _jsonBox;
        private readonly SelectableLabel _json;
        private ReturnedRow? _row;

        public ReturnedRowView()
        {
            SelectableLabel title = Part(ReturnedTexts.TitlePart, Said(TextStyles.Eyebrow, "Color.TextSecondary"));
            SelectableLabel count = Part(ReturnedTexts.CountPart, Said(TextStyles.Caption, "Color.TextSecondary"));
            title.VerticalOptions = count.VerticalOptions = LayoutOptions.Center;
            _toggleLabel.SetDynamicResource(StyleProperty, TextStyles.ReturnedToggle);
            _toggleFace = new()
            {
                StrokeThickness = Metrics.ReturnedBlock.ToggleBorder,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ReturnedBlock.ToggleRadius },
                Padding = Metrics.ReturnedBlock.TogglePadding,
                Content = _toggleLabel,
            };
            _toggle = new ContentButton { Variant = ButtonVariant.SmallToggle, VerticalOptions = LayoutOptions.Center, Content = _toggleFace };
            DesignId.SetId(_toggle, JsonToggleId);

            Grid header = new()
            {
                Padding = Metrics.ReturnedBlock.HeaderPadding,
                ColumnSpacing = Metrics.ReturnedBlock.HeaderGap,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            };
            header.Add(title, 0, 0);
            header.Add(count, 1, 0);
            header.Add(_toggle, 3, 0);

            // DQ-100: one colour, Saffron's own 2-space pretty-printing; a long string breaks anywhere it must, so the block
            // never scrolls or cuts.
            _json = Drawn(ReturnedTexts.JsonPart, Text(TextStyles.Code, "Color.TextPrimary", inThread: true));
            _json.LineBreakMode = LineBreakMode.CharacterWrap;
            _jsonBox = new ContentView { Padding = Metrics.ReturnedBlock.JsonPadding, Content = _json, IsVisible = false };
            Border box = new()
            {
                StrokeThickness = Metrics.ReturnedBlock.Border,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.ReturnedBlock.Radius },
                Padding = 0,
                Content = new VerticalStackLayout { Spacing = 0, Children = { header, Rule("Color.BorderColor"), _fields, _jsonBox } },
            };
            box.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            box.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceAlt");
            DesignId.SetId(box, ReturnedBlockId);
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;
            Content = box;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_row is not null)
            {
                _row.PropertyChanged -= OnRowChanged;
            }

            ReturnedRow? row = _row = BindingContext as ReturnedRow;
            if (row is not null)
            {
                row.PropertyChanged += OnRowChanged;
            }

            _toggle.Command = row?.ToggleJsonCommand;
            _fields.Children.Clear();
            List<SelectableLabel> texts = [];
            for (int index = 0; index < (row?.Fields.Count ?? 0); index++)
            {
                if (index > 0)
                {
                    _fields.Children.Add(Rule("Color.BorderLight"));
                }

                _fields.Children.Add(FieldView(row!.Fields[index], texts));
            }

            DrawnFrom(ReturnedTexts.Fields, texts);

            SemanticProperties.SetDescription(this, row?.AccessibleName);
            ShowJson();
            Say(row);
        }

        private void OnRowChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(ReturnedRow.ShowsJson))
            {
                ShowJson();
            }
        }

        private void ShowJson()
        {
            bool json = _row?.ShowsJson == true;
            _fields.IsVisible = !json;
            _jsonBox.IsVisible = _json.IsVisible = json;

            // On, the Changes button's open look (DQ-100): an accent border and title-ink words.
            _toggleFace.SetDynamicResource(Border.StrokeProperty, json ? "Color.Accent" : "Color.BorderColor");
            _toggleLabel.SetDynamicResource(Label.TextColorProperty, json ? "Color.TitleInk" : "Color.TextSecondary");
            SemanticProperties.SetDescription(_toggle, _row?.ToggleName ?? ReturnedSentences.JsonName);
        }

        private static BoxView Rule(string role)
        {
            BoxView rule = new() { HeightRequest = Metrics.ReturnedBlock.Rule, InputTransparent = true };
            rule.SetDynamicResource(BoxView.ColorProperty, role);
            return rule;
        }

        /// <param name="texts">Takes its labels in the order they are read, one for each part of the field's text; null where each selects by itself.</param>
        public static Grid FieldView(ReturnedFieldRow field, List<SelectableLabel>? texts)
        {
            // A name longer than its column wraps: cut, a part of what a card asks about would never be shown (infosec M-4 over feature 0044).
            Label name = texts is null ? new Label { StyleClass = [ControlClasses.NoHyphens] }
                : Added(new SelectableLabel { IsPartOfSelection = true, StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop] }, texts);
            (name.Text, name.LineBreakMode, name.Margin) = (field.Name, LineBreakMode.CharacterWrap, new Thickness(0, Metrics.ReturnedBlock.NameTop, 0, 0));
            name.SetDynamicResource(StyleProperty, TextStyles.Mono12Wrap);
            name.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            Grid grid = new()
            {
                Padding = Metrics.ReturnedBlock.FieldPadding,
                ColumnSpacing = Metrics.ReturnedBlock.ColumnGap,
                ColumnDefinitions = [new ColumnDefinition(Metrics.ReturnedBlock.NameColumn), new ColumnDefinition(GridLength.Star)],
            };
            grid.Add(name, 0, 0);
            grid.Add(ValueView(field, texts), 1, 0);
            return grid;
        }

        private static SelectableLabel Added(SelectableLabel label, List<SelectableLabel>? texts)
        {
            texts?.Add(label);
            return label;
        }

        private static View ValueView(ReturnedFieldRow field, List<SelectableLabel>? texts)
        {
            if (field.Placeholder is { } placeholder)
            {
                Label shown = Added(Text(TextStyles.ReturnedValue, "Color.TextSecondary", texts is not null), texts);
                shown.Text = placeholder;
                return shown;
            }

            switch (field.Kind)
            {
                case ReturnedValueKind.Status:
                    return StatusView(field, texts);
                case ReturnedValueKind.Objects when field.Objects is { } objects:
                    return Stack(0, objects.Select(line => ObjectLine(line, texts)));
                case ReturnedValueKind.Paths when field.Links.Count > 0:
                    // AC-7: each path is a link that opens it read-only in Saffron.
                    return Stack(Metrics.ReturnedBlock.LineGap, [
                        .. field.Links.Select(link => (View)PathLinkButton.Create(link.Path, link.OpenCommand, texts is null ? new Label() : Added(Said(), texts))),
                        .. field.LinesAfterLinks.Select(line => (View)Line(TextStyles.ReturnedValue, line, texts))]);
                case ReturnedValueKind.Paths:
                    return Stack(Metrics.ReturnedBlock.LineGap, field.Lines.Select(line => Line(TextStyles.ReturnedMono, line, texts)));
                case ReturnedValueKind.Value:
                    // Feature 0034, AC-7: the acceptance card's source sentence is a command's note.
                    return Stack(0, [.. NoteOf(field, texts), .. field.Lines.Select(line => Line(TextStyles.ReturnedMono, line, texts))]);
                default:
                    return Stack(0, [.. NoteOf(field, texts), .. field.Lines.Select(line => Line(TextStyles.ReturnedValue, line, texts))]);
            }
        }

        private static VerticalStackLayout Stack(double spacing, IEnumerable<View> lines)
        {
            VerticalStackLayout stack = new() { Spacing = spacing };
            foreach (View line in lines)
            {
                stack.Children.Add(line);
            }

            return stack;
        }

        /// <summary>A field's note, in the secondary ink above its lines (review of c90393f, M2); none when it has none.</summary>
        private static IEnumerable<View> NoteOf(ReturnedFieldRow field, List<SelectableLabel>? texts)
        {
            if (field.Note is not { } note)
            {
                yield break;
            }

            SelectableLabel label = Line(TextStyles.ReturnedValue, note, texts);
            label.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
            yield return label;
        }

        private static SelectableLabel Line(string style, string text, List<SelectableLabel>? texts)
        {
            SelectableLabel label = Added(Text(style, "Color.TextPrimary", texts is not null), texts);
            label.LineBreakMode = LineBreakMode.CharacterWrap;
            label.Text = text;
            return label;
        }

        /// <summary>A one_of value: its meaning's mark, 7 before the word in Geist Mono 12.5, both in the meaning's ink.</summary>
        private static HorizontalStackLayout StatusView(ReturnedFieldRow field, List<SelectableLabel>? texts)
        {
            SelectableLabel word = Added(Text(TextStyles.ReturnedMono, field.ColourRole, texts is not null), texts);
            word.Text = field.Lines.Count > 0 ? field.Lines[0] : string.Empty;
            word.VerticalOptions = LayoutOptions.Center;
            HorizontalStackLayout value = new() { Spacing = Metrics.ReturnedBlock.MarkGap, HorizontalOptions = LayoutOptions.Start };
            if (field.Mark != StatusMarkKind.None)
            {
                StatusMark mark = new() { Kind = field.Mark, GlyphSize = Metrics.ReturnedBlock.MarkSize, VerticalOptions = LayoutOptions.Center };
                AutomationProperties.SetIsInAccessibleTree(mark, false);
                DesignId.SetId(mark, ReturnedMarkId);
                value.Children.Add(mark);
            }

            value.Children.Add(word);
            return value;
        }

        /// <summary>One object: "severity: high · file: src/a.ts", the names and dots secondary, a literal value in Geist Mono 12.5.</summary>
        private static SelectableLabel ObjectLine(IReadOnlyList<ReturnedPair> pairs, List<SelectableLabel>? texts)
        {
            SelectableLabel label = Added(Text(TextStyles.ReturnedValue, "Color.TextPrimary", texts is not null), texts);
            FormattedString line = new();
            for (int index = 0; index < pairs.Count; index++)
            {
                ReturnedPair pair = pairs[index];
                if (index > 0)
                {
                    line.Spans.Add(Secondary(" · "));
                }

                if (pair.Name.Length > 0)
                {
                    line.Spans.Add(Secondary(pair.Name + ":"));
                    line.Spans.Add(new Span { Text = " " });
                }

                Span value = new() { Text = pair.Value };
                if (pair.Literal)
                {
                    value.FontFamily = Fonts.GeistMono400;
                    value.FontSize = Metrics.ReturnedBlock.MonoSize;
                }

                line.Spans.Add(value);
            }

            label.FormattedText = line;
            return label;

            static Span Secondary(string text)
            {
                Span span = new() { Text = text };
                span.SetDynamicResource(Span.TextColorProperty, "Color.TextSecondary");
                return span;
            }
        }
    }

    /// <summary>
    /// A divider line (States, DQ-33; ThreadReturned; ChangesPanel, DQ-75): an icon, the words, a 1px border-color rule and
    /// the time in Geist Mono 11 at the right, 8 apart, 12px in <paramref name="role"/>'s ink, the time in secondary.
    /// </summary>
    private static Grid DividerLine(Microsoft.Maui.Controls.Shapes.Path icon, IReadOnlyList<View> words, Label time, string? ruleId = null)
    {
        BoxView rule = new() { HeightRequest = Metrics.RetriedRow.Rule, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
        rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderColor");
        if (ruleId is not null)
        {
            DesignId.SetId(rule, ruleId);
        }

        time.VerticalOptions = LayoutOptions.Center;
        time.SetDynamicResource(VisualElement.StyleProperty, TextStyles.Mono11);
        time.SetDynamicResource(Label.TextColorProperty, "Color.TextSecondary");
        Grid line = new() { ColumnSpacing = Metrics.RetriedRow.Gap };
        line.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        line.Add(icon, 0, 0);
        foreach (View word in words)
        {
            line.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            line.Add(word, line.ColumnDefinitions.Count - 1, 0);
        }

        line.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        line.Add(rule, line.ColumnDefinitions.Count - 1, 0);
        line.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        line.Add(time, line.ColumnDefinitions.Count - 1, 0);
        return line;
    }

    private static SelectableLabel DividerWords(string role)
    {
        SelectableLabel words = Said(TextStyles.Caption, role);
        words.VerticalOptions = LayoutOptions.Center;
        return words;
    }

    /// <summary>A name or a time in a divider, in Geist Mono 11.</summary>
    private static SelectableLabel DividerMono()
    {
        SelectableLabel mono = Said(TextStyles.Mono11, "Color.TextSecondary");
        mono.VerticalOptions = LayoutOptions.Center;
        return mono;
    }

    private static SelectableLabel OnOneLine(SelectableLabel words)
    {
        (words.LineBreakMode, words.MaxLines) = (LineBreakMode.TailTruncation, 1);
        return words;
    }

    /// <summary>Asked again (ThreadReturned): the Retried divider's look with the sentence in place of "Retried".</summary>
    private sealed class AskedAgainRowView : SaidView
    {
        public AskedAgainRowView()
        {
            Microsoft.Maui.Controls.Shapes.Path icon = TranscriptIcon(IconPaths.Retry, Metrics.RetriedRow.IconSize, Metrics.RetriedRow.IconStroke, "Color.TextSecondary");
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;
            Content = DividerLine(icon, [Part(DividerTexts.Words, DividerWords("Color.TextSecondary"))], Part(DividerTexts.Time, Said()));
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            AskedAgainRow? row = BindingContext as AskedAgainRow;
            SemanticProperties.SetDescription(this, row?.AccessibleName);
            Say(row);
        }
    }

    /// <summary>
    /// A connection, or some of its tools, a turn went without (ConnectionsUse, "When one is left out"): as the row below, with the link to where it is put right. A
    /// sentence too long for the line takes the rule's room and wraps: its reason is never cut.
    /// </summary>
    private sealed class ConnectionLeftOutRowView : SaidView
    {
        private const int TextColumn = 1;
        private const int RuleColumn = 3;

        private readonly SelectableLabel _text;
        private readonly LinkFace _open = new(TextStyles.CaptionMedium);
        private readonly ContentButton _openButton;
        private readonly SelectableLabel _time;
        private readonly Grid _line;
        private readonly View _icon;
        private double _whole;

        public ConnectionLeftOutRowView()
        {
            _text = Part(DividerTexts.Words, DividerWords("Color.Warn"));
            _time = Part(DividerTexts.Time, Said());
            _text.LineBreakMode = LineBreakMode.CharacterWrap;
            _text.StyleClass = [ControlClasses.NoHyphens, ControlClasses.NoStop];
            _openButton = new ContentButton { Variant = ButtonVariant.Link, Content = _open };
            _icon = TranscriptIcon(IconPaths.Warn, Metrics.NotRecordedRow.IconSize, Metrics.NotRecordedRow.IconStroke, "Color.Warn");
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;
            Content = _line = DividerLine((Microsoft.Maui.Controls.Shapes.Path)_icon, [_text, _openButton], _time);
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            ConnectionLeftOutRow? row = BindingContext as ConnectionLeftOutRow;
            _open.Text = row?.LinkText ?? string.Empty;
            _openButton.Command = row?.OpenCommand;
            _openButton.IsVisible = row?.OpenCommand is not null;
            SemanticProperties.SetDescription(_openButton, row?.LinkName);
            SemanticProperties.SetDescription(this, row?.AccessibleName);
            _whole = 0;
            Say(row);
        }

        protected override Size MeasureOverride(double widthConstraint, double heightConstraint)
        {
            if (!double.IsInfinity(widthConstraint))
            {
                Fit(widthConstraint - Padding.HorizontalThickness);
            }

            return base.MeasureOverride(widthConstraint, heightConstraint);
        }

        private void Fit(double width)
        {
            if (_whole <= 0)
            {
                _whole = ((View[])[_icon, _text, _openButton, _time]).Sum(part => Math.Ceiling(((IView)part).Measure(double.PositiveInfinity, double.PositiveInfinity).Width))
                    + ((_line.ColumnDefinitions.Count - 1) * _line.ColumnSpacing);
            }

            bool wraps = _whole + Metrics.RetriedRow.RuleLeast > width;
            GridLength text = wraps ? GridLength.Star : GridLength.Auto;
            if (_line.ColumnDefinitions[TextColumn].Width != text)
            {
                _line.ColumnDefinitions[TextColumn].Width = text;
                _line.ColumnDefinitions[RuleColumn].Width = wraps ? new GridLength(0) : GridLength.Star;

                // Beside a sentence of more lines, what is of one line is beside the first.
                foreach (View part in (View[])[_icon, _openButton, _time])
                {
                    part.VerticalOptions = wraps ? LayoutOptions.Start : LayoutOptions.Center;
                }
            }
        }
    }

    /// <summary>
    /// A turn whose changes weren't recorded (ChangesPanel, DQ-75): the warn triangle and the sentence in warn, Why drawn as
    /// a link (DQ-101), which opens the Changes panel; the rule; the time.
    /// </summary>
    private sealed class ChangesNotRecordedRowView : SaidView
    {
        private readonly LinkFace _why = new() { VerticalOptions = LayoutOptions.Center };
        private readonly ContentButton _whyButton;

        public ChangesNotRecordedRowView()
        {
            _whyButton = new ContentButton { Variant = ButtonVariant.Link, VerticalOptions = LayoutOptions.Center, Content = _why };
            Microsoft.Maui.Controls.Shapes.Path icon = TranscriptIcon(IconPaths.Warn, Metrics.NotRecordedRow.IconSize, Metrics.NotRecordedRow.IconStroke, "Color.Warn");
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;
            Content = DividerLine(icon, [Part(DividerTexts.Words, DividerWords("Color.Warn")), _whyButton], Part(DividerTexts.Time, Said()));
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            ChangesNotRecordedRow? row = BindingContext as ChangesNotRecordedRow;
            _why.Text = row?.WhyLabel ?? string.Empty;
            _whyButton.Command = row?.WhyCommand;
            SemanticProperties.SetDescription(_whyButton, row is null ? null : $"{row.WhyLabel}: open Changes");
            SemanticProperties.SetDescription(this, row?.AccessibleName);
            Say(row);
        }
    }

    /// <summary>A commit (feature 0020, AC-7; DQ-217): the tick in ok, "Committed a1b2c3d" and the first line, the branch in mono, the marks in warn; the rule; the time.</summary>
    private sealed class CommitRowView : SaidView
    {
        private readonly Grid _note;

        public CommitRowView()
        {
            // Cut in the text (DividerTexts); the labels cut only what couldn't be reckoned.
            SelectableLabel firstLine = OnOneLine(Part(DividerTexts.More, DividerWords("Color.TextSecondary")));
            SelectableLabel branch = Part(DividerTexts.Third, DividerMono());
            branch.LineBreakMode = LineBreakMode.MiddleTruncation;
            branch.MaximumWidthRequest = Metrics.CommitRow.BranchMostWidth;
            SelectableLabel marks = Part(DividerTexts.Note, DividerWords("Color.Warn"));
            SelectableLabel time = Part(DividerTexts.Time, DividerMono());
            Microsoft.Maui.Controls.Shapes.Path icon = TranscriptIcon(IconPaths.Check, Metrics.RetriedRow.IconSize, Metrics.RetriedRow.IconStroke, "Color.Ok");
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;

            // The first line takes the room the rest leave and is cut at its end; the branch (at most 200) and the time keep their
            // width, so a long message never pushes them out of the column (reviewer of stream B, Major 3).
            Grid line = new() { ColumnSpacing = Metrics.RetriedRow.Gap };
            View[] parts = [icon, Part(DividerTexts.Words, DividerWords("Color.TitleInk")), firstLine, branch, time];
            foreach (View part in parts)
            {
                line.ColumnDefinitions.Add(new ColumnDefinition(part == firstLine ? GridLength.Star : GridLength.Auto));
                line.Add(part, line.ColumnDefinitions.Count - 1, 0);
            }

            // Under the line, where a Retried divider puts its note: the marks, then the steps-ran summary (AC-7), cut at its end.
            SelectableLabel steps = OnOneLine(Part(DividerTexts.NoteMore, DividerWords("Color.TextSecondary")));
            Grid note = new() { ColumnSpacing = Metrics.RetriedRow.Gap, Margin = new Thickness(Metrics.RetriedRow.NoteIndent, Metrics.RetriedRow.NoteGap, 0, 0) };
            note.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            note.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            note.Add(marks, 0, 0);
            note.Add(steps, 1, 0);
            _note = note;
            Content = new VerticalStackLayout { Children = { line, note } };

            // For the geometry guard of a commit row with its longest content (commit-row-long).
            DesignId.SetId(line, "div:commit row");
            DesignId.SetId(firstLine, "span:commit first line");
            DesignId.SetId(branch, "span:commit branch");
            DesignId.SetId(marks, "span:commit marks");
            DesignId.SetId(time, "span:commit time");
            DesignId.SetId(steps, "span:commit steps");
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            CommitRow? row = BindingContext as CommitRow;
            _note.IsVisible = row is { Marks.Length: > 0 } or { Steps.Length: > 0 };
            SemanticProperties.SetDescription(this, row?.AccessibleName);
            Say(row);
        }
    }

    /// <summary>A push (feature 0035, AC-11; DQ-245): the up arrow in ok, "Pushed to origin as saffron/…", the short commit in mono, the time.</summary>
    private sealed class PushRowView : SaidView
    {
        public PushRowView()
        {
            SelectableLabel pushed = OnOneLine(Part(DividerTexts.Words, DividerWords("Color.TitleInk")));
            SelectableLabel marks = Part(DividerTexts.Note, DividerWords("Color.Warn"));
            Microsoft.Maui.Controls.Shapes.Path icon = TranscriptIcon(IconPaths.Send, Metrics.RetriedRow.IconSize, Metrics.RetriedRow.IconStroke, "Color.Ok");
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;

            // The sentence takes the room the rest leave and is cut at its end, as the commit row's first line is.
            Grid line = new() { ColumnSpacing = Metrics.RetriedRow.Gap };
            View[] parts = [icon, pushed, Part(DividerTexts.More, DividerMono()), Part(DividerTexts.Time, DividerMono())];
            marks.Margin = new Thickness(Metrics.RetriedRow.NoteIndent, Metrics.RetriedRow.NoteGap, 0, 0);
            foreach (View part in parts)
            {
                line.ColumnDefinitions.Add(new ColumnDefinition(part == pushed ? GridLength.Star : GridLength.Auto));
                line.Add(part, line.ColumnDefinitions.Count - 1, 0);
            }

            Content = new VerticalStackLayout { Children = { line, marks } };
            DesignId.SetId(line, "div:push row");
            DesignId.SetId(marks, "span:push marks");
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            PushRow? row = BindingContext as PushRow;
            SemanticProperties.SetDescription(this, row?.AccessibleName);
            Say(row);
        }
    }

    /// <summary>
    /// A pull request opened or taken (feature 0036; DQ-255), drawn as the push row is: the branch mark in ok, the sentence cut at its
    /// end, "draft" when it was opened as one, and the time. Provisional: no frame draws it.
    /// </summary>
    private sealed class PullRequestRowView : SaidView
    {
        public PullRequestRowView()
        {
            SelectableLabel opened = OnOneLine(Part(DividerTexts.Words, DividerWords("Color.TitleInk")));
            Microsoft.Maui.Controls.Shapes.Path icon = TranscriptIcon(IconPaths.Branch, Metrics.RetriedRow.IconSize, Metrics.RetriedRow.IconStroke, "Color.Ok");
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;
            Grid line = new() { ColumnSpacing = Metrics.RetriedRow.Gap };
            View[] parts = [icon, opened, Part(DividerTexts.More, DividerMono()), Part(DividerTexts.Time, DividerMono())];
            foreach (View part in parts)
            {
                line.ColumnDefinitions.Add(new ColumnDefinition(part == opened ? GridLength.Star : GridLength.Auto));
                line.Add(part, line.ColumnDefinitions.Count - 1, 0);
            }

            Content = line;
            DesignId.SetId(line, "div:pull request row");
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            PullRequestRow? row = BindingContext as PullRequestRow;
            SemanticProperties.SetDescription(this, row?.AccessibleName);
            Say(row);
        }
    }

    /// <summary>
    /// What the merge watch came to (feature 0036; DQ-257), drawn as the push row is: the check mark in ok when the worktree was
    /// removed, the warn mark in warn when it was kept, the sentence and the time. Provisional: no frame draws it.
    /// </summary>
    private sealed class MergeOutcomeRowView : SaidView
    {
        private readonly ContentView _mark = new() { VerticalOptions = LayoutOptions.Center };

        public MergeOutcomeRowView()
        {
            SelectableLabel outcome = OnOneLine(Part(DividerTexts.Words, DividerWords("Color.TitleInk")));
            AutomationProperties.SetIsInAccessibleTree(this, true);
            Padding = Metrics.Transcript.RowPadding;
            Grid line = new() { ColumnSpacing = Metrics.RetriedRow.Gap };
            View[] parts = [_mark, outcome, Part(DividerTexts.Time, DividerMono())];
            foreach (View part in parts)
            {
                line.ColumnDefinitions.Add(new ColumnDefinition(part == outcome ? GridLength.Star : GridLength.Auto));
                line.Add(part, line.ColumnDefinitions.Count - 1, 0);
            }

            Content = line;
            DesignId.SetId(line, "div:merge outcome row");
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            MergeOutcomeRow? row = BindingContext as MergeOutcomeRow;
            bool kept = row?.Kept == true;
            _mark.Content = TranscriptIcon(kept ? IconPaths.Warn : IconPaths.Check, Metrics.RetriedRow.IconSize, Metrics.RetriedRow.IconStroke, kept ? "Color.Warn" : "Color.Ok");
            SemanticProperties.SetDescription(this, row?.AccessibleName);
            Say(row);
        }
    }
}
