using System.Globalization;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;

namespace Saffron.UI.Threads;

/// <summary>
/// The words of "Import agents from a folder" (feature 0009, section 7). There is no frame for them yet: each is a
/// PLACEHOLDER (DQ-87), in the delete dialog's pattern: a body naming what happens, one warning row per kind of notice.
/// </summary>
public static class ImportSentences
{
    /// <summary>The pinned item at the foot of the agent chip's list.</summary>
    public const string Choice = "Import agents from a folder…";

    public const string Title = "Import agents";

    public const string NothingTitle = "Nothing to import";

    public const string Cancel = "Cancel";

    public const string Import = "Import";

    public const string ImportAsWritten = "Import as written";

    public const string ImportAndRewrite = "Import and rewrite";

    public const string Close = "Close";

    /// <summary>At most this many names in one row; the rest are counted.</summary>
    private const int NamesShown = 4;

    /// <summary>The preview's buttons, in the order drawn: Cancel first and focused, the rewrite at the right (raised).</summary>
    public static DialogRequest PreviewDialog(ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!preview.HasAnything)
        {
            return new DialogRequest(NothingTitle, [new DialogRun("Everything in this folder is already here, or cannot be imported.")], Warnings(preview), [new DialogButton(Close, DialogButtonKind.Ghost)], 0, 0, DialogWidth.Wide);
        }

