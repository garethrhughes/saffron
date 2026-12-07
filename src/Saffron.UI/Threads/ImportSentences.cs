using System.Globalization;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>What the user answered the import dialog.</summary>
public enum ImportChoice
{
    Cancel,
    AsWritten,
    Rewrite,
    PickAnother,
}

/// <summary>
/// The words of "Import agents from a folder" (feature 0009, section 7) as the designer drew them (AgentsSheet, DQ-87): one
/// 600 px dialog, used from the agent chip's list and from the Agents and skills side panel. The sentence names the folder
/// and the destination in Geist Mono; one row per kind of finding with its count, each opening to list its names; the
/// flagged-lines row last and the only one in warn; a line on what Rewrite does; Cancel (focused), Import as written,
/// Import and rewrite (filled).
/// </summary>
public static class ImportSentences
{
    /// <summary>The pinned item at the foot of the agent chip's list (as built).</summary>
    public const string Choice = "Import agents from a folder…";

    /// <summary>The Agents and skills side panel's item, in place of "Import a skill" (DQ-87).</summary>
    public const string PanelChoice = "Import from a folder…";

    public const string Title = "Import agents";

    /// <summary>The title when the folder is one skill (feature 0011).</summary>
    public const string SkillTitle = "Import a skill";

    /// <summary>The most code points of the picked folder's path the nothing sentence shows.</summary>
    private const int MaxPathShown = 256;

    public const string NothingTitle = "Nothing to import here";

    public const string Cancel = "Cancel";

    public const string Import = "Import";

    public const string ImportAsWritten = "Import as written";

    public const string ImportAndRewrite = "Import and rewrite";

    public const string PickAnother = "Pick another folder…";

    public const string Close = "Close";

    /// <summary>The preview of an import, or what was found when nothing would be written.</summary>
    public static DialogRequest PreviewDialog(ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!preview.HasAnything)
        {
            return new DialogRequest(
                NothingTitle,
                [new DialogRun("Everything in "), new DialogRun(Clean(preview.From), DialogRunStyle.Literal), new DialogRun(" is already here, or can't be imported.")],
                [],
                NothingButtons,
                FocusedButton: 1,
                CancelButton: 1,
                DialogWidth.Import,
                Findings(preview));
        }

