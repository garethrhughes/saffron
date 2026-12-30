using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// <c>Saffron.Git</c> is the only place git arguments appear (feature 0004, section 3.3; D-6), as the adapter is for the
/// CLI's flags. Every other production project is searched for the options only Saffron's own git commands use and for
/// a process started as <c>git</c>. Git subcommand names alone are not searched: the permission guard lists them as
/// words to recognise in an agent's command (section 6.2), which is not running git.
/// </summary>
public sealed partial class GitArgumentsTests
{
    private const string GitProject = "Saffron.Git";

    /// <summary>
    /// The permission guard (feature 0004, section 6.2) lists git's global options to recognise them in an agent's command;
    /// it runs no git. Departure X2c-B6: exempt by name, and checked below to start no process.
    /// </summary>
    private const string Guard = "src/Saffron.Core/Permissions/GitGuard.cs";

    /// <summary>The guard's tables of each subcommand's options (feature 0054, AC-6a), exempt and checked as the guard is.</summary>
    private const string GuardTables = "src/Saffron.Core/Permissions/GitOptions.cs";

    /// <summary>
    /// The list of publishing commands the checker is never asked about (feature 0046, AC-5) names <c>gem push</c>, <c>nuget push</c>,
    /// <c>docker push</c> and others like them. Only that one word is let through, and only there; every other git argument in it is still found.
    /// </summary>
    private const string PublishList = "src/Saffron.Core/Permissions/PublishForms.cs";

    private static readonly string[] SourcePatterns = ["*.cs", "*.xaml", "*.csproj", "*.txt", "*.json"];

    [GeneratedRegex(@"""--(no-pager|path-format=|show-toplevel|git-common-dir|is-bare-repository|show-prefix|show-scope|porcelain|untracked-files=|sort=-committerdate|reason|literal-pathspecs|no-ext-diff|no-textconv|force-remove|exclude-standard|ignore-submodules=|initial-branch=|object-format=|diff-algorithm=|no-gpg-sign|pathspec-from-file=|pathspec-file-nul|cleanup=|ignored=|no-verify|set-upstream|no-follow-tags|no-recurse-submodules|force-with-lease|mirror|no-show-signature|name-only)|""push""|""credential"",\s*""(fill|approve|reject|store|erase|capability)""|""GIT_(INDEX_FILE|ATTR_NOSYSTEM|AUTHOR_DATE|COMMITTER_DATE)""|""worktree"",\s*""(add|remove|unlock|lock|prune|repair)""|(FileName\s*=|ProcessStartInfo\(|Process\.Start\()\s*""git""")]
    private static partial Regex GitArgument();

