using System.Reflection.PortableExecutable;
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

    private const string Choice = "Saffron.Contracts.Threads.CheckerChoice";
    private const string Service = "Saffron.Contracts.Threads.IThreadService";
    private const string Engine = "Saffron.Core.Threads.ThreadEngine";

    /// <summary>
    /// As compiled, where a yes made by <c>new(…)</c> or changed by <c>with</c> has its type's name, as its text has not: one is made in the switch's view model alone, "warned" is never set on
    /// one that was made, and only the new thread's form starts a thread with one.
    /// </summary>
    [Fact]
    public void In_what_ships_only_the_switch_makes_a_yes_and_only_the_form_starts_a_thread_with_one()
    {
        const int withChecker = 7;

        Callers(new CalledMethod(Choice, ".ctor")).ShouldBe(["Saffron.UI.Threads.CheckerSwitchViewModel"]);
        Callers(new CalledMethod(Choice, "<Clone>$")).ShouldBeEmpty();
        Callers(new CalledMethod(Choice, "set_Warned")).ShouldBeEmpty();
        Callers(new CalledMethod(Choice, "set_Model")).ShouldBeEmpty();
        Callers(new CalledMethod(Choice, "set_Explanation")).ShouldBe(["Saffron.UI.Threads.CheckerSwitchViewModel"]);
        Callers(new CalledMethod(Service, "StartAsync"), withChecker).ShouldBe(["Saffron.UI.Threads.NewThreadViewModel"]);
        Callers(new CalledMethod(Engine, "StartAsync"), withChecker).ShouldBeEmpty();
        Callers(new CalledMethod(Service, "SetCheckerAsync")).ShouldBe(["Saffron.UI.Threads.ThreadViewModel"]);
        Callers(new CalledMethod(Engine, "SetCheckerAsync")).ShouldBeEmpty();
    }

    /// <summary>The guard on the guard: the same reading finds a yes that is changed, and an overload by its parameters, where tests have them.</summary>
    [Fact]
    public void The_reading_finds_a_changed_yes_and_tells_overloads_apart()
    {
        using CompiledTestCode tests = CompiledTestCode.ReadAll();
        CompiledAssembly own = tests.Assemblies.Single(assembly => assembly.Name == "Saffron.Architecture.Tests");
        string sample = typeof(Sample).FullName!.Replace('+', '/');

        own.Callers(new CalledMethod(sample, "<Clone>$")).ShouldBe([typeof(CheckerSwitchPlacementTests).FullName]);
        own.Callers(new CalledMethod(sample, "set_Warned")).ShouldBe([typeof(CheckerSwitchPlacementTests).FullName]);
        own.Callers(new CalledMethod(sample, ".ctor"), parameters: 2).ShouldBe([typeof(CheckerSwitchPlacementTests).FullName]);
        own.Callers(new CalledMethod(sample, ".ctor"), parameters: 3).ShouldBeEmpty();
        Changed().ShouldBe(new Sample("a", Warned: true));
    }

    private sealed record Sample(string Model, bool Warned);

    private static Sample Changed()
    {
        Sample made = new("a", false);
        return made with { Warned = true };
    }

    private static string[] Callers(CalledMethod method, int? parameters = null)
    {
        List<string> callers = [];
        foreach (string project in Directory.GetDirectories(RepositoryRoot.Combine("src")))
        {
            string[] built = EngineSignalsPlacementTests.BuiltAssemblies(project);
            built.ShouldNotBeEmpty(project);
            foreach (string path in built)
            {
                using PEReader reader = new(File.OpenRead(path));
                callers.AddRange(new CompiledAssembly(Path.GetFileName(project), isTestProject: false, reader).Callers(method, parameters));
            }
        }

        return [.. callers.Distinct().Order(StringComparer.Ordinal)];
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

        // ThreadEngine.ProjectCheck.cs asks for a run step of the project's check. One of several projects is the user's alone (feature 0051, AC-13; held by ProjectCheckTests).
        Files(text => Decides().IsMatch(text))
            .ShouldBe([Threads + "ThreadEngine.Commands.cs", Threads + "ThreadEngine.FileCheck.cs", Threads + "ThreadEngine.Permissions.cs", Threads + "ThreadEngine.ProjectCheck.cs", Threads + "ThreadEngine.WorkflowSteps.cs"]);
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
