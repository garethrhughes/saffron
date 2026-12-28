using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0046: where the checker can be turned on, and what goes through it. Build step 3 gives the user its switch and its setting, and changes the first test then.
/// </summary>
public sealed partial class CheckerSwitchPlacementTests
{
    private const string Threads = "Saffron.Core/Threads/";

    [Fact]
    public void Nothing_in_the_app_turns_it_on_or_sets_its_model_yet()
    {
        Calls("SetCheckerAsync").ShouldBe([Threads + "ThreadEngine.Checker.cs"]);
        Calls("CheckerThreads").ShouldBe(["Saffron.Core/Hosting/SaffronEngine.cs"]);
        Files(text => ModelsSet().IsMatch(text)).ShouldBeEmpty();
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

    [GeneratedRegex(@"[Cc]heckerModels!?\??\.SetAsync\(", RegexOptions.CultureInvariant)]
    private static partial Regex ModelsSet();

    [GeneratedRegex(@"(?<!ImportWriter\.)\bDecideAsync\(\s*entry,", RegexOptions.CultureInvariant)]
    private static partial Regex Decides();
}
