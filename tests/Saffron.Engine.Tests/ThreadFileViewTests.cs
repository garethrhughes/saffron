using System.Diagnostics;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Core.Diagnostics;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0018, AC-7's engine part and AC-12: a path a step returned is read for the file view only when it resolves, after
/// links, to a regular file of at most 2 MiB of UTF-8 inside the thread's working folder or its reports in Saffron's store (ADR 0063, point 10).
/// Against a temp folder; the logs say only whether it was shown and why not.
/// </summary>
public sealed class ThreadFileViewTests : IAsyncDisposable
{
    private const string Canary = "Fileviewcanary text";

    private readonly EngineFixture _fixture = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private IThreadFiles Files => _fixture.Engine.Files;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    [Fact]
    public async Task A_markdown_file_inside_the_working_folder_is_read_as_markdown()
    {
        (ThreadId thread, string folder) = await ThreadAsync();
        Write(Path.Combine(folder, "docs", "plan.md"), "# Plan\n\n" + Canary);

        (await Files.ReadForViewAsync(thread, "docs/plan.md", Token)).ShouldBeOfType<FileViewText>().ShouldSatisfyAllConditions(file => file.Text.ShouldBe("# Plan\n\n" + Canary), file => file.IsMarkdown.ShouldBeTrue());
    }

    [Fact]
    public async Task Other_text_is_read_as_text_and_an_absolute_path_inside_is_taken()
    {
        (ThreadId thread, string folder) = await ThreadAsync();
        Write(Path.Combine(folder, "src", "a.cs"), "class A {}\n");

        (await Files.ReadForViewAsync(thread, Path.Combine(folder, "src", "a.cs"), Token)).ShouldBe(new FileViewText("class A {}\n", IsMarkdown: false) { OpenedName = "a.cs" });
    }

