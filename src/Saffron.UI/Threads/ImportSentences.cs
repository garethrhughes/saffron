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
/// The words of "Import agents from a folder" (feature 0009, section 7) as the designer drew them (AgentsSheet, DQ-87,
/// simplified after review): one 600 px dialog, used from the agent chip's list and from the Agents and skills side panel.
/// The sentence names the folder and the destination in Geist Mono; then three rows, each with its count and opening to
/// its list: what will be imported; what was left out or changed on the way in (DQ-107's kinds are lines of its list);
/// the flagged lines, last and the only one in warn. With flagged lines a checkbox, on: add an "In Saffron" note to those
/// files. Cancel (focused) and Import (filled).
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

    /// <summary>The checkbox under the rows when lines are flagged; on by default (DQ-87 simplified).</summary>
    public const string RewriteCheck = "Add an \"In Saffron\" note to those files";

    public const string RewriteDetail = "So agents leave committing to you. Their own words are left alone.";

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

        DialogCheck? rewrite = preview.ConflictLines > 0 ? new DialogCheck(RewriteCheck, RewriteDetail, IsChecked: true) : null;
        IReadOnlyList<DialogButton> buttons = [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(Import, DialogButtonKind.Filled)];
        string title = preview.Agents.Count == 0 && preview.Skills.Count == 1 && preview.SharedSkill is null ? SkillTitle : Title;
        return new DialogRequest(title, Body(preview), [], buttons, FocusedButton: 0, CancelButton: 0, DialogWidth.Import, Findings(preview), rewrite);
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

    /// <summary>The answer to a dialog of this flow: Import rewrites when the dialog has the checkbox and it was on.</summary>
    public static ImportChoice Answer(DialogRequest dialog, DialogAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        if (answer.Button < 0 || answer.Button >= dialog.Buttons.Count)
        {
            return ImportChoice.Cancel;
        }

        return dialog.Buttons[answer.Button].Text switch
        {
            Import when dialog.Check is not null && answer.Checked => ImportChoice.Rewrite,
            Import => ImportChoice.AsWritten,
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

    /// <summary>
    /// The three rows (DQ-87 simplified): what will be imported; what was left out or changed on the way in, one line per
    /// kind; the flagged lines. A row with nothing in it is not shown. The first row starts open when it is the only one.
    /// </summary>
    public static IReadOnlyList<DialogFinding> Findings(ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        List<DialogFinding> rows = [];

        // What comes in: the agents, then the skills; the skill made from the shared files says so.
        string[] skills = [.. preview.Skills.Select(name => name == preview.SharedSkill ? $"{Clean(name)} (from RULES.md, rules/, templates/)" : Clean(name))];
        string[] incoming = [.. preview.Agents.Select(name => Clean(name)), .. skills];
        string what = (preview.Agents.Count, preview.Skills.Count) switch
        {
            (0, 1) => "skill to import",
            (0, _) => "skills to import",
            (1, 0) => "agent to import",
            (_, 0) => "agents to import",
            _ => "agents and skills to import",
        };
        if (incoming.Length > 0)
        {
            rows.Add(new DialogFinding(DialogFindingMark.Ok, incoming.Length, what, incoming));
        }

        (int count, string[] lines) = Changes(preview);
        if (count > 0)
        {
            rows.Add(new DialogFinding(DialogFindingMark.Info, count, count == 1 ? "thing left out or changed on the way in" : "things left out or changed on the way in", lines, OnePerLine: true));
        }

        if (preview.ConflictLines > 0)
        {
            rows.Add(new DialogFinding(
                DialogFindingMark.Warn,
                preview.ConflictLines,
                preview.ConflictLines == 1 ? "line tells agents to commit, push or open pull requests" : "lines tell agents to commit, push or open pull requests",
                [.. preview.Notices.Where(notice => notice.Kind == ImportNoticeKind.ConflictingLines)
                    .Select(notice => $"{Clean(notice.Name)} ({Number(notice.Detail).ToString(CultureInfo.InvariantCulture)})")]));
        }

        if (rows.Count == 1 && rows[0].Mark == DialogFindingMark.Ok)
        {
            rows[0] = rows[0] with { IsOpen = true };
        }

        return rows;
    }

    /// <summary>
    /// What was left out or changed on the way in, one line per kind with its count and names, in the frame's order:
    /// agents that drive others, summary-only roles, tools and models, agents left without the shared skill, agents that write without Read, cut descriptions, outside links, git folders, files
    /// kept, files Saffron can't read (DQ-107's two kinds among them).
    /// </summary>
    private static (int Count, string[] Lines) Changes(ImportPreview preview)
    {
        int total = 0;
        List<string> lines = [];
        void Line(int count, string one, string many, IEnumerable<string> names)
        {
            if (count > 0)
            {
                total += count;
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? one : many)}: {string.Join(", ", names)}"));
            }
        }

        ImportNotice[] Of(ImportNoticeKind kind) => [.. preview.Notices.Where(notice => notice.Kind == kind)];
        static string[] Names(IEnumerable<ImportNotice> notices) => [.. notices.Select(notice => Clean(notice.Name)).Distinct(StringComparer.Ordinal)];

        ImportNotice[] orchestrators = Of(ImportNoticeKind.Orchestrator);
        Line(orchestrators.Length, "agent not imported, as it drives other agents and workflows do that here", "agents not imported, as they drive other agents and workflows do that here", Names(orchestrators));

        ImportNotice[] summaryOnly = Of(ImportNoticeKind.SummaryOnly);
        Line(summaryOnly.Length, "agent returns only a summary, as its role isn't one Saffron knows", "agents return only a summary, as their role isn't one Saffron knows", Names(summaryOnly));

        string[] leftOut = [.. LeftOut(preview)];
        Line(leftOut.Length, "tool or model left out, not on Saffron's list or not offered by the provider", "tools and models left out, not on Saffron's list or not offered by the provider", leftOut);

        // DQ-141, as built: an agent with no Read imported without the shared skill.
        ImportNotice[] noRules = Of(ImportNoticeKind.SharedSkillLeftOut);
        Line(noRules.Length, "agent left without the shared rules, as it has no Read to read them with", "agents left without the shared rules, as they have no Read to read them with", Names(noRules));

        // Feature 0032, AC-3: an agent that writes without Read is written as it is and won't load until Read is added.
        ImportNotice[] noRead = Of(ImportNoticeKind.WritesWithoutRead);
        Line(noRead.Length, "agent won't load until Read is added to its tools, as it can write or edit files", "agents won't load until Read is added to their tools, as they can write or edit files", Names(noRead));

        ImportNotice[] shortened = Of(ImportNoticeKind.DescriptionShortened);
        string limit = shortened.Select(notice => Number(notice.Detail)).DefaultIfEmpty(0).Max().ToString("N0", CultureInfo.InvariantCulture);
        Line(shortened.Length, $"description cut to {limit} characters", $"descriptions cut to {limit} characters", Names(shortened));

        ImportNotice[] links = Of(ImportNoticeKind.LinksNotBrought);
        Line(links.Sum(notice => Number(notice.Detail)), "link to a file outside the folder not brought in", "links to files outside the folder not brought in", Names(links));

        ImportNotice[] git = Of(ImportNoticeKind.GitFolderLeftOut);
        Line(git.Length, "git folder left out", "git folders left out", Names(git));

        ImportNotice[] changed = Of(ImportNoticeKind.KeptChanged);
        Line(changed.Length, "file kept as it is, changed since an earlier import", "files kept as they are, changed since an earlier import", Names(changed));
        ImportNotice[] foreign = Of(ImportNoticeKind.KeptNotImported);
        Line(foreign.Length, "file kept as it is, not written by an import", "files kept as they are, not written by an import", Names(foreign));

        ImportNotice[] problems = Of(ImportNoticeKind.Problem);
        Line(problems.Length, "file Saffron can't read, not text or not UTF-8", "files Saffron can't read, not text or not UTF-8",
            problems.Select(notice => notice.Detail is { } detail ? $"{Clean(notice.Name)} ({Clean(detail, MaxSourceReason)})" : Clean(notice.Name)));
        return (total, [.. lines]);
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

    /// <summary>The most names of what was written the part-way sentence lists before it counts the rest.</summary>
    private const int MaxPartialNames = 5;

    /// <summary>The title of the dialog for an import that stopped part way (DQ-133).</summary>
    public const string PartialTitle = "The import stopped part way";

    /// <summary>An import that stopped part way (review 0001, 3c m-2): what was written, and Close.</summary>
    public static DialogRequest PartialDialog(ImportPartial partial, ImportTarget into)
    {
        ArgumentNullException.ThrowIfNull(partial);
        string[] written = [.. partial.Agents.Concat(partial.Skills).Select(name => Clean(name))];
        string names = written.Length <= MaxPartialNames
            ? string.Join(", ", written)
            : string.Join(", ", written.Take(MaxPartialNames)) + string.Create(CultureInfo.InvariantCulture, $" and {written.Length - MaxPartialNames} more");

        // DQ-133: the sentence as built, under its own title, from a folder or any skill source alike.
        string sentence = $"A file couldn't be written to {Folder(into)}, so the import stopped part way. Imported: {names}.";
        return new(PartialTitle, [new DialogRun(sentence)], [], [new DialogButton(Close, DialogButtonKind.Ghost)], 0, 0);
    }

    /// <summary>The target folder as the sentences write it.</summary>
    private static string Folder(ImportTarget into) =>
        into == ImportTarget.Project ? AppIdentity.ProjectFolderName + "/" : "~/" + AppIdentity.GlobalFolderName + "/";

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
        ImportRefusal.TargetUnwritable => $"Saffron could not write to {Folder(into)}: it, or its agents or skills folder, is a link or cannot be written." + (detail is null ? string.Empty : $" {detail}"),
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
