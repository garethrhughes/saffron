using CommunityToolkit.Mvvm.ComponentModel;
using Saffron.Contracts.Input;
using Saffron.Contracts.Threads;
using Saffron.UI.Infrastructure;
using Saffron.UI.Threads;

namespace Saffron.UI.Controls;

/// <summary>How a run of a dialog's text is drawn: the body's ink, the thread's title in the title ink at 600, a literal in Geist Mono.</summary>
public enum DialogRunStyle
{
    Plain,
    Strong,
    Mono,

    /// <summary>A name or a path the sentence is about, in Geist Mono 12.5 in the title ink (the import dialog, DQ-87).</summary>
    Literal,

    /// <summary>What was left out, in the warn ink: "without review", "without hooks" (infosec of 0047 round B, L-4).</summary>
    Warn,
}

/// <summary>A run of a dialog's text (frame Dialogs: "<b>Compare embedding models</b>. Its messages…").</summary>
public sealed record DialogRun(string Text, DialogRunStyle Style = DialogRunStyle.Plain)
{
    /// <summary>Its name alone: its text can be a link's words or the site it names, which a log must never hold.</summary>
    public override string ToString() => nameof(DialogRun);
}

/// <summary>A dialog button's look, from the frame's three: no border, raised, danger text and border.</summary>
public enum DialogButtonKind
{
    Ghost,
    Raised,
    Danger,

    /// <summary>The primary fill: the answer a dialog expects (Import and rewrite, Import; DQ-87).</summary>
    Filled,
}

/// <param name="Hint">What a screen reader says after the button's name: for the one with the focus, what the user must know before answering.</param>
public sealed record DialogButton(string Text, DialogButtonKind Kind, string? Hint = null)
{
    /// <summary>Its words alone: a hint can name the site a link goes to, which a log must never hold.</summary>
    public override string ToString() => $"{nameof(DialogButton)} {Text}";
}

/// <summary>
/// The frames' widths: 440 (DQ-23 and the answers), 520 where three answers must fit on one row (DQ-50), 600 for the import
/// (DQ-87), 80% of the window for the file view (DQ-543), 600 for a link in a reply (feature 0041, provisional), 480 for the GitHub token and a worktree that stays (DQ-253, DQ-279), 460 for a commit without a review (DQ-203).
/// </summary>
public enum DialogWidth
{
    Standard,
    Wide,
    Import,
    File,
    Link,
    Medium,
    Review,
}

/// <summary>
/// One line of a file in the file view, as a row of its list (infosec over 4c, M-3; ADR 0033's precedent). A line longer
/// than the cap is cut and ends with "…" and the count of characters left, on the line itself (DQ-198).
/// </summary>
/// <param name="Text">The line as drawn, its cut marker included.</param>
/// <param name="CutCharacters">How many characters of the line are not shown; 0 for a line shown whole.</param>
public sealed record FileLine(string Text, int CutCharacters = 0)
{
    /// <summary>The places of the codes that Saffron put in it, drawn in the warning's ink: a text can hold the same letters itself. None in a file.</summary>
    public IReadOnlyList<TextMark> Codes { get; init; } = [];

    /// <summary>It is the rest of the line before, which was too long for one row: no line ends between them.</summary>
    public bool GoesOn { get; init; }

    /// <summary>Its name alone: the line is a file's, a command's or a shell's, which a log must never hold.</summary>
    public override string ToString() => nameof(FileLine);
}

/// <summary>
/// A file's text shown read-only in a dialog (feature 0018, section 4; WorkflowCards, DQ-193, DQ-198): drawn under a header
/// row with the title and Close, as one row per line in a list that scrolls inside a dialog at most 80% of the window high.
/// Every file, Markdown or not, is its raw text in the Agents screen's Markdown view look (Geist Mono 12.5 at 1.7 on
/// term-bg), its lines wrapped.
/// </summary>
public sealed record DialogFile(IReadOnlyList<FileLine> Lines)
{
    /// <summary>
    /// A Markdown file as a reply's blocks (feature 0050, AC-11). With any, <see cref="DialogRequest.Check"/> is the switch at the right of the title: on, the file is drawn as a reply
    /// is, its Text the words for that and its Detail the words for the source.
    /// </summary>
    public IReadOnlyList<Saffron.Contracts.Threads.TextBlock> Blocks { get; init; } = [];

    /// <summary>Why a Markdown file has none: said under the title, and the switch is dimmed (AC-12).</summary>
    public string? WhyNotFormatted { get; init; }

    /// <summary>What a press on one of its links does; null: a link is its text and its address.</summary>
    public Action<Saffron.Contracts.Threads.TextLink, string>? OpenLink { get; init; }

    /// <summary>Where it is scrolled to, for a file that is shown again as it was left.</summary>
    internal FilePlace Place { get; } = new();

