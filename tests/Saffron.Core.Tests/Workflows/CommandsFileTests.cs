using Saffron.Core.Definitions;
using Saffron.Core.Git;
using Saffron.Core.Permissions;
using Saffron.Core.Workflows;
using Saffron.Yaml;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0016, section 6 and AC-7: <c>.saffron/commands.yml</c>, a map of names to one-line commands, read through Core's YAML reader.</summary>
public sealed class CommandsFileTests
{
    private static readonly YamlDotNetReader Yaml = new();

    private static string RepositoryFile => Path.Combine(RepositoryRoot(), ".saffron", "commands.yml");

    [Fact]
    public void Saffrons_own_commands_file_with_its_comment_lines_and_a_command_joined_by_ands_parses()
    {
        IReadOnlyDictionary<string, string> commands = CommandsFile.Parse(Yaml, File.ReadAllText(RepositoryFile));

        commands.Keys.ShouldBe(["build", "test", "format", "privacy", "check", "ui"]);
        commands["build"].ShouldBe("dotnet build Saffron.slnx");
        // Infosec N-1 (review of streams A and B): the check restores from the lockfile, then builds with no restore of its own.
        // AC-15: shaped to pass in Saffron's sandbox (no build servers or nodes, no audit on the sandboxed restore, test apps
        // run directly without the Category=Host tests, whitespace by folder); CI keeps the audit and the full suite.
        // Feature 0028, round 2: every test app runs, and the check fails after them if any failed, so a baseline sees them all.
        // Round 4: the stages that are not tests (restore, build, whitespace) run first, so their failure stops the check
        // with no test named and reads as unknown; the privacy guard (node --test, a runner Saffron reads) is collected
        // with the test apps.
        commands["check"].ShouldBe(
            "dotnet restore Saffron.slnx --locked-mode --disable-build-servers -m:1 -p:NuGetAudit=false"
            + " && dotnet build Saffron.slnx --no-restore --disable-build-servers -m:1"
            + " && dotnet format whitespace . --folder --exclude spikes --verify-no-changes"
            + " && f=0 && for p in tests/*.Tests; do dotnet \"$p/bin/Debug/net11.0/${p#tests/}.dll\" -noColor -trait- Category=Host || f=1; done"
            + " && node --test scripts/__tests__/privacy-screening.test.mjs || f=1 && test \"$f\" = 0");

        // The owner's Feature cycle was refused with `[ ]` and `{ }` in this line (2026-12-15): the git guard must read it.
        GitGuard.Check(commands["check"]).ShouldBe(GitGuardVerdict.None);
    }

    [Fact]
    public void Saffrons_own_ui_command_runs_the_geometry_check_into_a_new_folder_in_the_sandboxs_tmp()
    {
        // Feature 0026, AC-6: check-geometry.sh wants an empty folder; mktemp makes one in the sandbox's own /tmp.
        CommandsFile.Parse(Yaml, File.ReadAllText(RepositoryFile))["ui"].ShouldBe("d=$(mktemp -d) && scripts/fidelity/check-geometry.sh \"$d\"");
    }

    [Fact]
    public void A_file_of_comments_alone_has_no_commands() =>
        CommandsFile.Parse(Yaml, "# Nothing yet.\n").ShouldBeEmpty();

    [Theory]
    [InlineData("- build\n", "The file is not a set of names and commands.")]
    [InlineData("Build: make\n", "The name Build is not lower-case letters, digits, hyphens and underscores.")]
    [InlineData("build:\n", "The command build is empty.")]
    [InlineData("build: [make]\n", "The command build is not one line of text.")]
    [InlineData("build: |\n  make\n  make install\n", "The command build is not one line of text.")]
    [InlineData("build: make\nbuild: make\n", "A key appears twice.")]
    public void A_file_that_is_not_names_and_one_line_commands_is_a_problem(string text, string reason) =>
        Should.Throw<DefinitionFormatException>(() => CommandsFile.Parse(Yaml, text)).Message.ShouldBe(reason);

    [Fact]
    public void A_file_is_held_to_its_limits()
    {
        string many = string.Concat(Enumerable.Range(0, CommandsFile.MaxCommands + 1).Select(index => $"c{index}: true\n"));
        Should.Throw<DefinitionFormatException>(() => CommandsFile.Parse(Yaml, many)).Message.ShouldBe("The file has more than 64 commands.");

        string longest = "build: " + new string('x', CommandsFile.MaxCommandLength) + "\n";
        CommandsFile.Parse(Yaml, longest)["build"].Length.ShouldBe(CommandsFile.MaxCommandLength);
        Should.Throw<DefinitionFormatException>(() => CommandsFile.Parse(Yaml, "build: " + new string('x', CommandsFile.MaxCommandLength + 1) + "\n"))
            .Message.ShouldBe("The command build is longer than 4096 characters.");

        string large = string.Concat(Enumerable.Range(0, 17).Select(index => $"c{index}: {new string('x', 4000)}\n"));
        Should.Throw<DefinitionFormatException>(() => CommandsFile.Parse(Yaml, large)).Message.ShouldBe("The file is larger than 64 KiB.");
    }

    [Theory]
    [InlineData("project.commands.check", "check")]
    [InlineData("project.commands.unit-tests", "unit-tests")]
    [InlineData("dotnet test", null)]
    [InlineData("echo project.commands.check", null)]
    public void A_run_step_names_a_project_command_or_runs_its_line_as_written(string line, string? named) =>
        new RunBlock("checks", 3, line, []).ProjectCommand.ShouldBe(named);

    private static string RepositoryRoot()
    {
        string? folder = AppContext.BaseDirectory;
        while (folder is not null && !File.Exists(Path.Combine(folder, "Saffron.slnx")))
        {
            folder = Path.GetDirectoryName(folder);
        }

        return folder ?? throw new InvalidOperationException("The repository's root was not found.");
    }

    // --- Feature 0034, review of D1, item 2: the one place the project's commands file's path in its work tree is built

    [Fact]
    public void A_project_at_its_work_trees_root_has_its_commands_file_at_the_root()
    {
        CommandsFile.ProjectCommandsPath(Place(scope: string.Empty)).ShouldBe(".saffron/commands.yml");
    }

    [Fact]
    public void A_project_in_a_folder_of_its_work_tree_has_its_commands_file_in_that_folder()
    {
        CommandsFile.ProjectCommandsPath(Place(scope: "pkg/app")).ShouldBe("pkg/app/.saffron/commands.yml");
    }

    private static SnapshotPlace Place(string scope) => new("thread-1", "/data/store.git", "/data/index", "/repo", "/repo/.git", "/repo/.git", scope);
}