    [Fact]
    public async Task A_path_outside_the_folder_is_refused()
    {
        (ThreadId thread, _) = await ThreadAsync();
        string outside = Path.Combine(_fixture.Root, "elsewhere.md");
        Write(outside, Canary);

        (await Files.ReadForViewAsync(thread, outside, Token)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task Dot_dot_out_of_the_folder_is_refused()
    {
        (ThreadId thread, string folder) = await ThreadAsync();
        Write(Path.Combine(folder, "..", "sibling.md"), Canary);

        (await Files.ReadForViewAsync(thread, "../sibling.md", Token)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task A_link_inside_that_points_out_is_refused()
    {
        (ThreadId thread, string folder) = await ThreadAsync();
        string outside = Path.Combine(_fixture.Root, "secret.md");
        Write(outside, Canary);
        File.CreateSymbolicLink(Path.Combine(folder, "plan.md"), outside);

        (await Files.ReadForViewAsync(thread, "plan.md", Token)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task A_link_inside_that_points_inside_is_followed()
    {
        (ThreadId thread, string folder) = await ThreadAsync();
        Write(Path.Combine(folder, "docs", "real.md"), Canary);
        File.CreateSymbolicLink(Path.Combine(folder, "plan.md"), Path.Combine(folder, "docs", "real.md"));

        (await Files.ReadForViewAsync(thread, "plan.md", Token)).ShouldBeOfType<FileViewText>().ShouldSatisfyAllConditions(file => file.Text.ShouldBe(Canary), file => file.IsMarkdown.ShouldBeTrue(), file => file.OpenedName.ShouldBe("real.md"));
    }

    [Fact]
    public async Task A_folder_is_refused_as_a_folder()
    {
        // DQ-199: a folder has its own sentence.
        (ThreadId thread, string folder) = await ThreadAsync();
        Directory.CreateDirectory(Path.Combine(folder, "docs"));

        (await Files.ReadForViewAsync(thread, "docs", Token)).ShouldBe(new FileViewRefused(FileViewRefusal.Folder));
    }

    [Fact]
    public async Task A_fifo_is_not_a_file_and_is_never_opened()
    {
        // Opening a pipe with no writer would wait for good: this test would not end if it were opened.
        (ThreadId thread, string folder) = await ThreadAsync();
        string fifo = Path.Combine(folder, "pipe.md");
        using (Process made = Process.Start(new ProcessStartInfo("mkfifo", [fifo]))!)
        {
            await made.WaitForExitAsync(Token);
            made.ExitCode.ShouldBe(0);
        }

        // As statx says of a pipe; the fake reads the rest from the file system.
        _fixture.Files.NotRegular(FolderPaths.Resolved(fifo)!);

        (await Files.ReadForViewAsync(thread, "pipe.md", Token)).ShouldBe(new FileViewRefused(FileViewRefusal.NotAFile));
    }

    [Fact]
    public async Task A_missing_file_is_missing()
    {
        (ThreadId thread, _) = await ThreadAsync();

        (await Files.ReadForViewAsync(thread, "nothing.md", Token)).ShouldBe(new FileViewRefused(FileViewRefusal.Missing));
    }

    [Fact]
    public async Task Two_mebibytes_is_read_and_one_byte_more_is_too_large()
    {
        (ThreadId thread, string folder) = await ThreadAsync();
        Write(Path.Combine(folder, "fits.txt"), new string('a', FileViewText.MaxBytes));
        Write(Path.Combine(folder, "over.txt"), new string('a', FileViewText.MaxBytes + 1));

        (await Files.ReadForViewAsync(thread, "fits.txt", Token)).ShouldBeOfType<FileViewText>().Text.Length.ShouldBe(FileViewText.MaxBytes);
        (await Files.ReadForViewAsync(thread, "over.txt", Token)).ShouldBe(new FileViewRefused(FileViewRefusal.TooLarge));
    }

    [Fact]
    public async Task Bytes_that_are_not_utf8_are_not_text()
    {
        (ThreadId thread, string folder) = await ThreadAsync();
        await File.WriteAllBytesAsync(Path.Combine(folder, "image.md"), [0x89, 0x50, 0x4E, 0x47, 0xFF, 0xFE], Token);

        (await Files.ReadForViewAsync(thread, "image.md", Token)).ShouldBe(new FileViewRefused(FileViewRefusal.NotText));
    }

    [Fact]
    public async Task A_file_in_a_git_folder_is_refused()
    {
        (ThreadId thread, string folder) = await ThreadAsync();
        Write(Path.Combine(folder, ".git", "config"), "[remote]\n");

        (await Files.ReadForViewAsync(thread, ".git/config", Token)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task The_threads_reports_in_saffrons_store_are_read_and_another_threads_are_not()
    {
        // ADR 0063, point 10: a report lives in <data>/reports/<thread>/, and the view opens it there (the strip's Open report).
        (ThreadId thread, _) = await ThreadAsync();
        ThreadId other = await _fixture.RunThreadAsync("Another");
        string report = Path.Combine(_fixture.Paths.ReportDirectory(thread.Value), "2026-12-14-abcdef12.md");
        Write(report, "# Report");
        string theirs = Path.Combine(_fixture.Paths.ReportDirectory(other.Value), "2026-12-14-12345678.md");
        Write(theirs, Canary);

        (await Files.ReadForViewAsync(thread, report, Token)).ShouldBeOfType<FileViewText>().ShouldSatisfyAllConditions(file => file.Text.ShouldBe("# Report"), file => file.IsMarkdown.ShouldBeTrue());
        (await Files.ReadForViewAsync(thread, theirs, Token)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task Saving_a_report_the_thread_never_wrote_is_refused_and_writes_nothing()
    {
        // ADR 0063, point 10 (feature 0020, AC-13): only the thread's own report is saved; ReportSaveTests covers the rest.
        (ThreadId thread, string folder) = await ThreadAsync();

        (await Files.SaveReportToProjectAsync(thread, "r.md", "docs", Token)).ShouldBeOfType<ReportNotSaved>().Reason.ShouldNotBe(ReportSaveRefusal.NotBuilt);
        Directory.Exists(Path.Combine(folder, "docs")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_projects_old_reports_folder_is_no_longer_a_root()
    {
        await _fixture.StartAsync();
        string project = Path.Combine(_fixture.Root, "projects", "saffron-project");
        string common = Path.Combine(project, ".git");
        Directory.CreateDirectory(common);
        _fixture.Git.AddRepository(project, new Core.Git.RepositoryFacts(project, common, common, string.Empty, "main", null), [new BaseBranch("main", false)]);
        string projectId = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(project, Token)).ProjectId;
        StartThreadResult started = await _fixture.Engine.Threads.StartAsync(new ProjectSource(projectId), "Hello", new Placement(WorkspaceKind.Worktree, "main"), Token);
        ThreadId thread = started.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = _fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        string report = Path.Combine(project, AppIdentity.ProjectFolderName, "reports", "2026-12-14-abcdef12.md");
        Write(report, "# Report");

        (await Files.ReadForViewAsync(thread, report, Token)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    [Fact]
    public async Task The_log_says_only_whether_a_file_was_shown_and_why_not()
    {
        // AC-12.
        (ThreadId thread, string folder) = await ThreadAsync();
        Write(Path.Combine(folder, "fileviewpath-shown.md"), Canary);
        await Files.ReadForViewAsync(thread, "fileviewpath-shown.md", Token);
        await Files.ReadForViewAsync(thread, "fileviewpath-missing.md", Token);
        await _fixture.CloseAsync();

        EngineFixture.FilesContaining(_fixture.LogDirectory, Canary).ShouldBeEmpty();
        EngineFixture.FilesContaining(_fixture.LogDirectory, "fileviewpath").ShouldBeEmpty();
        string log = string.Concat(Directory.GetFiles(_fixture.LogDirectory).Select(File.ReadAllText));
        log.ShouldContain("\"Id\":1126");
        log.ShouldContain("\"Reason\":\"Missing\"");
    }

    [Fact]
    public async Task A_linked_reports_folder_does_not_widen_the_roots()
    {
        (ThreadId thread, _) = await ThreadAsync();
        string home = Path.Combine(_fixture.Root, "fakehome");
        Write(Path.Combine(home, ".ssh", "id_ed25519"), Canary);
        Directory.CreateDirectory(_fixture.Paths.ReportRoot);
        Directory.CreateSymbolicLink(_fixture.Paths.ReportDirectory(thread.Value), home);

        (await Files.ReadForViewAsync(thread, Path.Combine(home, ".ssh", "id_ed25519"), Token)).ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
        (await Files.ReadForViewAsync(thread, Path.Combine(_fixture.Paths.ReportDirectory(thread.Value), ".ssh", "id_ed25519"), Token))
            .ShouldBe(new FileViewRefused(FileViewRefusal.OutsideThread));
    }

    private async Task<(ThreadId Thread, string Folder)> ThreadAsync()
    {
        await _fixture.StartAsync();
        ThreadId thread = await _fixture.RunThreadAsync();
        return (thread, _fixture.Paths.ScratchDirectory(thread.Value));
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