    /// <summary>Its name alone: a log must never hold a file.</summary>
    public override string ToString() => nameof(DialogFile);
}

/// <summary>The first row of a file's view, and how far over its top the view begins, drawn and as its source. The dialog writes it as it goes.</summary>
internal sealed class FilePlace
{
    public (int Row, double Over) Formatted { get; set; }

    public (int Row, double Over) Source { get; set; }
}

/// <summary>A finding's mark: the ok tick, a cross for what is not brought, the info ring, the warn triangle (the only one in warn).</summary>
public enum DialogFindingMark
{
    Ok,
    Left,
    Info,
    Warn,
}

/// <summary>
/// A row of the import dialog (AgentsSheet, DQ-87): a mark, a count in Geist Mono, what it counts, and the names it opens to.
/// </summary>
/// <param name="IsOpen">Whether it starts open (what will be imported, when it is the only row).</param>
/// <param name="OnePerLine">Whether its names are lines of a list rather than a run joined by commas ("left out or changed").</param>
public sealed record DialogFinding(DialogFindingMark Mark, int Count, string Text, IReadOnlyList<string> Names, bool IsOpen = false, bool OnePerLine = false);

/// <summary>
/// A checkbox under a dialog's findings (AgentsSheet, DQ-87 simplified): a 16 px box, its words in the title ink and a line
/// under them in the secondary ink. It is a keyboard stop between the findings and the buttons; Space or Enter turns it.
/// </summary>
/// <param name="IsChecked">Whether it starts on.</param>
public sealed record DialogCheck(string Text, string Detail, bool IsChecked = true);

/// <summary>
/// A text field in a dialog (feature 0036, the token dialog; DQ-253): its label and, for a secret, a password field that never shows
/// what was typed. It is the first keyboard stop, and Enter there chooses <paramref name="SubmitButton"/>.
/// </summary>
/// <param name="Hint">What becomes of what is typed, under the box.</param>
/// <param name="Problem">Why the last one was not taken, under the hint; in Saffron's words, never what was typed.</param>
public sealed record DialogField(string Label, bool IsPassword, int SubmitButton, string? Hint = null, string? Problem = null);

/// <summary>What an answer has to hold, one thing on a line in a box of its own (feature 0047, round B; DQ-253): the token's permissions.</summary>
/// <param name="Note">Under the box.</param>
public sealed record DialogFacts(IReadOnlyList<(string What, string Allows)> Rows, string? Note = null);

/// <summary>
/// A link of a reply before it is opened (feature 0041, AC-11): its host on a line of its own, then the whole address, never shortened, which scrolls in its
/// own area when it is long. The rest of what is said about it is the request's: its body, and its warnings.
/// </summary>
/// <param name="Address">The string that is copied and opened, as it is.</param>
/// <param name="Host">The link's site (<c>TextLink.Site</c>): in ASCII, with the port when it isn't the usual one.</param>
/// <param name="ReadableHost">The host in its own script; null when it is the same.</param>
/// <param name="Text">The link's words, when they aren't the address; the agent's, so they are labelled.</param>
/// <param name="Title">The title the agent wrote with it.</param>
/// <param name="Note">A plain sentence under the host; null for none.</param>
public sealed record DialogLink(string Address, string Host, string? ReadableHost = null, string? Text = null, string? Title = null, string? Note = null)
{
    /// <summary>Said under the title when not all of it is there: cut before it came here (<see cref="IsTitleCut"/>), or by the dialog's width. Null: nothing is said.</summary>
    public string? WhenTitleIsCut { get; init; }

    public bool IsTitleCut { get; init; }

    /// <summary>Its name alone: a log or an exception must never hold an address.</summary>
    public override string ToString() => nameof(DialogLink);
}

public enum DialogDetailKind
{
    /// <summary>A sentence of Saffron's.</summary>
    Text,

    /// <summary>One over what follows it, in the ink of a title.</summary>
    Heading,

    /// <summary>One with the warn triangle.</summary>
    Warning,

    /// <summary>A text from outside, whole, in Geist Mono; with what it is in front when it has a label.</summary>
    Literal,
}

/// <summary>One line of what a dialog has to tell before its answer (feature 0043).</summary>
/// <param name="Words">For a literal the outside's own, else Saffron's.</param>
/// <param name="Label">What a literal is, in Saffron's words.</param>
/// <param name="Tag">Beside a literal, in Saffron's words.</param>
public sealed record DialogDetail(DialogDetailKind Kind, string Words, string? Label = null, string? Tag = null)
{
    public static DialogDetail Text(string words) => new(DialogDetailKind.Text, words);

    public static DialogDetail Heading(string words) => new(DialogDetailKind.Heading, words);

    public static DialogDetail Warning(string words) => new(DialogDetailKind.Warning, words);

    public static DialogDetail Literal(string words, string? tag = null) => new(DialogDetailKind.Literal, words, Tag: tag);

