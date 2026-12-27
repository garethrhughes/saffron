using System.Windows.Input;

namespace Saffron.UI.Controls;

/// <summary>What a row of a <see cref="Popover"/> is.</summary>
public enum PopoverItemKind
{
    /// <summary>A choice: a 32 px row with a check column, an optional icon, its words, a second line and a trailing note.</summary>
    Option,

    /// <summary>A 10 px uppercase label over the choices after it, as the side panel's.</summary>
    Section,

    /// <summary>A 1 px rule between groups.</summary>
    Separator,

    /// <summary>A sentence that cannot be chosen, 12 px <c>text-secondary</c>, wrapping: the Add chip's last line (DQ-118).</summary>
    Note,

    /// <summary>The list's line when there is nothing to choose: 12.5 px <c>text-secondary</c>, 8 by 9 (SkillsDetails, DQ-118).</summary>
    Empty,
}

/// <summary>
/// One row of a popover list (DQ-48, Projects.dc.html): the owner builds them with words already written, and the
/// popover draws them. A choice's command is what choosing it does; the popover's owner closes the list.
/// </summary>
public sealed class PopoverItem
{
    private PopoverItem(PopoverItemKind kind, string label, ICommand? command)
    {
        Kind = kind;
        Label = label;
        Command = command;
    }

    public PopoverItemKind Kind { get; }

    public string Label { get; }

    /// <summary>A literal thing, such as a branch name: drawn in Geist Mono 12.</summary>
    public bool IsLiteral { get; private init; }

    /// <summary>The choice in effect now: drawn with the accent check and the active row fill.</summary>
    public bool IsCurrent { get; private init; }

    /// <summary>A sentence under the words, 12 px <c>text-secondary</c>; empty for none.</summary>
    public string Detail { get; private init; } = string.Empty;

    /// <summary>The second line is a warning: the warn triangle leads it (DQ-57).</summary>
    public bool DetailIsWarning { get; private init; }

    /// <summary>Icon path data (<see cref="IconPaths"/>) drawn 13 px before the words; null for none.</summary>
    public string? Icon { get; private init; }

    /// <summary>The icon is drawn in <c>text-secondary</c>, as a workflow's (DQ-124); otherwise in the title ink.</summary>
    public bool IconIsSecondary { get; private init; }

    /// <summary>A note at the row's end: a branch's age, 11 px <c>text-secondary</c>; empty for none.</summary>
    public string Trailing { get; private init; } = string.Empty;

    /// <summary>The note is a literal, such as a workflow's "3 steps": Geist Mono 11 (DQ-124).</summary>
    public bool TrailingIsLiteral { get; private init; }

    /// <summary>The row's tooltip: why a row that can't be chosen can't be (DQ-124); empty for none.</summary>
    public string Tooltip { get; private init; } = string.Empty;

    /// <summary>A key cap at the row's end ("Ctrl O"); empty for none.</summary>
    public string KeyCap { get; private init; } = string.Empty;

    /// <summary>False for a row that is shown but cannot be chosen: an agent with a problem (feature 0007, section 5).</summary>
    public bool IsEnabled { get; private init; } = true;

    /// <summary>
    /// A row that can't be chosen draws its words at 55% (WorkflowRows, DQ-124); its check and icon stay as they are. The
    /// row's button keeps its full opacity when disabled, so the words are not dimmed twice.
    /// </summary>
    /// <remarks>One that gives a reason is <see cref="IsQuiet"/> instead.</remarks>
    public bool IsDimmed => !IsEnabled && !IsQuiet;

    /// <summary>A row that can't be chosen and says why (LoopsAndStages, DQ-208): the reason in the primary ink after the triangle, the name and the count in the secondary, no opacity.</summary>
    public bool IsQuiet => !IsEnabled && DetailIsWarning;

    /// <summary>Kept while the list is filtered: an action such as "Open folder…", not a thing to find.</summary>
    public bool IsPinned { get; private init; }

    public ICommand? Command { get; }

