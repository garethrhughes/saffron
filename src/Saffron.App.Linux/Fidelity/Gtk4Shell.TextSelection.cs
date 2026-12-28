using System.Globalization;
using System.Text.Json;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Windowing;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Infrastructure;
using Saffron.UI.Terminal;
using Saffron.UI.Threads;

namespace Saffron.App.Linux;

/// <summary>
/// The text-selection fixture (feature 0048): the script that drives the window asks for what it can't see, one question at a time, in <c>ask.N</c>, and
/// <c>told.N</c> says where each letter on the screen is, what a screen reader was told, how the card was answered, and how long the UI thread was away.
/// The fixtures of the Changes panel, Stages, a file and a dialog with a field are asked the same way (part 3), of all the window and not of the thread alone;
/// so is that of a blocked agent with much to say (feature 0047, DQ-479).
/// </summary>
public sealed partial class Gtk4Shell
{
    private const uint BeatMilliseconds = 1;

    // Nothing is timed in the places beside the thread, and their fixtures are the geometry's too.
    private const uint PlaceBeatMilliseconds = 50;
    private const int MostPlaces = 400;
    private const string CardAsk = "card:";
    private const string DialogAsk = "dialog:";

    // The button that answered each of the dialogs the drive asked for.
    private static readonly List<int> DialogAnswers = [];

