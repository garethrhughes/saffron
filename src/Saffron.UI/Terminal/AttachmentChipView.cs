using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.UI.Controls;
using Saffron.UI.Design;

namespace Saffron.UI.Terminal;

/// <summary>
/// Terminal lines as a chip (WsTerminal, the composer): the command in Geist Mono, "3 lines from the terminal" in the secondary ink, and on the composer a ×.
/// In a sent message (TerminalMessages, DQ-395) the whole chip is a button that opens the text; a damaged one is not.
/// </summary>
public sealed class AttachmentChipView : ContentView
{
    private const string RemoveText = "×";

    private readonly Label _command = Word(TextStyles.Mono12, "Color.TitleInk");
    private readonly Label _lines = Word(TextStyles.Caption, "Color.TextSecondary");
    private readonly ContentButton _button;
    private readonly bool _isSent;

    // On the composer, the words of a shell's lines, which open them.
    private readonly ContentButton? _open;
    private readonly Label? _shellLines;

    /// <param name="acceptsPress">For the composer's: whether a press on the × counts, as chips move when one goes. Null in a sent message.</param>
    /// <param name="removed">For the composer's: a × was pressed, and what had the keyboard goes with it.</param>
    public AttachmentChipView(Func<bool>? acceptsPress = null, Action? removed = null)
    {
        _isSent = removed is null;
        Border chip = new()
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Terminal.ChipRadius },
            Padding = _isSent ? Metrics.Terminal.SentChipPadding : Metrics.Terminal.ChipPadding,
            HorizontalOptions = LayoutOptions.Start,
        };
        chip.SetDynamicResource(BackgroundColorProperty, "Color.SurfaceRaised");
        HorizontalStackLayout words = new() { Spacing = Metrics.Terminal.ChipGap, Children = { _command, _lines } };
        chip.Content = words;
        if (_isSent)
        {
            // The fill would hide the button's own hover, so it is the button's.
            _button = new ContentButton { Variant = ButtonVariant.Raised, HorizontalOptions = LayoutOptions.Start, Content = chip };
            Content = _button;
            return;
        }

        _button = new ContentButton
        {
            Variant = ButtonVariant.Segment,
            VerticalOptions = LayoutOptions.Center,
            AcceptsPointerPress = acceptsPress,
            Content = new ContentView { Padding = Metrics.Terminal.ChipRemovePadding, Content = Word(TextStyles.Caption, "Color.TitleInk", RemoveText) },
        };
        _button.Clicked += (_, _) => removed!();
        words.Children.Add(_button);
        _shellLines = Word(TextStyles.Caption, "Color.TitleInk");
        _open = new ContentButton { Variant = ButtonVariant.Segment, VerticalOptions = LayoutOptions.Center, AcceptsPointerPress = acceptsPress, Content = _shellLines, IsVisible = false };
        DesignId.SetId(_open, "button:shell lines");
        words.Children.Insert(0, _open);
        AutomationProperties.SetIsInAccessibleTree(this, true);
        Content = chip;
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        switch (BindingContext)
        {
            case AttachmentChip chip:
                Show(chip.Command, chip.Lines, chip.Tooltip);
                _button.Command = chip.RemoveCommand;
                if (chip.OpenCommand is not null)
                {
                    // The quiet word beside the first one; alone, it is the button.
                    _shellLines!.Text = chip.Command.Length > 0 ? chip.Command : chip.Lines;
                    _command.IsVisible = false;
                    _lines.IsVisible = chip.Command.Length > 0;
                    _open!.IsVisible = true;
                    _open.Command = chip.OpenCommand;
                    SemanticProperties.SetDescription(_open, chip.AccessibleName);
                }

                SemanticProperties.SetDescription(this, chip.AccessibleName);
                SemanticProperties.SetDescription(_button, chip.RemoveName);
                DesignId.SetId(_button, "button:Remove attachment");
                break;
            case SentAttachmentChip sent:
                Show(sent.Command, sent.Lines, sent.Tooltip);
                _button.Command = sent.OpenCommand;
                _button.IsEnabled = sent.IsReadable;
                SemanticProperties.SetDescription(_button, sent.AccessibleName);
                DesignId.SetId(_button, "button:attachment");
                break;
            default:
                _button.Command = null;
                break;
        }
    }

    private void Show(string command, string lines, string tooltip)
    {
        _command.Text = command;
        _command.IsVisible = command.Length > 0;
        _lines.Text = lines;
        Tooltip.SetText(_isSent ? _button : _command, tooltip);
    }

    private static Label Word(string style, string role, string text = "")
    {
        Label label = new() { Text = text, VerticalOptions = LayoutOptions.Center };
        label.SetDynamicResource(StyleProperty, style);
        label.SetDynamicResource(Label.TextColorProperty, role);
        return label;
    }
}

/// <summary>A sent message's attachments, one under another.</summary>
public sealed class SentAttachmentsView : VerticalStackLayout
{
    public SentAttachmentsView()
    {
        Spacing = Metrics.Terminal.ProblemGap;
        IsVisible = false;
        BindableLayout.SetItemTemplate(this, new DataTemplate(static () => new AttachmentChipView()));
    }

    public void Show(IReadOnlyList<SentAttachmentChip>? chips)
    {
        IsVisible = chips is { Count: > 0 };
        BindableLayout.SetItemsSource(this, IsVisible ? chips : null);
    }
}
