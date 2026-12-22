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

    private sealed class HeadingView : ContentView
    {
        private readonly Label _text = Text(TextStyles.Eyebrow, "Color.TextSecondary");
        private readonly Grid _box;

        public HeadingView()
        {
            SemanticProperties.SetHeadingLevel(_text, SemanticHeadingLevel.Level2);
            _box = new Grid { Padding = Metrics.AllThreads.HeadingPadding, Children = { _text } };
            AllThreadsLine line = [_box];
            Content = line;
        }

        protected override void OnBindingContextChanged()
        {
            base.OnBindingContextChanged();
            AllThreadsHeading? heading = BindingContext as AllThreadsHeading;
            _text.Text = heading?.Text ?? string.Empty;
            DesignId.SetId(_box, heading is null ? null : "h2:" + heading.Name);
        }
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
            foreach (View part in (View[])[_mark, _title, _project, _sentence, _actionText])
            {
                // The buttons say it all; read again part by part it would be heard twice.
                AutomationProperties.SetIsInAccessibleTree(part, false);
            }

            _open = new ContentButton { Variant = ButtonVariant.SidePanelRow, Content = _face };
            Border action = new()
            {
                StrokeThickness = Metrics.AllThreads.ActionBorder,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.AllThreads.ActionRadius },
                Padding = Metrics.AllThreads.ActionPadding,
                Content = _actionText,
            };
            action.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
            _action = new ContentButton { Variant = ButtonVariant.Raised, Content = action };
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
