using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Saffron.Contracts.Shells;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Threads;
using Path = Microsoft.Maui.Controls.Shapes.Path;

namespace Saffron.UI.Terminal;

/// <summary>What Saffron has to say of the shells. Not a record: one would print a refused command into whatever writes it down.</summary>
/// <param name="warns">Something went wrong, or runs on; otherwise it is a limit or a refusal, and nothing happened.</param>
/// <param name="shell">The shell it is about; null for the commands' place, and for one that is in no place.</param>
/// <param name="copy">The command that couldn't be put on a prompt, for Copy.</param>
public sealed class ShellNotice(string text, bool warns, ShellId? shell = null, string? copy = null)
{
    public string Text { get; } = text;

    public bool Warns { get; } = warns;

    public ShellId? Shell { get; } = shell;

    public string? Copy { get; } = copy;
}

/// <summary>
/// A notice under a place's heading (TerminalDrawer, DQ-404, DQ-410): over the text, never on it, where a program could draw the same. It asks nothing. When it goes with the keys on it,
/// they go to <paramref name="aside"/>, never to a shell (infosec, IS-10).
/// </summary>
/// <param name="copy">Copy, for a command that was refused; null where none is.</param>
/// <param name="dismiss">The ×; null for a notice that stays while it is true.</param>
public sealed class ShellNoticeView : ContentView
{
    private readonly Path _mark = new() { VerticalOptions = LayoutOptions.Center, InputTransparent = true };
    private readonly Label _text = new() { VerticalOptions = LayoutOptions.Center };
    private readonly ContentButton? _copy;
    private readonly Action _aside;

    public ShellNoticeView(Action aside, Action? copy = null, Action? dismiss = null)
    {
        _aside = aside;
        IsVisible = false;
        Margin = Metrics.Terminal.NoticeMargin;
        Icon.SetSize(_mark, Metrics.Terminal.NoticeMark);
        Icon.SetStrokeWidth(_mark, Metrics.Terminal.NoticeMarkStroke);
        AutomationProperties.SetIsInAccessibleTree(_mark, false);
        _text.SetDynamicResource(StyleProperty, TextStyles.RefusalWrap);
        _text.SetDynamicResource(Label.TextColorProperty, "Color.TextPrimary");
        Grid row = new()
        {
            ColumnSpacing = Metrics.Terminal.NoticeGap,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
        };
        row.Add(_mark);
        row.Add(_text, 1);
        if (copy is not null)
        {
            row.Add(_copy = CopyButton(copy), 2);
        }

        if (dismiss is not null)
        {
            row.Add(CloseButton(dismiss), 3);
        }

        Border face = new()
        {
            StrokeThickness = Metrics.Terminal.Border,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Terminal.NoticeRadius },
            Padding = Metrics.Terminal.NoticePadding,
            Content = row,
        };
        face.SetDynamicResource(BackgroundColorProperty, "Color.Surface");
        face.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        DesignId.SetId(face, "div:shell-notice");
        Content = face;
    }

    /// <summary>Shows it, or nothing.</summary>
    public void Show(ShellNotice? notice)
    {
        if (notice is null)
        {
            if (IsVisible && KeyboardFocus.IsIn(this))
            {
                _aside();
            }

            IsVisible = false;
            return;
        }

        Icon.SetData(_mark, notice.Warns ? IconPaths.Warn : IconPaths.Info);
        _mark.SetDynamicResource(Shape.StrokeProperty, notice.Warns ? "Color.Warn" : "Color.TextSecondary");
        _text.Text = notice.Text;
        _copy?.IsVisible = notice.Copy is not null;
        IsVisible = true;
    }

    private static ContentButton CopyButton(Action copy)
    {
        Label word = new() { Text = ShellSentences.Copy };
        word.SetDynamicResource(StyleProperty, TextStyles.Caption);
        word.SetDynamicResource(Label.TextColorProperty, "Color.TitleInk");
        Border face = new()
        {
            StrokeThickness = Metrics.Terminal.Border,
            StrokeShape = new RoundRectangle { CornerRadius = Metrics.Terminal.SmallButtonRadius },
            Padding = Metrics.Terminal.RunAgainPadding,
            Content = word,
        };
        face.SetDynamicResource(Border.StrokeProperty, "Color.BorderColor");
        return Button(face, ShellSentences.Copy, "button:Copy command", copy);
    }

    private static ContentButton CloseButton(Action dismiss)
    {
        Path cross = new() { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        Icon.SetSize(cross, Metrics.Terminal.ShellTabClose);
        Icon.SetStrokeWidth(cross, Metrics.Terminal.ShellTabCloseStroke);
        Icon.SetData(cross, IconPaths.Cross);
        cross.SetDynamicResource(Shape.StrokeProperty, "Color.TextSecondary");
        return Button(
            new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = Metrics.Terminal.SmallButtonRadius },
                WidthRequest = Metrics.Terminal.ShellTabCloseHit,
                HeightRequest = Metrics.Terminal.ShellTabCloseHit,
                Content = cross,
            },
            ShellSentences.CloseNotice,
            "button:Close this notice",
            dismiss);
    }

    private static ContentButton Button(View face, string name, string id, Action act)
    {
        ContentButton button = new() { Variant = ButtonVariant.Segment, VerticalOptions = LayoutOptions.Center, Content = face };
        button.Clicked += (_, _) => act();
        SemanticProperties.SetDescription(button, name);
        DesignId.SetId(button, id);
        return button;
    }
}
