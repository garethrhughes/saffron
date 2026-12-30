using System.Text.RegularExpressions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Feature 0047, D-S24: what a refused command's row says can hold a path, a socket or a process, and it is kept in Saffron's own record. Only what draws the row reads it
/// back, so nothing that builds a prompt, a handoff, a thread's name or the approvals' question can.
/// </summary>
public sealed partial class RowWordsPlacementTests
{
    [GeneratedRegex(@"\bpayload\.(Tail|Why)\b|\b(call|item|row|open|shown)\.(Tail|Why)\b|\bSaffronSays\b|\bRowWords\b")]
    private static partial Regex Read();

    [Fact]
    public void Only_the_row_reads_what_only_the_user_is_told()
    {
        string[] projects = ["Saffron.Core", "Saffron.Providers.ClaudeCode", "Saffron.Bridge", "Saffron.Mcp"];
        List<string> found = [];
        foreach (string file in projects.SelectMany(project => Directory.EnumerateFiles(RepositoryRoot.Combine("src", project), "*.cs", SearchOption.AllDirectories)))
        {
            string relative = Path.GetRelativePath(RepositoryRoot.Path, file).Replace('\\', '/');
            if (!relative.Contains("/obj/", StringComparison.Ordinal) && Read().IsMatch(File.ReadAllText(file)))
            {
                found.Add(Path.GetFileName(relative));
            }
        }

        // The row as it is read back, and the places that write it (ThreadEngine.ProjectCheck.cs, feature 0051: a check the sandbox refused, as a run step's).
        found.Order(StringComparer.Ordinal).ShouldBe(
            ["EventProjection.cs", "ThreadCatalog.cs", "ThreadEngine.Commands.cs", "ThreadEngine.Permissions.cs", "ThreadEngine.ProjectCheck.cs", "ThreadEngine.WorkflowSteps.cs", "ThreadEngine.Workflows.cs", "ThreadEngine.cs"]);
    }
}
