using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Workspace;

/// <summary>All threads' two line views (WsAll), built in code and bound by hand: each is pooled and shown again as the list scrolls.</summary>
public sealed class AllThreadsRowTemplate : IVirtualRowTemplate
{
    private static readonly object HeadingKey = new();
    private static readonly object ThreadKey = new();

    public static AllThreadsRowTemplate Instance { get; } = new();

    public object KeyOf(object row) => row is AllThreadsHeading ? HeadingKey : ThreadKey;

    public View Create(object key) => ReferenceEquals(key, HeadingKey) ? new HeadingView() : new ThreadRowView();

    private static Label Text(string style, string role)
    {
        Label label = new() { LineBreakMode = LineBreakMode.TailTruncation };
        label.SetDynamicResource(VisualElement.StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, role);
        return label;
    }

    /// <summary>The bordered button of a line, around <paramref name="text"/>, which the button itself says to a screen reader.</summary>
    private static ContentButton Action(Label text)
    {
        AutomationProperties.SetIsInAccessibleTree(text, false);
        Border border = new()
        {
            StrokeThickness = Metrics.AllThreads.ActionBorder,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.AllThreads.ActionRadius },
            Padding = Metrics.AllThreads.ActionPadding,
            Content = text,
        };
        border.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        return new ContentButton { Variant = ButtonVariant.Raised, Content = border };
    }

    /// <summary>A group's heading; the queue's has the link Resume at the right of its line while any of its threads is paused (AC-18; DQ-269).</summary>
    internal sealed class HeadingView : ContentView
    {
        private readonly Label _text = Text(TextStyles.Eyebrow, "Color.TextSecondary");
        private readonly Grid _box;
        private readonly ContentButton _resume;
        private AllThreadsHeading? _heading;

        public HeadingView()
        {
            SemanticProperties.SetHeadingLevel(_text, SemanticHeadingLevel.Level2);
            _box = new Grid { Padding = Metrics.AllThreads.HeadingPadding, Children = { _text } };
            Label resume = Text(TextStyles.CaptionMedium, "Color.TitleInk");
            resume.Text = AllThreadsSentences.Resume;
            resume.TextDecorations = TextDecorations.Underline;
            AutomationProperties.SetIsInAccessibleTree(resume, false);
            _resume = new ContentButton { Variant = ButtonVariant.Link, Content = resume, IsVisible = false };
            SemanticProperties.SetDescription(_resume, AllThreadsSentences.ResumeName);
            DesignId.SetId(_resume, "button:" + AllThreadsSentences.ResumeName);
            AllThreadsLine line = [_box, _resume];
            Content = line;
        }

        /// <summary>The heading drawn; null for a view that waits to be used again.</summary>
        public AllThreadsHeading? Heading => _heading;

        /// <summary>Resume, drawn only while the heading's threads are paused.</summary>
        public ContentButton ResumeButton => _resume;

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_heading is not null)
            {
                _heading.PropertyChanged -= OnHeadingChanged;
            }

            _heading = BindingContext as AllThreadsHeading;
            _text.Text = _heading?.Text ?? string.Empty;
            DesignId.SetId(_box, _heading is null ? null : "h2:" + _heading.Name);
            _resume.Command = _heading?.ResumeCommand;
            _resume.AcceptsPointerPress = _heading is { } drawn ? drawn.AcceptsPointerPress : null;
            _resume.IsVisible = _heading?.IsPaused == true;
            if (_heading is not null)
            {
                _heading.PropertyChanged += OnHeadingChanged;
            }
        }

        private void OnHeadingChanged(object? sender, PropertyChangedEventArgs args) => _resume.IsVisible = _heading?.IsPaused == true;
    }

    /// <summary>
    /// A thread's row: a button over the whole row that opens the thread, and the row's one action as a second button beside it
    /// (AC-12). Both take Tab, Enter and Space, and both are named with the thread's title.
    /// </summary>
    internal sealed class ThreadRowView : ContentView
    {
        private readonly StatusMark _mark = new() { GlyphSize = Metrics.AllThreads.MarkSlot };
        private readonly Label _title = Text(TextStyles.BodyMedium, "Color.TitleInk");
        private readonly Label _project = Text(TextStyles.Body, "Color.TextPrimary");
        private readonly Label _sentence = Text(TextStyles.Caption, "Color.TextSecondary");
        private readonly Label _actionText = Text(TextStyles.CaptionMedium, "Color.TitleInk");
        private readonly AllThreadsRowFace _face;
        private readonly ContentButton _open;
        private readonly ContentButton _action;
        private AllThreadsThread? _thread;

        public ThreadRowView()
        {
            _face = [_mark, _title, _project, _sentence];
            foreach (View part in (View[])[_mark, _title, _project, _sentence])
            {
                // The buttons say it all; read again part by part it would be heard twice.
                AutomationProperties.SetIsInAccessibleTree(part, false);
            }

            _open = new ContentButton { Variant = ButtonVariant.SidePanelRow, Content = _face };
            _action = Action(_actionText);
            BoxView rule = new() { HeightRequest = Metrics.AllThreads.RowRule };
            rule.SetDynamicResource(BoxView.ColorProperty, "Color.BorderLight");
            AutomationProperties.SetIsInAccessibleTree(rule, false);
            Content = new AllThreadsLine { Face = _face, Children = { rule, _open, _action } };
        }

        /// <summary>The thread drawn; null for a view that waits to be used again.</summary>
        public AllThreadsThread? Thread => _thread;

        /// <summary>The button over the whole row, which opens the thread.</summary>
        public ContentButton OpenButton => _open;

        /// <summary>The row's one action.</summary>
        public ContentButton ActionButton => _action;

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            if (_thread is not null)
            {
                _thread.PropertyChanged -= OnThreadChanged;
            }

            _thread = BindingContext as AllThreadsThread;
            _open.Command = _thread?.OpenCommand;
            _action.Command = _thread?.ActCommand;
            _action.AcceptsPointerPress = _thread is { } drawn ? drawn.AcceptsPointerPress : null;
            if (_thread is not null)
            {
                _thread.PropertyChanged += OnThreadChanged;
                Draw(_thread);
            }
        }

        private void OnThreadChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (_thread is { } thread)
            {
                Draw(thread);
            }
        }

        // Setting a value a property already has does nothing, so each change redraws only what it changed.
        private void Draw(AllThreadsThread thread)
        {
            _mark.Kind = thread.Mark;
            _face.MarkSlot = thread.Mark == StatusMarkKind.NeedsYou ? Metrics.AllThreads.DiamondSlot : Metrics.AllThreads.MarkSlot;
            _title.Text = thread.Title;
            _project.Text = thread.Project;
            _sentence.Text = thread.Sentence;
            _actionText.Text = thread.ActionText;
            SemanticProperties.SetDescription(_open, thread.AccessibleName);
            SemanticProperties.SetDescription(_action, thread.ActionLabel);
            DesignId.SetId(_mark, "mark:" + thread.Title);
            DesignId.SetId(_open, "row:" + thread.Title);
            DesignId.SetId(_action, "action:" + thread.Title);
            DesignId.SetId(_sentence, "sentence:" + thread.Title);
        }
    }
}