        bool flagged = preview.ConflictLines > 0;
        IReadOnlyList<DialogButton> buttons = flagged
            ? [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(ImportAsWritten, DialogButtonKind.Raised), new DialogButton(ImportAndRewrite, DialogButtonKind.Filled)]
            : [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(Import, DialogButtonKind.Filled)];
        IReadOnlyList<DialogRun>? note = flagged
            ? [new DialogRun("Rewrite adds a short \"In Saffron\" note to each of those files and compares with "), new DialogRun("HEAD", DialogRunStyle.Mono),
               new DialogRun(" where they compare with a base branch. Their own words are left alone.")]
            : null;
        string title = preview.Agents.Count == 0 && preview.Skills.Count == 1 && preview.SharedSkill is null ? SkillTitle : Title;
        return new DialogRequest(title, Body(preview), [], buttons, FocusedButton: 0, CancelButton: 0, DialogWidth.Import, Findings(preview), note);
    }

    /// <summary>
    /// A folder with no agents and no skills (DQ-106): the folder the person picked, as their path, and what Saffron looks
    /// for by its shape, which an agent file and a skill's SKILL.md both have; Pick another folder…, Close (focused).
    /// </summary>
    public static DialogRequest NothingDialog(string? folder) => new(
        NothingTitle,
        [
            new DialogRun("Saffron looked in "), new DialogRun(Clean(folder ?? string.Empty, MaxPathShown), DialogRunStyle.Literal),
            new DialogRun(" for agent and skill files: Markdown files that start with a name and a description. It found none."),
        ],
        [],
        NothingButtons,
        FocusedButton: 1,
        CancelButton: 1,
        DialogWidth.Import);

    private static IReadOnlyList<DialogButton> NothingButtons => [new DialogButton(PickAnother, DialogButtonKind.Raised), new DialogButton(Close, DialogButtonKind.Filled)];

    /// <summary>The answer to a dialog of this flow.</summary>
    public static ImportChoice Answer(DialogRequest dialog, int answer)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        if (answer < 0 || answer >= dialog.Buttons.Count)
        {
            return ImportChoice.Cancel;
        }

        return dialog.Buttons[answer].Text switch
        {
            ImportAndRewrite => ImportChoice.Rewrite,
            ImportAsWritten or Import => ImportChoice.AsWritten,
            PickAnother => ImportChoice.PickAnother,
            _ => ImportChoice.Cancel,
        };
    }

    /// <summary>"From <c>agents</c> into <c>.saffron/</c> in this project: 11 agents and the skill <c>engineering-rules</c>."</summary>
    public static IReadOnlyList<DialogRun> Body(ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        List<DialogRun> runs = [new("From "), new(Clean(preview.From), DialogRunStyle.Literal), new(" into ")];
        runs.Add(preview.Into == ImportTarget.Project
            ? new DialogRun(AppIdentity.ProjectFolderName + "/", DialogRunStyle.Literal)
            : new DialogRun("~/" + AppIdentity.GlobalFolderName + "/", DialogRunStyle.Literal));
        runs.Add(new DialogRun(preview.Into == ImportTarget.Project ? " in this project: " : " in your home folder: "));
        if (preview.Agents.Count > 0)
        {
            runs.Add(new DialogRun(Count(preview.Agents.Count, "agent", "agents")));
        }

        if (preview.Skills.Count > 0)
        {
            runs.Add(new DialogRun(preview.Agents.Count > 0 ? " and " : string.Empty));
            if (preview.Skills.Count == 1)
            {
                runs.Add(new DialogRun("the skill "));
                runs.Add(new DialogRun(Clean(preview.Skills[0]), DialogRunStyle.Literal));
            }
            else
            {
                runs.Add(new DialogRun(Count(preview.Skills.Count, "skill", "skills")));
            }
        }

        runs.Add(new DialogRun("."));
        return runs;
    }

    /// <summary>One row per kind of finding, in the frame's order; the flagged lines last.</summary>
    public static IReadOnlyList<DialogFinding> Findings(ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        List<DialogFinding> rows = [];
        void Row(DialogFindingMark mark, int count, string one, string many, IEnumerable<string> names, bool open = false)
        {
            if (count > 0)
            {
                rows.Add(new DialogFinding(mark, count, count == 1 ? one : many, [.. names], open));
            }
        }

        ImportNotice[] Of(ImportNoticeKind kind) => [.. preview.Notices.Where(notice => notice.Kind == kind)];
        static IEnumerable<string> Names(IEnumerable<ImportNotice> notices) => notices.Select(notice => Clean(notice.Name)).Distinct(StringComparer.Ordinal);

        Row(DialogFindingMark.Ok, preview.Agents.Count, "agent to import", "agents to import", preview.Agents.Select(name => Clean(name)), open: true);
        string[] shared = preview.SharedSkill is { } skill && preview.Skills.Contains(skill, StringComparer.Ordinal) ? [skill] : [];
        Row(DialogFindingMark.Ok, shared.Length, "skill made from the shared files (RULES.md, rules/, templates/)", string.Empty, shared.Select(name => Clean(name)));
        string[] skills = [.. preview.Skills.Except(shared, StringComparer.Ordinal)];
        Row(DialogFindingMark.Ok, skills.Length, "skill to import", "skills to import", skills.Select(name => Clean(name)));

        // DQ-107: then what changes on the way in (cut descriptions, tools and models left out, links not brought in, and the
        // summary-only agents), what is left alone (kept, not imported, can't read), and the flagged lines last.
        ImportNotice[] shortened = Of(ImportNoticeKind.DescriptionShortened);
        string limit = shortened.Select(notice => Number(notice.Detail)).DefaultIfEmpty(0).Max().ToString("N0", CultureInfo.InvariantCulture);
        Row(DialogFindingMark.Info, shortened.Length, $"description cut to {limit} characters", $"descriptions cut to {limit} characters", Names(shortened));

        string[] leftOut = [.. LeftOut(preview)];
        Row(DialogFindingMark.Info, leftOut.Length, "tool or model left out (not on Saffron's list, or not offered by the provider)", "tools and models left out (not on Saffron's list, or not offered by the provider)", leftOut);

        ImportNotice[] links = Of(ImportNoticeKind.LinksNotBrought);
        Row(DialogFindingMark.Info, links.Sum(notice => Number(notice.Detail)), "link to a file outside the folder not brought in", "links to files outside the folder not brought in", Names(links));

        ImportNotice[] summaryOnly = Of(ImportNoticeKind.SummaryOnly);
        Row(DialogFindingMark.Info, summaryOnly.Length, "agent returns only a summary: its role isn't one Saffron knows", "agents return only a summary: their role isn't one Saffron knows", Names(summaryOnly));

        ImportNotice[] changed = Of(ImportNoticeKind.KeptChanged);
        Row(DialogFindingMark.Info, changed.Length, "file kept as it is: changed since an earlier import", "files kept as they are: changed since an earlier import", Names(changed));
        ImportNotice[] foreign = Of(ImportNoticeKind.KeptNotImported);
        Row(DialogFindingMark.Info, foreign.Length, "file kept as it is: not written by an import", "files kept as they are: not written by an import", Names(foreign));

        ImportNotice[] orchestrators = Of(ImportNoticeKind.Orchestrator);
        Row(DialogFindingMark.Left, orchestrators.Length, "not imported: it drives other agents, which workflows do here", "not imported: they drive other agents, which workflows do here", Names(orchestrators));
        ImportNotice[] git = Of(ImportNoticeKind.GitFolderLeftOut);
        Row(DialogFindingMark.Left, git.Length, "left out: its git folder", "left out: their git folders", Names(git));
        ImportNotice[] problems = Of(ImportNoticeKind.Problem);
        Row(DialogFindingMark.Left, problems.Length, "file Saffron can't read: not text, or not UTF-8", "files Saffron can't read: not text, or not UTF-8",
            problems.Select(notice => notice.Detail is { } detail ? $"{Clean(notice.Name)} ({Clean(detail, int.MaxValue)})" : Clean(notice.Name)));

        Row(DialogFindingMark.Warn, preview.ConflictLines, "line tells agents to branch, commit, push or open pull requests", "lines tell agents to branch, commit, push or open pull requests",
            Of(ImportNoticeKind.ConflictingLines).Select(notice => $"{Clean(notice.Name)} ({Number(notice.Detail).ToString(CultureInfo.InvariantCulture)})"));
        return rows;
    }

    /// <summary>Each tool or model left out, with the agents it is left out of: "WebFetch (reviewer, infosec)".</summary>
    private static IEnumerable<string> LeftOut(ImportPreview preview)
    {
        IEnumerable<(string Item, string Agent)> tools = preview.Notices
            .Where(notice => notice.Kind is ImportNoticeKind.ToolsLeftOut or ImportNoticeKind.ToolsNarrowed or ImportNoticeKind.ModelLeftOut)
            .SelectMany(notice => (notice.Detail ?? string.Empty).Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(item => (Item: item, Agent: notice.Name)));
        return tools
            .GroupBy(pair => pair.Item, pair => pair.Agent, StringComparer.Ordinal)
            .Select(group => $"{Clean(group.Key)} ({string.Join(", ", group.Distinct(StringComparer.Ordinal).Select(agent => Clean(agent)))})");
    }

    /// <summary>The dialog for an import that could not be previewed or done: its reason and Close.</summary>
    /// <param name="fromFolder">False for a package, a Git address or Import again (feature 0012): the dialog is the skill's and
    /// a source that cannot be read says only why.</param>
    public static DialogRequest RefusedDialog(ImportRefusal reason, string? detail, ImportTarget into, bool fromFolder = true) =>
        reason == ImportRefusal.NothingToImport && fromFolder
            ? NothingDialog(detail)
            : new(
                fromFolder ? Title : SkillTitle,
                [new DialogRun(fromFolder ? Reason(reason, detail, into) : SourceReason(reason, detail, into))], [], [new DialogButton(Close, DialogButtonKind.Ghost)], 0, 0);

    /// <summary>Why a skill from a package, a Git address or Import again was not previewed or imported: the engine's sentence when it has one.</summary>
    public static string SourceReason(ImportRefusal reason, string? detail, ImportTarget into) => reason switch
    {
        ImportRefusal.FolderUnreadable when detail is not null => Clean(detail, MaxSourceReason),
        ImportRefusal.FolderUnreadable or ImportRefusal.NothingToImport => "The skill could not be read.",
        ImportRefusal.SourceChanged => "The skill, or what was already imported, changed after the preview. Nothing was imported; try again.",
        _ => Reason(reason, detail, into),
    };

    /// <summary>The longest engine sentence a refusal shows, in code points.</summary>
    private const int MaxSourceReason = 240;

    public static string Reason(ImportRefusal reason, string? detail, ImportTarget into) => reason switch
    {
        ImportRefusal.NothingToImport => "This folder has no agents or skills to import.",
        ImportRefusal.FolderUnreadable => "The folder could not be read" + (detail is null ? "." : $": {detail}"),
        ImportRefusal.TargetUnwritable => $"Saffron could not write to {(into == ImportTarget.Project ? AppIdentity.ProjectFolderName + "/" : "~/" + AppIdentity.GlobalFolderName + "/")}: it, or its agents or skills folder, is a link or cannot be written." + (detail is null ? string.Empty : $" {detail}"),
        ImportRefusal.SourceChanged => "The folder, or what was already imported, changed after the preview. Nothing was imported; try again.",
        ImportRefusal.AlreadySaffron => $"This is a {AppIdentity.ProjectFolderName} folder: its agents are already Saffron's. Open its project instead.",
        ImportRefusal.PreviewExpired => "The preview was more than ten minutes old. Nothing was imported; try again.",
        _ => "The agents could not be imported.",
    };

    /// <summary>
    /// A string from the imported folder as the dialog shows it, cut to <paramref name="max"/> code points (infosec 3c,
    /// I-1). The engine has already drawn each hidden character as U+FFFD by the shared rule (infosec L-5 of the 2026-12-07
    /// answers); this walks code points too, so a control, format character or separator outside the basic plane is
    /// caught here as well, and the cut never leaves half of a surrogate pair.
    /// </summary>
    public static string Clean(string text, int max = 64)
    {
        ArgumentNullException.ThrowIfNull(text);
        System.Text.StringBuilder shown = new(Math.Min(text.Length, max));
        int count = 0;
        foreach (System.Text.Rune rune in text.EnumerateRunes())
        {
            if (count++ == max)
            {
                break;
            }

            shown.Append(System.Text.Rune.GetUnicodeCategory(rune)
                is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                ? System.Text.Rune.ReplacementChar.ToString()
                : rune.ToString());
        }

        return shown.ToString();
    }

    private static int Number(string? text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : 0;

    private static string Count(int count, string one, string many) => string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? one : many)}");
}