        IReadOnlyList<DialogButton> buttons = preview.ConflictLines > 0
            ? [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(ImportAsWritten, DialogButtonKind.Ghost), new DialogButton(ImportAndRewrite, DialogButtonKind.Raised)]
            : [new DialogButton(Cancel, DialogButtonKind.Ghost), new DialogButton(Import, DialogButtonKind.Raised)];
        return new DialogRequest(Title, Body(preview), Warnings(preview), buttons, FocusedButton: 0, CancelButton: 0, DialogWidth.Wide);
    }

    /// <summary>The answer to a preview dialog: null to cancel, otherwise whether to rewrite.</summary>
    public static bool? Answer(DialogRequest dialog, int answer)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        if (answer <= 0 || answer >= dialog.Buttons.Count || dialog.Title == NothingTitle)
        {
            return null;
        }

        return dialog.Buttons[answer].Text == ImportAndRewrite;
    }

    /// <summary>"From <c>source</c> into <c>.saffron/</c> in <b>app</b>: 11 agents and 1 skill. The folder is left as it is."</summary>
    public static IReadOnlyList<DialogRun> Body(ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        List<DialogRun> runs = [new("From "), new(preview.From, DialogRunStyle.Mono), new(" into ")];
        if (preview.Into == ImportTarget.Project)
        {
            runs.Add(new DialogRun(AppIdentity.ProjectFolderName + "/", DialogRunStyle.Mono));
            runs.Add(new DialogRun(" in "));
            runs.Add(new DialogRun(preview.ProjectName ?? string.Empty, DialogRunStyle.Strong));
        }
        else
        {
            runs.Add(new DialogRun("~/" + AppIdentity.GlobalFolderName + "/", DialogRunStyle.Mono));
            runs.Add(new DialogRun(", for every project"));
        }

        runs.Add(new DialogRun($": {Count(preview.Agents.Count, "agent")} and {Count(preview.Skills.Count, "skill")}. The folder is left as it is; later changes to it don't follow."));
        return runs;
    }

    /// <summary>One row per kind of notice, in the order the user should weigh them; the conflicting lines last.</summary>
    public static IReadOnlyList<IReadOnlyList<DialogRun>> Warnings(ImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        List<IReadOnlyList<DialogRun>> rows = [];
        void Row(ImportNoticeKind kind, string lead, string? tail = null)
        {
            ImportNotice[] notices = [.. preview.Notices.Where(notice => notice.Kind == kind)];
            if (notices.Length > 0)
            {
                rows.Add([new DialogRun(lead), .. Names(notices.Select(notice => notice.Name)), new DialogRun(tail ?? ".")]);
            }
        }

        foreach (ImportNotice problem in preview.Notices.Where(notice => notice.Kind == ImportNoticeKind.Problem).Take(NamesShown))
        {
            rows.Add([new DialogRun("Not imported: "), new DialogRun(Clean(problem.Name), DialogRunStyle.Mono), new DialogRun($". {Clean(problem.Detail ?? string.Empty, int.MaxValue)}")]);
        }

        int moreProblems = preview.Notices.Count(notice => notice.Kind == ImportNoticeKind.Problem) - NamesShown;
        if (moreProblems > 0)
        {
            rows.Add([new DialogRun($"And {Count(moreProblems, "more file")} with a problem.")]);
        }

        Row(ImportNoticeKind.Orchestrator, "Not imported: ", ". They drive other agents; workflows will do that.");
        Row(ImportNoticeKind.KeptChanged, "Kept as they are, changed since they were imported: ");
        Row(ImportNoticeKind.KeptNotImported, "Kept as they are, not written by an import: ");
        foreach (IGrouping<string, ImportNotice> tool in preview.Notices.Where(notice => notice.Kind == ImportNoticeKind.ToolsLeftOut)
            .SelectMany(notice => (notice.Detail ?? string.Empty).Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(name => (Tool: name, Notice: notice)))
            .GroupBy(pair => pair.Tool, pair => pair.Notice, StringComparer.Ordinal)
            .Take(NamesShown))
        {
            rows.Add([new DialogRun(Clean(tool.Key), DialogRunStyle.Mono), new DialogRun(" is left out of "), .. Names(tool.Select(notice => notice.Name)), new DialogRun(": Saffron does not offer it.")]);
        }

        foreach (ImportNotice narrowed in preview.Notices.Where(notice => notice.Kind == ImportNoticeKind.ToolsNarrowed).Take(NamesShown))
        {
            rows.Add([new DialogRun(Clean(narrowed.Name), DialogRunStyle.Mono), new DialogRun($" does not get {Clean(narrowed.Detail ?? string.Empty)}: its file forbids them.")]);
        }

        Row(ImportNoticeKind.ModelLeftOut, "Their model is left out, as the provider does not list it: ");
        Row(ImportNoticeKind.SummaryOnly, "Return only a summary, as Saffron has no fields for their role: ");
        Row(ImportNoticeKind.DescriptionShortened, "Description shortened to 500 characters: ");
        int links = preview.Notices.Where(notice => notice.Kind == ImportNoticeKind.LinksNotBrought)
            .Sum(notice => int.TryParse(notice.Detail, NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : 0);
        if (links > 0)
        {
            rows.Add([new DialogRun($"{Count(links, "link")} to files not brought in, kept as written, in "),
                .. Names(preview.Notices.Where(notice => notice.Kind == ImportNoticeKind.LinksNotBrought).Select(notice => notice.Name)), new DialogRun(".")]);
        }

        if (preview.ConflictLines > 0)
        {
            rows.Add([new DialogRun($"{Count(preview.ConflictLines, "line")} {(preview.ConflictLines == 1 ? "tells" : "tell")} the agent to branch, commit, push or open a pull request, which Saffron does itself. "
                + "Import and rewrite adds a note at the top of each file that has one.")]);
        }

        return rows;
    }

    /// <summary>The dialog for an import that could not be previewed or done: its reason and Close.</summary>
    public static DialogRequest RefusedDialog(ImportRefusal reason, string? detail, ImportTarget into) =>
        new(Title, [new DialogRun(Reason(reason, detail, into))], [], [new DialogButton(Close, DialogButtonKind.Ghost)], 0, 0);

    public static string Reason(ImportRefusal reason, string? detail, ImportTarget into) => reason switch
    {
        ImportRefusal.NothingToImport => "This folder has no agents or skills to import. Pick a folder with an agents folder in it, or the project that holds one.",
        ImportRefusal.FolderUnreadable => "The folder could not be read" + (detail is null ? "." : $": {detail}"),
        ImportRefusal.TargetUnwritable => $"Saffron could not write to {(into == ImportTarget.Project ? AppIdentity.ProjectFolderName + "/" : "~/" + AppIdentity.GlobalFolderName + "/")}: it, or its agents or skills folder, is a link or cannot be written." + (detail is null ? string.Empty : $" {detail}"),
        ImportRefusal.SourceChanged => "The folder, or what was already imported, changed after the preview. Nothing was imported; try again.",
        ImportRefusal.AlreadySaffron => $"This is a {AppIdentity.ProjectFolderName} folder: its agents are already Saffron's. Open its project instead.",
        ImportRefusal.PreviewExpired => "The preview was more than ten minutes old. Nothing was imported; try again.",
        _ => "The agents could not be imported.",
    };

    private static IEnumerable<DialogRun> Names(IEnumerable<string> names)
    {
        string[] all = [.. names.Distinct(StringComparer.Ordinal)];
        for (int index = 0; index < Math.Min(all.Length, NamesShown); index++)
        {
            if (index > 0)
            {
                yield return new DialogRun(", ");
            }

            yield return new DialogRun(Clean(all[index]), DialogRunStyle.Mono);
        }

        if (all.Length > NamesShown)
        {
            yield return new DialogRun($" and {all.Length - NamesShown} more");
        }
    }

    /// <summary>
    /// A string from the imported folder as the dialog shows it: control and format characters (bidi marks among them)
    /// become U+FFFD, and it is cut to <paramref name="max"/> characters (infosec 3c, I-1).
    /// </summary>
    public static string Clean(string text, int max = 64)
    {
        ArgumentNullException.ThrowIfNull(text);
        System.Text.StringBuilder shown = new(Math.Min(text.Length, max));
        foreach (char character in text.AsSpan(0, Math.Min(text.Length, max)))
        {
            shown.Append(char.GetUnicodeCategory(character) is UnicodeCategory.Control or UnicodeCategory.Format ? '\uFFFD' : character);
        }

        return shown.ToString();
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : string.Create(CultureInfo.InvariantCulture, $"{count} {noun}s");
}
