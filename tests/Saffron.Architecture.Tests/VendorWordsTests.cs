using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// A provider adapter is the only place a vendor's CLI flag, environment variable or model alias may appear
/// (AGENTS.md; feature brief 0001, section 4 and AC-27). Every other production project is searched for the
/// words of the one adapter there is. The provider's name, its credential's label and its runtime's name reach
/// the UI as data, so none of them needs to be written anywhere else.
/// </summary>
public sealed partial class VendorWordsTests
{
    private const string AdapterProject = "Saffron.Providers.ClaudeCode";

    /// <summary>The fidelity fixtures show the frames' own example content, which names a model on a chip.</summary>
    private const string FixturesFolder = "/Fidelity/";

    private static readonly string[] SourcePatterns = ["*.cs", "*.xaml", "*.csproj", "*.txt", "*.json"];

    [GeneratedRegex(@"CLAUDE_|\bclaude\b|--setting-sources|--strict-mcp-config|--disable-slash-commands|--include-partial-messages|--permission-prompt-tool")]
    private static partial Regex VendorWord();

    [GeneratedRegex("\"(sonnet|opus|haiku)\"")]
    private static partial Regex ModelAlias();

    /// <summary>
    /// Slice 2a's contract (feature 0002, section 3.1, departure X-1; AC-25): every flag of the turn, the tool policy
    /// passed with <c>--settings</c>, and any <c>CLAUDE_</c> variable.
    /// </summary>
    [GeneratedRegex(@"CLAUDE_|--permission-prompts|--permission-mode|--settings\b|--tools\b|--model\b|--resume\b|--session-id|--input-format|--output-format|--verbose\b|blockReadsOutsideWorkingDirectories|blockWritesOutsideWorkingDirectories|disableAllHooks|Edit\(\*\)|Write\(\*\)|denyWrite|Bash\(git |Bash\(gh |mcp__saffron-bridge__|scrub-mode stubs")]
    private static partial Regex ToolContractWord();

    [Fact]
    public void No_cli_flag_or_cli_variable_or_the_clis_name_is_written_outside_the_adapter()
    {
        // One line may have the word: the folders whose files instruct agents, whichever agent it is (feature 0050, AC-11a, 4). It names a folder in a user's project, nothing of the CLI's.
        string[] found = [.. Found(VendorWord(), exceptUnder: null)];

        found.Where(line => line.StartsWith("src/Saffron.Core/Threads/ThreadFileView.cs:", StringComparison.Ordinal) && line.Contains("HashSet<string> AgentFolders", StringComparison.Ordinal)).Count().ShouldBe(1);
        found.Length.ShouldBe(1, string.Join('\n', found));
    }

    [Fact]
    public void No_cli_flag_tool_policy_or_claude_variable_of_the_tools_contract_is_written_outside_the_adapter()
    {
        Found(ToolContractWord(), exceptUnder: null).ShouldBeEmpty();
    }

    [Fact]
    public void The_tools_contract_words_are_found_in_the_adapter_itself()
    {
        string adapter = string.Concat(SourceFiles(RepositoryRoot.Combine("src", AdapterProject)).Select(File.ReadAllText));

        foreach (string word in (string[])["--permission-prompts", "--settings", "--tools", "blockReadsOutsideWorkingDirectories", "disableAllHooks", "Edit(*)", "CLAUDE_CODE_SUBPROCESS_ENV_SCRUB", "denyWrite", "mcp__saffron-bridge__run", "mcp__saffron-bridge__check_saffron_file", "scrub-mode stubs"])
        {
            ToolContractWord().IsMatch(word).ShouldBeTrue(word);
            adapter.ShouldContain(word, Case.Sensitive);
        }
    }

    [Fact]
    public void No_model_alias_is_written_outside_the_adapter()
    {
        Found(ModelAlias(), FixturesFolder).ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: the same search does find the words where they are allowed to be.</summary>
    [Fact]
    public void The_search_finds_those_words_in_the_adapter_itself()
    {
        string[] files = [.. SourceFiles(RepositoryRoot.Combine("src", AdapterProject))];

        files.ShouldNotBeEmpty();
        files.Count(file => VendorWord().IsMatch(File.ReadAllText(file))).ShouldBeGreaterThan(1);
        files.Count(file => ModelAlias().IsMatch(File.ReadAllText(file))).ShouldBeGreaterThan(0);
    }

    private static List<string> Found(Regex words, string? exceptUnder)
    {
        List<string> found = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")).Where(folder => Path.GetFileName(folder) != AdapterProject))
        {
            foreach (string file in SourceFiles(project))
            {
                string relative = Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/');
                if (exceptUnder is not null && relative.Contains(exceptUnder, StringComparison.Ordinal))
                {
                    continue;
                }

                string[] lines = File.ReadAllLines(file);
                for (int index = 0; index < lines.Length; index++)
                {
                    if (words.IsMatch(lines[index]))
                    {
                        found.Add($"{relative}:{index + 1}: {lines[index].Trim()}");
                    }
                }
            }
        }

        return found;
    }

    private static IEnumerable<string> SourceFiles(string project) => SourcePatterns
        .SelectMany(pattern => Directory.EnumerateFiles(project, pattern, SearchOption.AllDirectories))
        .Where(file =>
        {
            string relative = Path.GetRelativePath(project, file).Replace('\\', '/');
            return !relative.StartsWith("bin/", StringComparison.Ordinal) && !relative.StartsWith("obj/", StringComparison.Ordinal);
        });
}