    [Fact]
    public void No_git_argument_is_written_outside_Saffron_Git()
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != GitProject))
        {
            foreach (string file in SourceFiles(project).Where(file => Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/') is not (Guard or GuardTables)))
            {
                string[] lines = File.ReadAllLines(file);
                bool publishList = Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/') == PublishList;
                for (int index = 0; index < lines.Length; index++)
                {
                    if (GitArgument().IsMatch(publishList ? lines[index].Replace("\"push\"", string.Empty, StringComparison.Ordinal) : lines[index]))
                    {
                        found.Add($"{Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/')}:{index + 1}: {lines[index].Trim()}");
                    }
                }
            }
        }

        found.ShouldBeEmpty();
    }

    [Fact]
    public void The_list_of_publishing_commands_starts_no_process_and_has_no_word_for_git()
    {
        string list = File.ReadAllText(RepositoryRoot.Combine(PublishList.Split('/')));

        list.ShouldNotContain("Process.Start", Case.Sensitive);
        list.ShouldNotContain("ProcessStartInfo", Case.Sensitive);
        list.ShouldNotContain("\"git\"", Case.Sensitive);
    }

    [Fact]
    public void The_permission_guard_starts_no_process()
    {
        string guard = File.ReadAllText(RepositoryRoot.Combine(Guard.Split('/')));

        guard.ShouldNotContain("Process.Start", Case.Sensitive);
        guard.ShouldNotContain("ProcessStartInfo", Case.Sensitive);
        guard.ShouldContain("\"--no-pager\"");

        string tables = File.ReadAllText(RepositoryRoot.Combine(GuardTables.Split('/')));
        tables.ShouldNotContain("Process.Start", Case.Sensitive);
        tables.ShouldNotContain("ProcessStartInfo", Case.Sensitive);
        tables.ShouldContain("\"--name-only\"");
    }

    /// <summary>The guard on the guard: the same search finds the arguments where they are allowed to be.</summary>
    [Fact]
    public void The_search_finds_the_git_arguments_in_Saffron_Git_itself()
    {
        string git = string.Concat(SourceFiles(RepositoryRoot.Combine("src", GitProject)).Select(File.ReadAllText));

        GitArgument().Count(git).ShouldBeGreaterThan(20);
        foreach (string written in (string[])["\"--no-pager\"", "\"--show-toplevel\"", "\"worktree\", \"add\"", "\"worktree\", \"remove\"", "FileName = \"git\""])
        {
            GitArgument().IsMatch(written).ShouldBeTrue(written);
        }

        // Feature 0005: the snapshot and diff commands' own options, and the variables a store call adds, as they are written there.
        string[] snapshots =
        [
            "\"--literal-pathspecs\"", "\"--no-ext-diff\"", "\"--no-textconv\"", "\"--force-remove\"", "\"--ignore-submodules=all\"", "\"--no-gpg-sign\"",
            "\"GIT_INDEX_FILE\"", "\"GIT_ATTR_NOSYSTEM\"", "\"GIT_AUTHOR_DATE\"", "\"GIT_COMMITTER_DATE\"",
        ];
        foreach (string written in snapshots)
        {
            GitArgument().IsMatch(written).ShouldBeTrue(written);
            git.ShouldContain(written);
        }

        // Feature 0035: the push, as GitCommands writes it.
        foreach (string written in (string[])["\"push\"", "\"--set-upstream\"", "\"--no-follow-tags\"", "\"--no-recurse-submodules\""])
        {
            GitArgument().IsMatch(written).ShouldBeTrue(written);
            git.ShouldContain(written);
        }

        // Feature 0036: the credential fill, the tip's message and the names to push, as GitCommands writes them.
        foreach (string written in (string[])["\"credential\", \"fill\"", "\"--no-show-signature\"", "\"--name-only\""])
        {
            GitArgument().IsMatch(written).ShouldBeTrue(written);
            git.ShouldContain(written);
        }

        // Infosec over feature 0036, M-1: the removal after a merge and the lock put back, as GitCommands writes them; the after-merge
        // removal never forces.
        foreach (string written in (string[])["\"worktree\", \"lock\""])
        {
            GitArgument().IsMatch(written).ShouldBeTrue(written);
            git.ShouldContain(written);
        }

        string clean = File.ReadAllLines(RepositoryRoot.Combine("src", GitProject, "GitCommands.cs")).Single(line => line.Contains("RemoveIfClean(string", StringComparison.Ordinal));
        string cleanBody = File.ReadAllText(RepositoryRoot.Combine("src", GitProject, "GitCommands.cs")).Split(clean)[1].Split(';')[0];
        (cleanBody.Contains("\"worktree\", \"remove\"", StringComparison.Ordinal), cleanBody.Contains("--force", StringComparison.Ordinal)).ShouldBe((true, false));

        // Feature 0020: the user's commit takes its paths and message on standard input.
        foreach (string written in (string[])["\"--pathspec-from-file=-\"", "\"--pathspec-file-nul\"", "\"--cleanup=verbatim\"", "\"--no-verify\""])
        {
            GitArgument().IsMatch(written).ShouldBeTrue(written);
            git.ShouldContain(written);
        }
    }

    /// <summary>
    /// Feature 0051, AC-2 and AC-33 test 5: the files of a commit are listed by one <c>ls-tree</c>, given no pattern, and the list of the commands
    /// that need a thread's private index still has <c>ls-files</c>, so nobody lists files from a repository's own index.
    /// </summary>
    [Fact]
    public void The_files_of_a_commit_are_listed_from_its_trees_and_never_from_the_index()
    {
        string[] lines = [.. SourceFiles(RepositoryRoot.Combine("src", GitProject)).SelectMany(File.ReadAllLines)];

        lines.Where(line => line.Contains("\"ls-tree\"", StringComparison.Ordinal)).Select(line => line.Trim()).ShouldBe(
            ["[NoPager, GitDir + gitDirectory, \"ls-tree\", \"-r\", \"-z\", \"--name-only\", \"--full-tree\", EndOfOptions, folder.Length == 0 ? \"HEAD\" : \"HEAD:\" + folder];"]);
        lines.Single(line => line.Contains("IndexCommands {", StringComparison.Ordinal)).ShouldContain("\"ls-files\"");
        lines.Count(line => line.Contains("GitCommands.IndexCommands.Contains(subcommand)", StringComparison.Ordinal)).ShouldBe(1);
    }

    /// <summary>
    /// Feature 0035, AC-7: Saffron never forces a push in any form. None of git's forcing, mirroring, every-branch, tag or deletion
    /// switches is written anywhere in Saffron.Git, nor a refspec that starts with <c>+</c>. The one <c>--force</c> is
    /// <c>worktree remove</c>'s, on Saffron's own worktree. The one <c>--all</c> is <c>remote get-url --push --all</c>'s, which reads every
    /// URL a push goes to and sends nothing (infosec over feature 0035, M-2 and L-4).
    /// </summary>
    [Fact]
    public void No_push_can_be_forced_widened_or_made_a_deletion()
    {
        string[] lines = [.. SourceFiles(RepositoryRoot.Combine("src", GitProject)).SelectMany(File.ReadAllLines)];

        foreach (string forbidden in (string[])["\"--force-with-lease", "\"--force-if-includes", "\"--mirror", "\"--branches\"", "\"--tags\"", "\"--delete\"", "\"-f\"", "\"-d\"", "\"--prune\"", "\"--follow-tags\"", "\"+refs/", "\"+\" +"])
        {
            lines.Where(line => line.Contains(forbidden, StringComparison.Ordinal)).ShouldBeEmpty(forbidden);
        }

        lines.Where(line => line.Contains("\"--all\"", StringComparison.Ordinal)).Select(line => line.Trim())
            .ShouldBe(["? [NoPager, In, workTree, GitDir + gitDirectory, WorkTree + workTree, \"remote\", \"get-url\", \"--push\", \"--all\", EndOfOptions, remote]"]);

        lines.Where(line => line.Contains("\"--force\"", StringComparison.Ordinal)).Select(line => line.Trim())
            .ShouldBe(["[NoPager, GitDir + commonDirectory, \"worktree\", \"remove\", \"--force\", path];"]);
    }

    /// <summary>
    /// Feature 0036, AC-2: Saffron asks the user's credential helper and never tells it anything. Neither <c>credential approve</c> nor
    /// <c>credential reject</c> (nor <c>store</c> or <c>erase</c>, a helper's names for them) is written anywhere in <c>src</c>, and
    /// <c>approve</c> and <c>reject</c> are no strings in Saffron.Git. The one credential verb there is <c>fill</c>.
    /// </summary>
    [Fact]
    public void No_credential_is_ever_approved_rejected_stored_or_erased()
    {
        // The search can find what it is for, however the words are spaced or quoted (review of stream A1).
        foreach (string written in (string[])["credential approve", "credential\treject", "\"credential\",  \"store\"", "\"credential\",\n            \"erase\"", "CREDENTIAL REJECT"])
        {
            ForbiddenCredentialVerb().IsMatch(written).ShouldBeTrue(written);
        }

        ForbiddenCredentialVerb().IsMatch("\"credential\", \"fill\"").ShouldBeFalse();

        List<string> found = [];
        foreach (string file in SourceFiles(RepositoryRoot.Combine("src")))
        {
            found.AddRange(ForbiddenCredentialVerb().Matches(File.ReadAllText(file)).Select(match => $"{Path.GetRelativePath(RepositoryRoot.Path, file)}: {match.Value}"));
        }

        string[] git = [.. SourceFiles(RepositoryRoot.Combine("src", GitProject)).SelectMany(File.ReadAllLines)];
        foreach (string verb in (string[])["\"approve\"", "\"reject\""])
        {
            found.AddRange(git.Where(line => line.Contains(verb, StringComparison.Ordinal)).Select(line => verb + ": " + line.Trim()));
        }

        found.ShouldBeEmpty();
        git.Count(line => line.Contains("\"credential\", \"fill\"", StringComparison.Ordinal)).ShouldBe(1);
    }

    /// <summary>
    /// Feature 0005, Z2d-2: the Linux head sets the core-file limit to zero before it does anything else, so the git it
    /// later starts inherits it and no dump of git's memory (paths, file content) is kept by the system.
    /// </summary>
    [Fact]
    public void The_linux_head_sets_the_core_file_limit_before_anything_else()
    {
        string program = File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.App.Linux", "Program.cs"));
        int main = program.IndexOf("public static int Main(string[] args)", StringComparison.Ordinal);
        int limit = program.IndexOf("CoreFileLimit.SetToLeast();", StringComparison.Ordinal);

        main.ShouldBeGreaterThan(0);
        limit.ShouldBeGreaterThan(main);
        string between = program[main..limit];
        between.Count(character => character == ';').ShouldBe(0, "no statement runs in Main before the limit is set");

        // Infosec F-8: what the call answered is kept, and said in the log once there is one.
        program.ShouldContain("CoreFileLimitSet = CoreFileLimit.SetToLeast();");
        File.ReadAllText(RepositoryRoot.Combine("src", "Saffron.App.Linux", "AppLifetime.cs")).ShouldContain("CoreFileLimit.Report(Program.CoreFileLimitSet, logger);");
    }

    /// <summary>
    /// Infosec over feature 0035, N-2: <c>Saffron.Git</c> allows unsafe code only for the code <c>LibraryImport</c> generates
    /// (<c>ProcessGroups</c>); nothing written by hand there is unsafe. Comments are left out of the search.
    /// </summary>
    [Fact]
    public void No_hand_written_code_in_Saffron_Git_is_unsafe()
    {
        List<string> found = [];
        foreach (string file in SourceFiles(RepositoryRoot.Combine("src", GitProject)).Where(file => file.EndsWith(".cs", StringComparison.Ordinal)))
        {
            string[] lines = File.ReadAllLines(file);
            for (int index = 0; index < lines.Length; index++)
            {
                string code = lines[index].TrimStart();
                if (!code.StartsWith("//", StringComparison.Ordinal) && Unsafe().IsMatch(code))
                {
                    found.Add($"{Path.GetFileName(file)}:{index + 1}: {code}");
                }
            }
        }

        found.ShouldBeEmpty();
    }

    /// <summary><c>credential</c>, then <c>approve</c>, <c>reject</c>, <c>store</c> or <c>erase</c>: in prose, or as two quoted arguments, with any spacing.</summary>
    [GeneratedRegex(@"credential(?:\s+|""\s*,\s*"")(?:approve|reject|store|erase)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ForbiddenCredentialVerb();

    [GeneratedRegex(@"\bunsafe\b")]
    private static partial Regex Unsafe();

    private static IEnumerable<string> SourceFiles(string project) => SourcePatterns
        .SelectMany(pattern => Directory.EnumerateFiles(project, pattern, SearchOption.AllDirectories))
        .Where(file =>
        {
            string relative = Path.GetRelativePath(project, file).Replace('\\', '/');
            return !relative.StartsWith("bin/", StringComparison.Ordinal) && !relative.StartsWith("obj/", StringComparison.Ordinal);
        });
}