    private static void AnswerTheTextDrive(Page page, Gtk.Window window, FakeWorld world, string? fixture, string directory)
    {
        bool isThread = fixture is Fixtures.TextSelection or Fixtures.TextSelectionLong;
        if (!isThread && fixture is not (Fixtures.ThreadWithChanges or Fixtures.Changes20000Lines or Fixtures.StagesOpen or Fixtures.FileView or Fixtures.WsDonePullRequestToken or Fixtures.RoundsBlockedLong))
        {
            return;
        }

        VirtualList? list = FindTranscript(page) ?? ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<VirtualList>().FirstOrDefault(static any => any.Handler is not null);
        if (list is null)
        {
            return;
        }

        VisualElement place = isThread ? list : page;
        List<string> heard = [];
        Action<string> announce = ScreenReader.Announce;
        ScreenReader.Announce = text =>
        {
            heard.Add(text);
            announce(text);
        };

        int next = 0;
        int grown = 0;
        long last = Environment.TickCount64;
        long away = 0;
        GLib.Functions.TimeoutAdd(GLib.Constants.PRIORITY_DEFAULT, isThread ? BeatMilliseconds : PlaceBeatMilliseconds, () =>
        {
            long now = Environment.TickCount64;
            (away, last) = (Math.Max(away, now - last), now);
            string ask = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"ask.{next}"));
            if (!File.Exists(ask))
            {
                return true;
            }

            switch (File.ReadAllText(ask))
            {
                case "lines":
                    world.Threads.Publish(Fixtures.ScriptedThread, [.. Fixtures.TextSelectionLines]);
                    break;
                case { } card when card.StartsWith(CardAsk, StringComparison.Ordinal):
                    world.Threads.Publish(Fixtures.ScriptedThread, [.. Fixtures.TextSelectionCard(card[CardAsk.Length..])]);
                    break;
                case { } dialog when dialog.StartsWith(DialogAsk, StringComparison.Ordinal):
                    ShowDialog(page, dialog[DialogAsk.Length..]);
                    break;
                case "grow":
                    world.Threads.Publish(Fixtures.ScriptedThread, [.. Fixtures.TextSelectionGrows(grown++)]);
                    break;
                case "paragraphs":
                    world.Threads.Publish(Fixtures.ScriptedThread, [.. Fixtures.TextSelectionParagraphs]);
                    break;
                case "wait":
                    world.Threads.Publish(Fixtures.ScriptedThread, [.. Fixtures.TextSelectionWaits]);
                    break;
                default:
                    break;
            }

            string told = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"told.{next++}"));
            WriteTexts(page, window, list, place, world, heard, away, told + ".new");
            File.Move(told + ".new", told);
            (away, last) = (0, Environment.TickCount64);
            return true;
        });
    }

    // Dialogs whose last button lets something happen, as the app asks them.
    private static void ShowDialog(Page page, string kind)
    {
        DialogRequest request = kind switch
        {
            "link" => new DialogRequest(
                "Open this link?", [], [], [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Copy address", DialogButtonKind.Raised), new DialogButton("Open in browser", DialogButtonKind.Filled)],
                FocusedButton: 0, CancelButton: 0, DialogWidth.Link, Link: new DialogLink("https://docs.example.com/guide?q=1", "docs.example.com", Text: "the guide")),
            "paste" => ShellDialogs.Paste("bash", new ShellPasteAsks("p1", "echo one\necho two\n"), droppedTyping: false),
            _ => new DialogRequest(
                "Push to origin?", [new DialogRun("The branch goes to GitHub, for everyone who can read it.")], [],
                [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Push", DialogButtonKind.Filled)], FocusedButton: 0, CancelButton: 0),
        };
        DialogPresenter presenter = ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<DialogHost>().First().Presenter!;
        _ = TellAsync(presenter.AskAsync(request));

        static async Task TellAsync(Task<DialogAnswer> answer) => DialogAnswers.Add((await answer).Button);
    }

    private static void WriteTexts(Page page, Gtk.Window window, VirtualList list, VisualElement place, FakeWorld world, List<string> heard, long away, string path)
    {
        using FileStream stream = File.Create(path);
        using Utf8JsonWriter json = new(stream);
        json.WriteStartObject();
        json.WriteNumber("away", away);
        json.WriteNumber("answers", world.Threads.Answers.Count + world.Threads.RoundsAnswers.Count + world.Threads.GateAnswers.Count);
        json.WriteStartArray("dialogs");
        foreach (int button in DialogAnswers)
        {
            json.WriteNumberValue(button);
        }

        json.WriteEndArray();
        json.WriteNumber("scroll", list.ScrollY);
        json.WriteNumber("extent", list.Extent);
        json.WriteStartArray("heard");
        foreach (string said in heard)
        {
            json.WriteStringValue(said);
        }

        json.WriteEndArray();
        WriteBox(json, "list", (Gtk.Widget)list.Handler!.PlatformView!, window);
        json.WriteStartObject("ids");
        HashSet<string> written = [];
        foreach (VisualElement part in ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<VisualElement>())
        {
            if (DesignId.GetId(part) is { } id && part.IsVisible && part.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped() && written.Add(id))
            {
                WriteBox(json, id, widget, window);
            }
        }

        json.WriteEndObject();
        json.WriteStartArray("buttons");
        foreach (VisualElement button in ((IVisualTreeElement)place).GetVisualTreeDescendants().OfType<VisualElement>().Where(part => part is ContentButton or Button))
        {
            if (button.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped())
            {
                json.WriteStartObject();
                json.WriteString("name", (button as Button)?.Text ?? SemanticProperties.GetDescription(button));
                json.WriteString("id", DesignId.GetId(button));
                WriteBox(json, "box", widget, window);
                json.WriteEndObject();
            }
        }

        json.WriteEndArray();
        json.WriteStartArray("menu");
        foreach (ContentButton entry in ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<PopupMenuView>().Where(menu => DesignId.GetId(menu) is "menu:Text" or "menu:Dialog text")
            .SelectMany(menu => ((IVisualTreeElement)menu).GetVisualTreeDescendants().OfType<ContentButton>()))
        {
            if (entry.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped())
            {
                json.WriteStartObject();
                json.WriteString("name", SemanticProperties.GetDescription(entry));
                json.WriteBoolean("keys", KeyboardFocus.IsIn(entry));
                WriteBox(json, "box", widget, window);
                json.WriteEndObject();
            }
        }

        json.WriteEndArray();
        json.WriteString("keys", KeyboardFocus.HolderInPlatform?.Invoke()?.GetType().Name);
        if (KeyboardFocus.HolderInPlatform?.Invoke() is Gtk.Widget holder && holder.GetMapped())
        {
            WriteBox(json, "keysBox", holder, window);
        }

        json.WriteBoolean("ring", KeyboardFocus.IsShownInPlatform?.Invoke() == true);
        json.WriteString("dialogButton", ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<Button>().Where(KeyboardFocus.IsIn).Select(static button => button.Text).FirstOrDefault());
        json.WriteString("button", ((IVisualTreeElement)page).GetVisualTreeDescendants().OfType<ContentButton>().Where(KeyboardFocus.IsIn).Select(SemanticProperties.GetDescription).FirstOrDefault());
        json.WriteBoolean("cardHasKeys", ((IVisualTreeElement)list).GetVisualTreeDescendants().OfType<ContentButton>().Any(button => button.IsFocused || KeyboardFocus.IsIn(button)));
        json.WriteStartArray("texts");
        foreach (SelectableLabel label in ((IVisualTreeElement)place).GetVisualTreeDescendants().OfType<SelectableLabel>())
        {
            if (label.Handler?.PlatformView is Gtk.Widget widget && widget.GetMapped())
            {
                WriteLabel(json, label, widget, window);
            }
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteLabel(Utf8JsonWriter json, SelectableLabel label, Gtk.Widget widget, Gtk.Window window)
    {
        string text = label.FormattedText is { } styled ? string.Concat(styled.Spans.Select(span => span.Text)) : label.Text ?? string.Empty;
        json.WriteStartObject();
        json.WriteString("text", text);
        json.WriteBoolean("cut", widget is Gtk.Label { } drawn && drawn.GetLayout().IsEllipsized());
        json.WriteNumber("from", label.SelectedPart?.Start ?? 0);
        json.WriteNumber("length", label.SelectedPart?.Length ?? 0);
        WriteBox(json, "box", widget, window);
        json.WriteStartArray("places");
        for (int letter = 0; letter <= Math.Min(text.Length, MostPlaces); letter++)
        {
            LetterPlaceRequest place = new(letter);
            label.Handler!.Invoke(LetterPlaceRequest.Command, place);
            json.WriteStartArray();
            json.WriteNumberValue(place.Place?.X ?? -1);
            json.WriteNumberValue(place.Place?.Y ?? -1);
            json.WriteNumberValue(place.Place?.Height ?? -1);
            json.WriteEndArray();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteBox(Utf8JsonWriter json, string name, Gtk.Widget widget, Gtk.Window window)
    {
        _ = widget.ComputeBounds(window, out Graphene.Rect bounds);
        json.WriteStartArray(name);
        json.WriteNumberValue(bounds.GetX());
        json.WriteNumberValue(bounds.GetY());
        json.WriteNumberValue(bounds.GetWidth());
        json.WriteNumberValue(bounds.GetHeight());
        json.WriteEndArray();
    }
}
