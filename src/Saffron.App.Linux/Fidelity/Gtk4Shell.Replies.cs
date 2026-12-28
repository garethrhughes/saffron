using System.ComponentModel;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Shell;
using Saffron.UI.Threads;

namespace Saffron.App.Linux;

public sealed partial class Gtk4Shell
{
    // The place of Open in browser among the dialog's buttons (ReplyLinkSentences).
    private const int OpenInBrowser = 2;

    /// <summary>Feature 0047, round G: what ReplyMarkdown draws over its reply, opened as a key or a press would.</summary>
    private static async Task ShowPartOfReplyAsync(Page page, FakeWorld world, string fixture)
    {
        world.Start();
        if (page.BindingContext is not ShellViewModel { Workspace: { OpenThread: { } thread } workspace })
        {
            return;
        }

        if (fixture == Fixtures.ReplySite)
        {
            // A link that is in view: the keyboard's focus shows its site at once.
            ContentButton stop = ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<ContentButton>().First(button => button.IsLink && button.IsVisible && Tooltip.GetIsLiteral(button));
            stop.KeyboardFocusVisible = true;
        }
        else if (fixture == Fixtures.ReplyCopied)
        {
            thread.Rows.Rows.OfType<AgentBlockRow>().Last(row => row.Kind == TextBlockKind.Table).IsCopied = true;
        }
        else
        {
            string words = fixture == Fixtures.ReplyLinkFailed ? Fixtures.SheetLink : Fixtures.SheetWarnedLink;
            AgentBlockRow row = thread.Rows.Rows.OfType<AgentBlockRow>().First(row => LinkIn(row, words) is not null);
            row.OpenLink?.Invoke(LinkIn(row, words)!, words);
            if (fixture == Fixtures.ReplyLinkFailed)
            {
                TaskCompletionSource again = new(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnChanged(object? sender, PropertyChangedEventArgs args)
                {
                    if (args.PropertyName == nameof(DialogPresenter.Current) && workspace.Dialogs.Current is not null)
                    {
                        again.TrySetResult();
                    }
                }

                workspace.Dialogs.PropertyChanged += OnChanged;
                workspace.Dialogs.Choose(OpenInBrowser);
                await again.Task;
                workspace.Dialogs.PropertyChanged -= OnChanged;
            }
        }

        await Task.Delay(SettleTime);

        static TextLink? LinkIn(AgentBlockRow row, string words) => row.Block?.Spans.FirstOrDefault(span => span.Text == words)?.Link;
    }
}