    public bool IsOption => Kind == PopoverItemKind.Option;

    public bool IsSection => Kind == PopoverItemKind.Section;

    public bool IsSeparator => Kind == PopoverItemKind.Separator;

    /// <summary>A section label as drawn: in capitals, as the side panel's (the backend does not transform text).</summary>
    public string SectionText => Label.ToUpperInvariant();

    public bool HasDetail => Detail.Length > 0;

    /// <summary>The row's element id for the geometry check (ADR 0015): "div:option-" and its words.</summary>
    public string DesignId => "div:option-" + Label;

    public bool HasIcon => Icon is not null;

    /// <summary>What a screen reader is told of this choice and the list draws only once, under all it holds for.</summary>
    public string Said { get; private init; } = string.Empty;

    public bool HasTrailing => Trailing.Length > 0;

    public bool HasKeyCap => KeyCap.Length > 0;

    /// <summary>The row's accessible name: its words, the current one marked, and the second line when it has one.</summary>
    public string AccessibleName => (IsCurrent ? $"{Label}, current" : Label)
        + (IsEnabled ? string.Empty : ", unavailable")
        + (HasTrailing ? $", {Trailing}" : string.Empty)
        + (HasDetail ? $". {Detail}" : string.Empty)
        + (Said.Length > 0 ? $". {Said}" : string.Empty);

    public static PopoverItem Option(
        string label, ICommand command, bool isCurrent = false, bool isLiteral = false, string detail = "", bool detailIsWarning = false,
        string? icon = null, string trailing = "", string keyCap = "", bool isPinned = false, bool isEnabled = true, bool trailingIsLiteral = false, string said = "")
    {
        ArgumentNullException.ThrowIfNull(command);
        return new(PopoverItemKind.Option, label, command)
        {
            TrailingIsLiteral = trailingIsLiteral,
            IsCurrent = isCurrent,
            IsLiteral = isLiteral,
            Detail = detail,
            DetailIsWarning = detailIsWarning && detail.Length > 0,
            Icon = icon,
            Trailing = trailing,
            KeyCap = keyCap,
            IsPinned = isPinned,
            IsEnabled = isEnabled,
            Said = said,
        };
    }

    /// <summary>
    /// A workflow's row (DQ-124, WorkflowRows): the workflow icon in <c>text-secondary</c>, its name, then its steps' agents
    /// as the second line and "N steps" at its end; one that can't be chosen gives its reason as the second line, after the warn triangle, and the
    /// tooltip (DQ-208), and its count where it is known.
    /// </summary>
    public static PopoverItem Workflow(string label, ICommand command, bool isCurrent, string detail, string steps, string? unavailable)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new(PopoverItemKind.Option, label, command)
        {
            IsCurrent = isCurrent,
            Detail = unavailable ?? detail,
            DetailIsWarning = unavailable is not null,
            Icon = IconPaths.Workflow,
            IconIsSecondary = true,
            Trailing = steps,
            TrailingIsLiteral = true,
            Tooltip = unavailable ?? string.Empty,
            IsEnabled = unavailable is null,
        };
    }

    public static PopoverItem Section(string label) => new(PopoverItemKind.Section, label, command: null);

    public static PopoverItem Separator() => new(PopoverItemKind.Separator, string.Empty, command: null);

    /// <summary>A sentence at the list's end that cannot be chosen (DQ-118).</summary>
    public static PopoverItem Note(string sentence) => new(PopoverItemKind.Note, sentence, command: null);

    /// <summary>It is the note that draws what is said of one of these (<see cref="Said"/>): it stays while the list is filtered for as long as one of them does.</summary>
    internal bool IsAbout(IEnumerable<PopoverItem> choices) => Kind == PopoverItemKind.Note && choices.Any(choice => choice.Said == Label);

    public bool IsNote => Kind == PopoverItemKind.Note;

    /// <summary>The list's only line when there is nothing to choose (DQ-118).</summary>
    public static PopoverItem Empty(string sentence) => new(PopoverItemKind.Empty, sentence, command: null);
}