    public static DialogDetail Fact(string label, string words) => new(DialogDetailKind.Literal, words, label);

    /// <summary>The line as a screen reader says it.</summary>
    internal string Said => Kind != DialogDetailKind.Literal ? Words : $"{(Label is null ? string.Empty : Label + ": ")}{Words}{(Tag is null ? string.Empty : ", " + Tag)}.";

    /// <summary>Its kind alone: a log must never hold a site or what it says.</summary>
    public override string ToString() => $"{nameof(DialogDetail)} {Kind}";
}

/// <summary>What a dialog has to tell, in an area of its own under the body, which gets the room there is and scrolls when that isn't enough.</summary>
/// <param name="MoreBelow">Said under it while not all of it fits.</param>
public sealed record DialogDetails(IReadOnlyList<DialogDetail> Lines, string MoreBelow)
{
    public override string ToString() => nameof(DialogDetails);
}

/// <summary>
/// A text to read before it is let go somewhere (feature 0045, AC-14 and AC-16): whole and as it is, wrapped, in Geist Mono, in an area that scrolls. Plain text always: nothing in it is
/// drawn as Markdown or as a link.
/// </summary>
/// <param name="Rows">Its lines. A very long one goes on in rows of its own, as a list draws only the rows in view.</param>
public sealed record DialogText(IReadOnlyList<FileLine> Rows)
{
    private const int RowCharacters = 1_000;

    /// <summary>A text cut into rows, never inside a character.</summary>
    /// <param name="codes">The places of the codes that are in it already; those put in here are added (infosec, IS-8).</param>
    public static DialogText Of(string text, IReadOnlyList<TextMark>? codes = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        (string seen, IReadOnlyList<TextMark> places) = SeenText.Of(text, codes ?? []);
        List<FileLine> rows = [];
        int at = 0, next = 0;
        foreach (string line in seen.Split('\n'))
        {
            int from = 0;
            while (line.Length - from > RowCharacters)
            {
                int length = char.IsHighSurrogate(line[from + RowCharacters - 1]) ? RowCharacters - 1 : RowCharacters;
                Add(line, from, length);
                from += length;
            }

            Add(line, from, line.Length - from);
            at += line.Length + 1;
        }

        return new DialogText(rows);

        void Add(string line, int from, int length)
        {
            int start = at + from, end = start + length;
            List<TextMark> here = [];
            while (next < places.Count && places[next].Start < end)
            {
                (int first, int last) = (Math.Max(places[next].Start, start), Math.Min(places[next].Start + places[next].Length, end));
                here.Add(new TextMark(first - start, last - first));
                if (places[next].Start + places[next].Length > end)
                {
                    // It goes on in the next row.
                    break;
                }

                next++;
            }

            rows.Add(new FileLine(line.Substring(from, length)) { Codes = here, GoesOn = from > 0 });
        }
    }

    /// <summary>Its name alone: a log or an exception must never hold the text.</summary>
    public override string ToString() => nameof(DialogText);
}

/// <summary>The button chosen, and whether the dialog's checkbox was on when it was (false when there is none).</summary>
/// <param name="Field">What the dialog's field held when a button other than its cancel button was chosen; null otherwise.</param>
public readonly record struct DialogAnswer(int Button, bool Checked, Saffron.Contracts.Common.SecretText? Field = null);

