using System.Globalization;
using System.Text;
using Saffron.Contracts.Changes;
using Saffron.Contracts.Commits;
using Saffron.UI.Controls;
using Saffron.UI.Threads;

namespace Saffron.UI.Commits;

/// <summary>
/// Feature 0057, AC-2: what the Commit panel says of the commits that Saffron didn't make, all of it provisional. In My checkout they can be the user's own, and a merge brings in other
/// people's, so the words say what Saffron knows and nothing of who made them.
/// </summary>
internal static class OutsideCommitSentences
{
    public const string Title = "Commits not made by Saffron";

    /// <summary>The button beside the line.</summary>
    public const string See = "See them";

    /// <summary>What a screen reader says for it.</summary>
    public const string SeeName = "See the commits that Saffron didn't make";

    private const string Unread = "Saffron couldn't check which of the commits to push it made. Look at them before you push.";

    private const string CommitFirst = " Commit first, then push.";

    private const string Body = "Saffron has no record of making these, and it can't tell who did. No review looked at them.";

    private const string NotCheckedUnread = "Saffron couldn't tell whether git was told not to look at some files.";

    private const string Indent = "    ";

    /// <summary>The longest of the words before a path, so that the paths stand in one column.</summary>
    private const int KindWidth = 10;

    /// <summary>The one line over Push, or over Commit while there is something to commit.</summary>
    public static string Line(OutsideCommits outside, bool commitsFirst)
    {
        ArgumentNullException.ThrowIfNull(outside);
        string said = outside.IsUnread ? Unread : $"{Made(outside)}{InTheEndOnly(outside, " ")}{NotChecked(outside)}";
        return commitsFirst ? said + CommitFirst : said;
    }

    /// <summary>The list the line opens: each commit with its files, and how each file ends up.</summary>
    public static DialogRequest List(OutsideCommits outside)
    {
        ArgumentNullException.ThrowIfNull(outside);
        List<IReadOnlyList<DialogRun>> warnings = [];
        if (InTheEndOnly(outside, string.Empty) is { Length: > 0 } only)
        {
            warnings.Add([new DialogRun(only + " A push sends that too, and it stays in the history.")]);
        }

        if (outside.NotLookedAtUnread)
        {
            warnings.Add([new DialogRun(NotCheckedUnread)]);
        }

        return new DialogRequest(Title, [new DialogRun(Body)], warnings, [new DialogButton(FileViewSentences.Close, DialogButtonKind.Raised)], FocusedButton: 0, CancelButton: 0, DialogWidth.Wide, Text: DialogText.Of(Listed(outside)))
        {
            IsAskedFor = true,
            Caption = Which(outside),
        };
    }

    private static string Made(OutsideCommits outside)
    {
        bool one = outside.Count == 1;
        return $"{Which(outside)} {(one ? "wasn't" : "weren't")} made by Saffron, and no review looked at {(one ? "it" : "them")}.";
    }

    /// <summary>Out of the commits to push only when that is known to be true of all of them.</summary>
    private static string Which(OutsideCommits outside) => (outside.OfCommits, outside.IsAtLeast) switch
    {
        (null, bool atLeast) => $"{(atLeast ? "At least " : string.Empty)}{Number(outside.Count)} {(outside.Count == 1 ? "commit" : "commits")} since the thread started",
        (_, true) => $"At least {Number(outside.Count)} of the commits to push",
        (int of, _) when outside.OfIsAtLeast => $"{Number(outside.Count)} of the {Number(of)} or more commits to push",
        (1, _) => "The commit to push",
        (int of, _) when of == outside.Count => $"The {Number(outside.Count)} commits to push",
        (int of, _) => $"{Number(outside.Count)} of the {Number(of)} commits to push",
    };

    /// <summary>Of the commits that are listed: of the others Saffron didn't look.</summary>
    private static string InTheEndOnly(OutsideCommits outside, string before)
    {
        int holding = outside.Listed.Count(commit => commit.NotInTheEnd > 0);
        return holding == 0 ? string.Empty
            : $"{before}{(outside.Count == 1 ? "It holds" : $"{Number(holding)} of them {(holding == 1 ? "holds" : "hold")}")} something that the final files don't.";
    }

    private static string NotChecked(OutsideCommits outside)
    {
        int files = outside.NotLookedAt.Count + outside.MoreNotLookedAt;
        return outside.NotLookedAtUnread ? " " + NotCheckedUnread
            : files == 0 ? string.Empty
            : files == 1 ? " 1 file wasn't checked: git was told not to look at it."
            : $" {Number(files)} files weren't checked: git was told not to look at them.";
    }

    private static string Listed(OutsideCommits outside)
    {
        List<string> parts = [.. outside.Listed.Select(Listed)];
        if (outside.MoreCommits > 0)
        {
            parts.Add($"and {Number(outside.MoreCommits)} more {(outside.MoreCommits == 1 ? "commit" : "commits")}");
        }

        if (outside.NotLookedAt.Count > 0)
        {
            StringBuilder files = new("Not checked, as git was told not to look at them:");
            foreach (string path in outside.NotLookedAt)
            {
                files.Append('\n').Append(Indent).Append(path);
            }

            parts.Add(files.Append(MoreFiles(outside.MoreNotLookedAt)).ToString());
        }

        return string.Join("\n\n", parts);
    }

    private static string Listed(OutsideCommit commit)
    {
        StringBuilder said = new(commit.ShortId);
        said.Append("  ").Append(commit.Subject);
        foreach (OutsideCommitFile file in commit.Files)
        {
            said.Append('\n').Append(Indent).Append(KindOf(file.Kind).PadRight(KindWidth)).Append(file.Path).Append(file.InTheEnd switch
            {
                InTheEnd.Gone => "  (gone since)",
                InTheEnd.Changed => "  (changed since)",
                _ => string.Empty,
            });
        }

        said.Append(MoreFiles(commit.MoreFiles));
        if (commit.IsUnread)
        {
            said.Append('\n').Append(Indent).Append("Saffron couldn't read all of what this one changed");
        }
        else if (commit.Files.Count == 0)
        {
            said.Append('\n').Append(Indent).Append("No files");
        }

        return said.ToString();
    }

    private static string MoreFiles(int more) => more == 0 ? string.Empty : $"\n{Indent}and {Number(more)} more {(more == 1 ? "file" : "files")}";

    private static string KindOf(ChangeKind kind) => kind switch
    {
        ChangeKind.Added => "Added",
        ChangeKind.Deleted => "Deleted",
        ChangeKind.Renamed => "Renamed",
        _ => "Modified",
    };

    private static string Number(int number) => number.ToString("N0", CultureInfo.InvariantCulture);
}
