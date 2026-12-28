using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0046: where the checker can be turned on, and what goes through it.
/// </summary>
public sealed partial class CheckerSwitchPlacementTests
{
    private const string Threads = "Saffron.Core/Threads/";
    private const string ProviderSection = "## Provider: ";
    private const string AdapterProject = "Saffron.Providers.";

    /// <summary>
    /// ADR 0086, point 11 (infosec): only the user turns it on or sets its model. Each is asked for in one view model, by what a press of the user's runs, and passed on by the contract alone: no
    /// agent, workflow, file, import, command line or fixture comes to it.
    /// </summary>
    [Fact]
    public void Only_the_users_press_turns_it_on_or_sets_its_model()
    {
        Calls("SetCheckerAsync").ShouldBe(["Saffron.Contracts/Threads/IThreadService.cs", Threads + "ThreadEngine.Checker.cs", "Saffron.UI/Threads/ThreadViewModel.cs"]);
        Calls("SetCheckerModelAsync").ShouldBe(["Saffron.Contracts/Providers/IProviderSettings.cs", "Saffron.Core/Providers/ProviderSettingsService.cs", "Saffron.UI/Settings/ProviderCardViewModel.cs"]);
        Calls("CheckerThreads").ShouldBe(["Saffron.Core/Hosting/SaffronEngine.cs"]);
        Files(text => ModelsSet().IsMatch(text)).ShouldBe(["Saffron.Core/Providers/ProviderSettingsService.cs"]);
        Files(text => text.Contains("new CheckerChoice(", StringComparison.Ordinal)).ShouldBe(["Saffron.UI/Threads/CheckerSwitchViewModel.cs"]);
    }

    /// <summary>PIA 0009: "A provider without a section here can't be offered the switch."</summary>
    [Fact]
    public void Every_adapter_that_offers_it_has_its_section_in_the_privacy_assessment()
    {
        string[] sections = [.. File.ReadAllLines(RepositoryRoot.Combine("docs", "privacy", "0009-a-small-agent-answers-approvals.md"))
            .Where(line => line.StartsWith(ProviderSection, StringComparison.Ordinal)).Select(line => line[ProviderSection.Length..].Replace(" ", string.Empty, StringComparison.Ordinal))];
        string[] adapters = [.. Files(text => text.Contains("CheckerSupport Checker {", StringComparison.Ordinal)).Select(file => file.Split('/')[0]).Distinct()];

        adapters.ShouldNotBeEmpty();
        adapters.ShouldAllBe(adapter => adapter.StartsWith(AdapterProject, StringComparison.Ordinal));
        adapters.Select(adapter => adapter[AdapterProject.Length..]).Except(sections).ShouldBeEmpty();
    }

    /// <summary>AC-4: connections' tools, sign-offs, rounds, commits, pushes and pull requests have questions of their own, none of which it is asked.</summary>
    [Fact]
    public void Only_a_commands_and_a_file_checks_request_can_come_to_it()
    {
        Calls("CheckFirstAsync").ShouldBe([Threads + "ThreadEngine.Checker.cs", Threads + "ThreadEngine.Permissions.cs"]);
        Files(text => Decides().IsMatch(text))
            .ShouldBe([Threads + "ThreadEngine.Commands.cs", Threads + "ThreadEngine.FileCheck.cs", Threads + "ThreadEngine.Permissions.cs", Threads + "ThreadEngine.WorkflowSteps.cs"]);
    }

    /// <summary>What a refused command's row says can hold a path, a socket or a process, for the user only. Its question is built without a look at any result's words.</summary>
    [Fact]
    public void What_builds_its_question_reads_nothing_of_a_rows_words()
    {
        string[] builders = [Threads + "CheckerQuestion.cs", Threads + "CheckerHistory.cs", Threads + "ThreadEngine.Checker.cs"];

        Files(text => RowsWords().IsMatch(text)).Intersect(builders).ShouldBeEmpty();
        Files(text => RowsWords().IsMatch(text)).ShouldNotBeEmpty();
    }

    private static List<string> Calls(string name) => Files(text => text.Contains(name + "(", StringComparison.Ordinal) || text.Contains(name + " =>", StringComparison.Ordinal) || text.Contains("." + name, StringComparison.Ordinal));

    private static List<string> Files(Func<string, bool> holds)
    {
        string source = RepositoryRoot.Combine("src");
        return [.. Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(source, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.Contains("/bin/", StringComparison.Ordinal))
            .Where(file => holds(File.ReadAllText(Path.Combine(source, file))))
            .Order(StringComparer.Ordinal)];
    }

    [GeneratedRegex(@"\.(Tail|Why|Output)\b|\b(SaffronSays|RowWords)\b", RegexOptions.CultureInvariant)]
    private static partial Regex RowsWords();

    [GeneratedRegex(@"([Cc]heckerModels|\bmodels)!?\??\.SetAsync\(", RegexOptions.CultureInvariant)]
    private static partial Regex ModelsSet();

    [GeneratedRegex(@"(?<!ImportWriter\.)\bDecideAsync\(\s*entry,", RegexOptions.CultureInvariant)]
    private static partial Regex Decides();
}