/// <summary>
/// What a dialog shows: a title, a body, warning rows with the warn triangle, and buttons. <paramref name="Buttons"/>
/// are in the order drawn, left to right: the frame reads its answers right to left, the most destructive at the right.
/// </summary>
/// <param name="FocusedButton">Where keyboard focus starts (Cancel in every frame).</param>
/// <param name="CancelButton">The answer Escape gives.</param>
/// <param name="Findings">Rows under the body that open to list names, each a keyboard stop before the buttons (DQ-87).</param>
/// <param name="Check">A checkbox under the findings, read with the answer (<see cref="DialogPresenter.AskAsync"/>).</param>
/// <param name="LiteralTitle">The title is a literal, a path: Geist Mono 13 at 500 in place of the 15 px title (DQ-193, DQ-194).</param>
/// <param name="File">A file's text, read-only: drawn in place of the body, with the first button as a cross in the header.</param>
/// <param name="TitleMark">Words after the title in the secondary ink, as the file view's "Read-only" (DQ-193).</param>
/// <param name="Link">A reply's link, drawn between the title and the body.</param>
/// <param name="Details">Drawn between the warnings and the buttons.</param>
/// <param name="Text">A text to read, drawn between the warnings and the buttons.</param>
public sealed record DialogRequest(
    string Title,
    IReadOnlyList<DialogRun> Body,
    IReadOnlyList<IReadOnlyList<DialogRun>> Warnings,
    IReadOnlyList<DialogButton> Buttons,
    int FocusedButton,
    int CancelButton,
    DialogWidth Width = DialogWidth.Standard,
    IReadOnlyList<DialogFinding>? Findings = null,
    DialogCheck? Check = null,
    bool LiteralTitle = false,
    DialogFile? File = null,
    string? TitleMark = null,
    DialogField? Field = null,
    DialogLink? Link = null,
    DialogDetails? Details = null,
    DialogText? Text = null,
    DialogFacts? Facts = null)
{
    /// <summary>
    /// The user's own press or key asked for it at this moment, so it takes the keys even from a shell. Any other dialog that opens while they are in a shell shows and waits without
    /// them (feature 0045, AC-10a): what is typed goes on to the shell, and answers nothing.
    /// </summary>
    public bool IsAskedFor { get; init; }

    /// <summary>Under the body, each with a bullet: reasons of which there are several (TerminalMessages, DQ-405).</summary>
    public IReadOnlyList<string> Points { get; init; } = [];

    /// <summary>Why what was asked for wasn't done, right over the buttons with the danger cross (ReplyMarkdown, DQ-371).</summary>
    public string? Problem { get; init; }

    /// <summary>Under the title, small: what <see cref="Text"/> is.</summary>
    public string? Caption { get; init; }

    /// <summary>Between <see cref="Text"/> and the buttons, in the quiet ink: what to look at in it.</summary>
    public string? Reminder { get; init; }

    /// <summary>The body says what is under way: a spinner turns before it.</summary>
    public bool IsWorking { get; init; }

    /// <summary>A sentence between <see cref="Text"/> and the buttons.</summary>
    public string? Closing { get; init; }

    public IReadOnlyList<DialogFinding> FindingRows => Findings ?? [];
}

/// <summary>
/// The window's one modal dialog, drawn inside the window over a scrim (frame Dialogs; no native window). A view model
/// asks with <see cref="ShowAsync"/> and gets the index of the button chosen; the window's dialog host draws
/// <see cref="Current"/> and moves keyboard focus to <see cref="FocusIndex"/>. While a dialog shows it owns Escape
/// (its cancel answer), Tab and Shift+Tab (cycling its buttons, never leaving it) and Enter (the focused button: focus
/// starts on a button, so Enter never acts on anything behind the dialog). Every button but the cancel button takes no press, by the pointer or a key, until a moment
/// after the dialog was painted: what comes sooner was meant for what was there before (infosec M-2 over the links). A request's findings, then its checkbox, are
/// keyboard stops before its buttons: Enter on a finding opens or closes it, Enter or Space on the checkbox turns it. Used on
/// the UI thread only.
/// </summary>
/// <param name="time">For the moment every button but Cancel waits; the machine's clock when null.</param>
public sealed partial class DialogPresenter(IKeyboardService keyboard, TimeProvider? time = null) : ObservableObject
{
    private static readonly KeyChord Escape = new(KeyModifiers.None, KeyNames.Escape);
    private static readonly KeyChord Enter = new(KeyModifiers.None, KeyNames.Enter);
    private static readonly KeyChord Tab = new(KeyModifiers.None, KeyNames.Tab);
    private static readonly KeyChord ShiftTab = new(KeyModifiers.Shift, KeyNames.Tab);
    private static readonly KeyChord Space = new(KeyModifiers.None, KeyNames.Space);

    private static readonly (string Key, ListKey Move)[] ScrollKeys =
    [
        (KeyboardStop.PageUp, ListKey.PageUp), (KeyboardStop.PageDown, ListKey.PageDown), (KeyboardStop.Home, ListKey.Home),
        (KeyboardStop.End, ListKey.End), (KeyboardStop.Up, ListKey.LineUp), (KeyboardStop.Down, ListKey.LineDown),
    ];

    private readonly List<IDisposable> _keys = [];
    private TaskCompletionSource<DialogAnswer>? _answer;

    // One for each dialog.
    private CardPointerGuard _guard = new(time ?? TimeProvider.System, keyboard);

    // The press that is under way, and whether it may choose its button: said when it begins, as it can end much later.
    private (int Button, bool Counts)? _press;

    // A pointer press that doesn't count is giving its button the keyboard: until the focus is back, that is no choice of the user's.
    private bool _focusGoesBack;

    // Enter is for what has the keyboard in the text.
    private bool _leavesEnter;

    /// <summary>A link of the dialog's text has the keyboard (feature 0050): <see cref="FocusIndex"/> and its like say none of theirs has.</summary>
    internal bool IsInText { get; private set; }

    /// <summary>
    /// Gives the keyboard to the next link of the text that is in view, or the one before (-1); from outside the text the first or the last of them. False when there is none that way. Set
    /// by the host.
    /// </summary>
    internal Func<int, bool>? StepInText { get; set; }

