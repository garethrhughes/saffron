using System.Text;
using Saffron.Core.Workflows;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Workflows;

/// <summary>Feature 0016, section 8 and AC-9: a report is written into the working folder through the folder policy, folder by folder, never through a link.</summary>
public sealed class ReportFileTests : IDisposable
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("# Flow\n");

    private readonly string _folder = Directory.CreateTempSubdirectory("saffron-report-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Working => Path.Combine(_folder, "work");

    public ReportFileTests() => Directory.CreateDirectory(Working);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task A_report_is_written_in_its_folder_made_as_needed_and_its_path_is_relative()
    {
        string? written = await ReportFile.WriteAsync(Working, ".saffron/reports/", "2026-12-08-0193a1b2.md", Content, [], Token);

        written.ShouldBe(".saffron/reports/2026-12-08-0193a1b2.md");
        File.ReadAllBytes(Path.Combine(Working, ".saffron", "reports", "2026-12-08-0193a1b2.md")).ShouldBe(Content);
    }

    [Fact]
    public async Task A_name_taken_gets_two_then_three()
    {
        string? first = await ReportFile.WriteAsync(Working, "reports", "r.md", Content, [], Token);
        string? second = await ReportFile.WriteAsync(Working, "reports", "r.md", Content, [], Token);
        string? third = await ReportFile.WriteAsync(Working, "reports", "r.md", Content, [], Token);

        (first, second, third).ShouldBe(("reports/r.md", "reports/r-2.md", "reports/r-3.md"));
    }

    [Fact]
    public async Task A_folder_on_the_way_that_is_a_link_is_refused_and_nothing_is_written_through_it()
    {
        string elsewhere = Path.Combine(_folder, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateSymbolicLink(Path.Combine(Working, "reports"), elsewhere);

        (await ReportFile.WriteAsync(Working, "reports/out", "r.md", Content, [], Token)).ShouldBeNull();
        Directory.EnumerateFileSystemEntries(elsewhere).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_linked_saffron_folder_is_refused_for_the_default_reports_folder()
    {
        // Review of stream A, Major 1: the root is the working folder; no folder below it is trusted through a link.
        string elsewhere = Path.Combine(_folder, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateSymbolicLink(Path.Combine(Working, ".saffron"), elsewhere);

        (await ReportFile.WriteAsync(Working, ".saffron/reports", "r.md", Content, [], Token)).ShouldBeNull();
        Directory.EnumerateFileSystemEntries(elsewhere).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_file_where_a_folder_goes_is_refused()
    {
        File.WriteAllText(Path.Combine(Working, "reports"), "a file");

        (await ReportFile.WriteAsync(Working, "reports", "r.md", Content, [], Token)).ShouldBeNull();
    }

    [Fact]
    public async Task A_report_is_never_written_into_a_git_folder()
    {
        Directory.CreateDirectory(Path.Combine(Working, ".git"));

        (await ReportFile.WriteAsync(Working, ".git/hooks", "r.md", Content, [], Token)).ShouldBeNull();
        Directory.Exists(Path.Combine(Working, ".git", "hooks")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_write_protected_folder_is_refused_before_any_folder_is_made_in_it()
    {
        // Review of stream C, Minor 7: the check is made for each folder before it is made, not once at the end.
        string protectedFolder = Path.Combine(Working, "protected");

        (await ReportFile.WriteAsync(Working, "protected", "r.md", Content, [protectedFolder], Token)).ShouldBeNull();
        (await ReportFile.WriteAsync(Working, "protected/deeper/reports", "r.md", Content, [protectedFolder], Token)).ShouldBeNull();

        Directory.Exists(protectedFolder).ShouldBeFalse();
    }

    [Fact]
    public async Task A_link_with_the_reports_name_is_not_followed_or_replaced()
    {
        Directory.CreateDirectory(Path.Combine(Working, "reports"));
        string target = Path.Combine(_folder, "target.md");
        File.CreateSymbolicLink(Path.Combine(Working, "reports", "r.md"), target);

        string? written = await ReportFile.WriteAsync(Working, "reports", "r.md", Content, [], Token);

        written.ShouldBe("reports/r-2.md");
        File.Exists(target).ShouldBeFalse();
    }
}