    /// <summary>A link of the text took the keyboard.</summary>
    internal void TextFocusMoved()
    {
        (IsInText, FocusIndex, FocusedFinding, CheckFocused, FieldFocused) = (true, -1, -1, false, false);
    }

    // Text of the dialog is being selected, or the menu of it is open: nothing but Cancel is answered (feature 0048, AC-22).
    private bool _isHeld;

    /// <summary>The menu of the dialog's text is open: the keys are its own. Set by the host.</summary>
    internal Func<bool>? HasMenu { get; set; }

    internal IKeyboardService Keyboard => keyboard;

    /// <summary>
    /// A selection is being made in the dialog, or its menu is open; and that it isn't any more, or that one was made or let go of at once. Then the wait before any answer but
    /// Cancel begins anew, for the pointer and for Enter: the press that ended it was for the text.
    /// </summary>
    internal void Hold(bool on)
    {
        _isHeld = on;
        if (!on)
        {
            _guard.Restart();
        }
    }

    /// <summary>
    /// A scroll key was pressed while a file, a link or details show (review of 4c stream D, Major 3): the host moves the file's list, the address or the details. The keys
    /// are the diff's: Page Up, Page Down, Home, End and the arrows.
    /// </summary>
    public event Action<ListKey>? ScrollRequested;

    /// <summary>The dialog is to have the keys (<see cref="TakeKeys"/>).</summary>
    public event Action? KeysAsked;

    /// <summary>
    /// Has the host say which stop has the keyboard, through <see cref="FocusMoved"/> and its like: asked before a key or a press is answered. GTK moves it by itself, with an arrow
    /// or a press, and tells nobody; the button that shows the ring is the one that answers. False when none of them has it: the host has then given it to the button that says
    /// no, and the key that asked does nothing, whatever had the keyboard last (infosec M-1).
    /// </summary>
    internal Func<bool>? FocusAsked { get; set; }

    /// <summary>A key moved the keyboard, or would have: whoever draws the dialog shows where it is.</summary>
    internal Action? MovedByKey { get; set; }

    private bool HasTheKeyboard() => FocusAsked?.Invoke() != false;

    /// <summary>The places of the window whose text can be selected (feature 0048, AC-19).</summary>
    internal Selecting.SelectionPlaces Places { get; } = new();

    /// <summary>What selecting a dialog's text needs of the desktop (feature 0048, AC-22), set once by the head; null: it can't be selected.</summary>
    public Selecting.SelectionServices? Selecting { get; set; }

    /// <summary>The dialog on screen, or null.</summary>
    [ObservableProperty]
    public partial DialogRequest? Current { get; private set; }

    /// <summary>The button that has keyboard focus; -1 while a finding has it.</summary>
    [ObservableProperty]
    public partial int FocusIndex { get; private set; }

    /// <summary>The finding that has keyboard focus; -1 while a button has it.</summary>
    [ObservableProperty]
    public partial int FocusedFinding { get; private set; } = -1;

    /// <summary>Whether the checkbox has keyboard focus.</summary>
    [ObservableProperty]
    public partial bool CheckFocused { get; private set; }

    /// <summary>Whether the dialog's checkbox is on.</summary>
    [ObservableProperty]
    public partial bool IsChecked { get; private set; }

    // What the dialog's field holds (feature 0036, the token dialog): kept here only until a button is chosen, never shown back.
    private string _fieldText = string.Empty;

    /// <summary>Whether the dialog's field has keyboard focus (feature 0036): it is the first stop.</summary>
    [ObservableProperty]
    public partial bool FieldFocused { get; private set; }

    /// <summary>The field's text changed (the host's entry, or a test standing in for it).</summary>
    public void SetFieldText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Current?.Field is not null)
        {
            _fieldText = text;
        }
    }

    /// <summary>The field holds nothing: it is emptied whenever a dialog opens or a button is chosen.</summary>
    public bool FieldIsEmpty => _fieldText.Length == 0;

    /// <summary>Keyboard focus moved to the field by other means (a click).</summary>
    public void FieldFocusMoved()
    {
        if (Current?.Field is not null)
        {
            FocusIndex = -1;
            FocusedFinding = -1;
            CheckFocused = false;
            FieldFocused = true;
        }
    }

    /// <summary>Turns the checkbox on or off.</summary>
    public void ToggleCheck()
    {
        if (Current?.Check is not null)
        {
            IsChecked = !IsChecked;
        }
    }

    /// <summary>Turns it to <paramref name="on"/>: one of a switch's two words was pressed.</summary>
    internal void TurnCheck(bool on)
    {
        if (Current?.Check is not null)
        {
            IsChecked = on;
        }
    }

    /// <summary>Keyboard focus moved to the checkbox by other means (a click).</summary>
    public void CheckFocusMoved()
    {
        if (Current?.Check is not null)
        {
            IsInText = false;
            FocusIndex = -1;
            FocusedFinding = -1;
            FieldFocused = false;
            CheckFocused = true;
        }
    }

    /// <summary>The findings that are open, by index; replaced whenever one opens or closes.</summary>
    [ObservableProperty]
    public partial IReadOnlySet<int> OpenFindings { get; private set; } = new HashSet<int>();

    public bool IsOpen(int finding) => OpenFindings.Contains(finding);

    /// <summary>Opens a closed finding, or closes an open one.</summary>
    public void ToggleFinding(int finding)
    {
        if (Current is not { } request || finding < 0 || finding >= request.FindingRows.Count)
        {
            return;
        }

        HashSet<int> open = [.. OpenFindings];
        if (!open.Remove(finding))
        {
            open.Add(finding);
        }

        OpenFindings = open;
    }

    /// <summary>
    /// Shows <paramref name="request"/> and completes with the index of the button chosen. A dialog asked for while
    /// another shows is not shown: it is answered with its own cancel button at once.
    /// </summary>
    public Task<int> ShowAsync(DialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Task<DialogAnswer> answer = AskAsync(request);
        return answer.IsCompleted ? Task.FromResult(answer.Result.Button) : ButtonOfAsync(answer);
    }

    private static async Task<int> ButtonOfAsync(Task<DialogAnswer> answer) => (await answer.ConfigureAwait(false)).Button;

    /// <summary>
    /// Shows <paramref name="request"/> and completes with the button chosen and whether its checkbox was on. A dialog asked
    /// for while another shows is answered with its own cancel button at once, its checkbox off.
    /// </summary>
    public Task<DialogAnswer> AskAsync(DialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Current is not null)
        {
            return Task.FromResult(new DialogAnswer(request.CancelButton, false));
        }

        _answer = new TaskCompletionSource<DialogAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        _guard = new CardPointerGuard(time ?? TimeProvider.System, keyboard);
        _press = null;
        _focusGoesBack = false;
        _isHeld = false;
        IsInText = false;
        OpenFindings = new HashSet<int>(Enumerable.Range(0, request.FindingRows.Count).Where(index => request.FindingRows[index].IsOpen));
        FocusedFinding = -1;
        CheckFocused = false;
        IsChecked = request.Check?.IsChecked == true;
        _fieldText = string.Empty;

        // Feature 0036: a dialog with a field starts there, as it is what the dialog asks for.
        FieldFocused = request.Field is not null;
        FocusIndex = request.Field is null ? request.FocusedButton : -1;
        Current = request;

        // The host has built it by now.
        _guard.Arm(0);
        _keys.Add(keyboard.Register(Escape, () => Take(() => Choose(request.CancelButton))));
        _keys.Add(keyboard.Register(Enter, () => Take(() =>
        {
            // A link of the text that has the keyboard is pressed by it.
            _leavesEnter = false;
            if (keyboard.IsRepeat)
            {
                // Held since it was pressed for something else: it answers nothing, not even No (feature 0045).
                return;
            }

            if (!HasTheKeyboard())
            {
                return;
            }

            if (IsInText)
            {
                _leavesEnter = true;
            }
            else if (FieldFocused && request.Field is { } field)
            {
                PressByKey(field.SubmitButton);
            }
            else if (FocusedFinding >= 0)
            {
                ToggleFinding(FocusedFinding);
            }
            else if (CheckFocused)
            {
                ToggleCheck();
            }
            else
            {
                PressByKey(FocusIndex);
            }
        }) && !_leavesEnter));

        // Space turns the checkbox while it has the keyboard, and is left to the button or the field that has it. Held since it was typed somewhere else, it presses nothing.
        _keys.Add(keyboard.Register(Space, () =>
            Current is not null && HasMenu?.Invoke() != true && (!HasTheKeyboard() || (keyboard.IsRepeat ? !FieldFocused : CheckFocused && Take(ToggleCheck)))));
        bool scrolls = request.File is not null || request.Link is not null || request.Details is not null || request.Text is not null;
        if (scrolls)
        {
            foreach ((string key, ListKey move) in ScrollKeys)
            {
                _keys.Add(keyboard.Register(new KeyChord(KeyModifiers.None, key), () => Take(() => ScrollRequested?.Invoke(move))));
            }
        }

        // All four arrows: by one that is left to it GTK takes the keyboard to what is behind the dialog.
        foreach (string arrow in scrolls ? [KeyboardStop.Left, KeyboardStop.Right] : (string[])[KeyboardStop.Up, KeyboardStop.Down, KeyboardStop.Left, KeyboardStop.Right])
        {
            _keys.Add(keyboard.Register(new KeyChord(KeyModifiers.None, arrow), () => MoveByArrow(arrow)));
        }

        _keys.Add(keyboard.Register(Tab, () => Take(() => MoveFocus(1))));
        _keys.Add(keyboard.Register(ShiftTab, () => Take(() => MoveFocus(-1))));
        return _answer.Task;
    }

    /// <summary>Shows <paramref name="request"/>, which only tells, once no other dialog is in its way: it is never dropped. On the UI thread.</summary>
    public async Task TellAsync(DialogRequest request)
    {
        while (Current is not null)
        {
            TaskCompletionSource free = new();
            void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(Current) && Current is null)
                {
                    free.TrySetResult();
                }
            }

            PropertyChanged += OnChanged;
            await free.Task.ConfigureAwait(true);
            PropertyChanged -= OnChanged;
        }

        await AskAsync(request).ConfigureAwait(false);
    }

    /// <summary>The user asked for the dialog's keys, which it opened without (<see cref="DialogRequest.IsAskedFor"/>). False when no dialog shows.</summary>
    public bool TakeKeys()
    {
        if (Current is null)
        {
            return false;
        }

        KeysAsked?.Invoke();
        return true;
    }

    /// <summary>
    /// Shows <paramref name="request"/> from any thread: the dialog is shown on the UI thread through
    /// <paramref name="ui"/>, and the answer completes wherever it is chosen.
    /// </summary>
    public async Task<int> ShowFromAnyThreadAsync(IUiDispatcher ui, DialogRequest request) =>
        (await AskFromAnyThreadAsync(ui, request).ConfigureAwait(false)).Button;

    /// <summary><see cref="AskAsync"/> from any thread, as <see cref="ShowFromAnyThreadAsync"/> is.</summary>
    public Task<DialogAnswer> AskFromAnyThreadAsync(IUiDispatcher ui, DialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(ui);
        TaskCompletionSource<DialogAnswer> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ui.Post(() => _ = RelayAsync(request, answer));
        return answer.Task;
    }

    private async Task RelayAsync(DialogRequest request, TaskCompletionSource<DialogAnswer> answer) =>
        answer.TrySetResult(await AskAsync(request).ConfigureAwait(false));

    /// <summary>Answers the dialog that shows with its Cancel; nothing without one. On the UI thread.</summary>
    public void Cancel()
    {
        if (Current is { } request)
        {
            Choose(request.CancelButton);
        }
    }

    /// <summary>A button was clicked, or Enter or Escape chose one: the dialog closes with that answer.</summary>
    public void Choose(int index)
    {
        if (_answer is not { } answer || Current is null)
        {
            return;
        }

        foreach (IDisposable key in _keys)
        {
            key.Dispose();
        }

        _keys.Clear();
        _answer = null;
        bool on = Current.Check is not null && IsChecked;
        Saffron.Contracts.Common.SecretText? field = Current.Field is not null && index != Current.CancelButton
            ? new Saffron.Contracts.Common.SecretText(_fieldText)
            : null;
        _fieldText = string.Empty;
        FieldFocused = false;
        Current = null;
        answer.TrySetResult(new DialogAnswer(index, on, field));
    }

    private bool Waits(int index) => Current is { } request && index != request.CancelButton;

    private void PressByKey(int index)
    {
        _ = PressBegan(index, isPointer: false);
        _ = Press(index);
    }

    /// <summary>
    /// A press of a button begins, by the pointer or by a key. Whether it counts is settled now, for any but the cancel button (D-37): one that began before the dialog could be read
    /// doesn't, however long it is held, nor does a key that is only still held. False for a pointer's that doesn't. After any of a pointer's the keyboard is put back where it is
    /// here (<see cref="FocusIsBack"/>): a pointer gives it to the button it presses, wherever it is let go, and a press that is dragged off must not leave it on a yes.
    /// </summary>
    public bool PressBegan(int index, bool isPointer)
    {
        if (!Waits(index))
        {
            return true;
        }

        _ = HasTheKeyboard();
        bool counts = !_isHeld && _guard.AcceptsPointerPress() && (isPointer || !keyboard.IsRepeat);
        _press = (index, counts);
        _focusGoesBack = isPointer;
        return counts || !isPointer;
    }

    /// <summary>The keyboard was put back after a press: where it goes from now on is the user's choice again.</summary>
    public void FocusIsBack() => _focusGoesBack = false;

    /// <summary>
    /// A button was pressed on the screen, or with Enter. False, and nothing chosen, for any but the cancel button when the press began before the dialog could be read (feature 0041,
    /// AC-13b): it was meant for what was there before.
    /// </summary>
    public bool Press(int index)
    {
        if (Waits(index))
        {
            // Where the platform doesn't tell of a press's beginning, its end is all there is.
            bool counts = _press is { } press && press.Button == index ? press.Counts : !_isHeld && _guard.AcceptsPointerPress();
            _press = null;
            if (!counts)
            {
                return false;
            }
        }

        Choose(index);
        return true;
    }

    /// <summary>
    /// Keyboard focus moved to a button by other means (a click that focused it): Enter now chooses that one. Not when a press of an answer that waits moved it: a
    /// later key would answer with that button.
    /// </summary>
    public void FocusMoved(int index)
    {
        if (_focusGoesBack && Waits(index))
        {
            return;
        }

        if (Current is { } request && index >= 0 && index < request.Buttons.Count)
        {
            IsInText = false;
            FocusedFinding = -1;
            CheckFocused = false;
            FieldFocused = false;
            FocusIndex = index;
        }
    }

    /// <summary>Keyboard focus moved to a finding by other means (a click): Enter now opens or closes that one.</summary>
    public void FindingFocusMoved(int index)
    {
        if (Current is { } request && index >= 0 && index < request.FindingRows.Count)
        {
            FocusIndex = -1;
            CheckFocused = false;
            FieldFocused = false;
            FocusedFinding = index;
        }
    }

    // The stops are the field, the findings, the checkbox, then the buttons; Tab goes round them and never leaves the dialog.
    private void MoveFocus(int step)
    {
        if (Current is not { } request || request.Buttons.Count == 0)
        {
            return;
        }

        if (HasTheKeyboard())
        {
            int count = Over(request) + request.Buttons.Count;
            int to = IsInText ? step > 0 ? 0 : count - 1 : Stop(request) + step;
            if ((IsInText || to < 0 || to >= count) && StepInText?.Invoke(step) == true)
            {
                TextFocusMoved();
            }
            else
            {
                GoTo(request, ((to % count) + count) % count);
            }

            MovedByKey?.Invoke();
        }
    }

    /// <summary>Tab after a press on the dialog's text (DQ-539).</summary>
    /// <param name="stop">Among the field, the findings, the checkbox and the buttons; -1 for a link of the text, which the host gives the keyboard to.</param>
    internal bool GoFromText(int stop)
    {
        if (Current is not { } request || HasMenu?.Invoke() == true || !HasTheKeyboard())
        {
            return false;
        }

        if (stop < 0)
        {
            TextFocusMoved();
        }
        else
        {
            GoTo(request, stop);
        }

        MovedByKey?.Invoke();
        return true;
    }

    /// <summary>
    /// Left and Right go from button to button, Up and Down between what is over them, one after the other, and the first of them; no arrow goes round or leaves the dialog. In the
    /// field Left and Right are the field's.
    /// </summary>
    private bool MoveByArrow(string arrow)
    {
        if (Current is not { } request || HasMenu?.Invoke() == true)
        {
            return false;
        }

        if (!HasTheKeyboard())
        {
            return true;
        }

        bool sideways = arrow is KeyboardStop.Left or KeyboardStop.Right;
        if (sideways && FieldFocused)
        {
            return false;
        }

        if (sideways && request.File is not null && (CheckFocused || IsInText))
        {
            // The switch of a file's view is two words side by side. In the text there is nothing beside a link.
            IsChecked = CheckFocused ? arrow == KeyboardStop.Left : IsChecked;
            MovedByKey?.Invoke();
            return true;
        }

        (int stop, int over) = (Stop(request), Over(request));
        bool isButton = stop >= over;
        int to = arrow switch
        {
            KeyboardStop.Left when isButton => Math.Max(over, stop - 1),
            KeyboardStop.Right when isButton => Math.Min(over + request.Buttons.Count - 1, stop + 1),
            KeyboardStop.Up => isButton ? over - 1 : stop - 1,
            KeyboardStop.Down when !isButton => stop + 1,
            _ => stop,
        };
        if (to >= 0 && to != stop)
        {
            GoTo(request, to);
        }

        MovedByKey?.Invoke();
        return true;
    }

    // What stands over the buttons, and where the keyboard is among all of the stops.
    private static int Over(DialogRequest request) => (request.Field is null ? 0 : 1) + request.FindingRows.Count + (request.Check is null ? 0 : 1);

    private int Stop(DialogRequest request)
    {
        int fields = request.Field is null ? 0 : 1;
        return FieldFocused ? 0 : FocusedFinding >= 0 ? fields + FocusedFinding : CheckFocused ? fields + request.FindingRows.Count : Over(request) + FocusIndex;
    }

    private void GoTo(DialogRequest request, int stop)
    {
        IsInText = false;
        int fields = request.Field is null ? 0 : 1;
        int findings = request.FindingRows.Count;
        int checks = request.Check is null ? 0 : 1;
        FieldFocused = fields == 1 && stop == 0;
        FocusedFinding = stop >= fields && stop < fields + findings ? stop - fields : -1;
        CheckFocused = checks == 1 && stop == fields + findings;
        FocusIndex = stop >= fields + findings + checks ? stop - fields - findings - checks : -1;
    }

    private bool Take(Action action)
    {
        if (Current is null || HasMenu?.Invoke() == true)
        {
            return false;
        }

        action();
        return true;
    }
}
