using System.Runtime.Versioning;
using Saffron.Contracts.Hosting;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Integrated;

/// <summary>
/// Feature 0020, AC-13 (ADR 0063, point 10): a workflow's report lives in Saffron's own store, and saving it into the project is
/// the user's action, through the folder policy: a new file in a folder of the thread's working folder, never outside it, never in
/// a git folder or a definitions folder, never through a link, and never replacing a file. Against a real repository.
/// </summary>
[SupportedOSPlatform("linux")]
[HostOnly(HostNeed.RealGit)]
public sealed class ReportSaveTests : IAsyncDisposable
{
    private const string Built = """{"summary":"Made it."}""";

    private readonly RealGitWorld _world = new();

    public ReportSaveTests()
    {
        Fixture.HomeDirectory = Path.Combine(_world.Root, "user");
        WorkflowFiles.Agent(HomeRoot, "developer", "  summary: { type: text }\n");
        WorkflowFiles.Write(Path.Combine(HomeRoot, "workflows", "flow.yml"), """
            name: Reported
            steps:
              - agent: developer
              - report:
                  from: all
            """);
    }

    private EngineFixture Fixture => _world.Fixture;

    private IThreadFiles Files => Fixture.Engine.Files;

    private string HomeRoot => Path.Combine(Fixture.HomeDirectory!, AppIdentity.GlobalFolderName);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _world.DisposeAsync();

    [Fact]
    public async Task The_report_is_copied_into_the_folder_the_user_chose_in_the_threads_working_folder()
    {
        (ThreadId thread, string name) = await ReportedAsync();

        ReportSaved saved = (await Files.SaveReportToProjectAsync(thread, name, ReportSaving.DefaultFolder, Token)).ShouldBeOfType<ReportSaved>();

        saved.Path.ShouldBe(".saffron/reports/" + name);
        File.ReadAllText(Path.Combine(_world.WorkingDirectory(thread), ".saffron", "reports", name))
            .ShouldBe(File.ReadAllText(Path.Combine(Fixture.Paths.ReportDirectory(thread.Value), name)));
    }

    [Fact]
    public async Task Another_folder_is_made_as_it_is_named()
    {
        (ThreadId thread, string name) = await ReportedAsync();

        ReportSaved saved = (await Files.SaveReportToProjectAsync(thread, name, "docs/reports", Token)).ShouldBeOfType<ReportSaved>();

        saved.Path.ShouldBe("docs/reports/" + name);
        File.Exists(Path.Combine(_world.WorkingDirectory(thread), "docs", "reports", name)).ShouldBeTrue();
    }

    [Fact]
    public async Task A_name_already_taken_is_never_replaced()
    {
        (ThreadId thread, string name) = await ReportedAsync();
        string taken = Path.Combine(_world.WorkingDirectory(thread), "docs", name);
        Directory.CreateDirectory(Path.GetDirectoryName(taken)!);
        File.WriteAllText(taken, "mine\n");

        ReportSaved saved = (await Files.SaveReportToProjectAsync(thread, name, "docs", Token)).ShouldBeOfType<ReportSaved>();

        saved.Path.ShouldBe("docs/" + Path.GetFileNameWithoutExtension(name) + "-2.md");
        File.ReadAllText(taken).ShouldBe("mine\n");
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("/tmp")]
    [InlineData(".git/reports")]
    [InlineData(".saffron/agents")]
    [InlineData(".saffron/skills/mine")]
    [InlineData(".saffron/workflows")]
    [InlineData(".saffron")]
    [InlineData(".SAFFRON/Agents")]
    [InlineData("docs/.saffron/agents")]
    [InlineData("docs/.saffron")]
    [InlineData(".saffron/reports/.saffron/agents")]
    [InlineData("docs\0/reports")]
    public async Task A_folder_the_policy_refuses_is_refused_and_nothing_is_written(string folder)
    {
        (ThreadId thread, string name) = await ReportedAsync();

        (await Files.SaveReportToProjectAsync(thread, name, folder, Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.FolderRefused));

        Directory.EnumerateFiles(_world.Root, name, SearchOption.AllDirectories)
            .ShouldBe([Path.Combine(Fixture.Paths.ReportDirectory(thread.Value), name)], ignoreOrder: true);
    }

    [Fact]
    public async Task A_folder_that_is_a_link_is_refused()
    {
        (ThreadId thread, string name) = await ReportedAsync();
        string elsewhere = Path.Combine(_world.Root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateSymbolicLink(Path.Combine(_world.WorkingDirectory(thread), "linked"), elsewhere);

        (await Files.SaveReportToProjectAsync(thread, name, "linked", Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.FolderRefused));
        Directory.EnumerateFileSystemEntries(elsewhere).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("missing.md")]
    [InlineData("../report.md")]
    [InlineData("")]
    [InlineData("..")]
    public async Task A_report_the_thread_does_not_have_is_refused(string report)
    {
        (ThreadId thread, _) = await ReportedAsync();

        (await Files.SaveReportToProjectAsync(thread, report, ReportSaving.DefaultFolder, Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.NoReport));
    }

    [Fact]
    public async Task A_report_that_is_a_link_is_refused()
    {
        (ThreadId thread, _) = await ReportedAsync();
        string secret = Path.Combine(_world.Root, "secret.md");
        File.WriteAllText(secret, "not a report\n");
        File.CreateSymbolicLink(Path.Combine(Fixture.Paths.ReportDirectory(thread.Value), "linked.md"), secret);

        (await Files.SaveReportToProjectAsync(thread, "linked.md", ReportSaving.DefaultFolder, Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.NoReport));
    }

    [Fact]
    public async Task A_scratchpad_thread_has_no_project_to_save_into()
    {
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Reply("Hello back."));
        ThreadId thread = await Fixture.StartThreadAsync();

        (await Files.SaveReportToProjectAsync(thread, "report.md", ReportSaving.DefaultFolder, Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.NoProject));
    }

    [Fact]
    public async Task Another_threads_report_cannot_be_named_through_the_reports_folder()
    {
        (ThreadId first, string name) = await ReportedAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId second = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "workflow:flow", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(second))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        // The first thread's report, named from the second's reports folder: never read across threads.
        string across = "../" + Path.GetFileName(Fixture.Paths.ReportDirectory(first.Value)) + "/" + name;
        File.Exists(Path.Combine(Fixture.Paths.ReportDirectory(second.Value), across)).ShouldBeTrue();

        (await Files.SaveReportToProjectAsync(second, across, "docs", Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.NoReport));
        Directory.Exists(Path.Combine(_world.WorkingDirectory(second), "docs")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_report_is_named_by_its_file_name_alone()
    {
        // A path inside the reports folder is refused by its name, before anything is opened (reviewer, R2); the opener that reads
        // the report refuses one that leaves the folder as well (the test above).
        (ThreadId thread, string name) = await ReportedAsync();
        string folder = Fixture.Paths.ReportDirectory(thread.Value);
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.Copy(Path.Combine(folder, name), Path.Combine(folder, "sub", name));

        (await Files.SaveReportToProjectAsync(thread, "sub/" + name, "docs", Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.NoReport));
        Directory.Exists(Path.Combine(_world.WorkingDirectory(thread), "docs")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_report_that_is_a_pipe_is_refused_and_never_waited_on()
    {
        (ThreadId thread, _) = await ReportedAsync();
        string pipe = Path.Combine(Fixture.Paths.ReportDirectory(thread.Value), "pipe.md");
        Mkfifo(pipe);

        (await Files.SaveReportToProjectAsync(thread, "pipe.md", ReportSaving.DefaultFolder, Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.NoReport));
    }

    [Fact]
    public async Task A_folder_the_thread_may_not_write_is_refused()
    {
        // A checkout thread's hooks folder inside the tree is protected from the thread (section 5.4), and from a report saved into it.
        _world.MakeRepository();
        Directory.CreateDirectory(Path.Combine(_world.Repository, ".githooks"));
        File.WriteAllText(Path.Combine(_world.Repository, ".githooks", "README"), "hooks\n");
        _world.Commit("hooks");
        _world.PlainGit(_world.Repository, "config", "core.hooksPath", ".githooks");
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Checkout, "workflow:flow", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        string name = Path.GetFileName(Directory.EnumerateFiles(Fixture.Paths.ReportDirectory(thread.Value)).Single());

        (await Files.SaveReportToProjectAsync(thread, name, ".githooks", Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.FolderRefused));
        File.Exists(Path.Combine(_world.Repository, ".githooks", name)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_scratchpad_thread_with_a_report_has_no_project_to_save_it_into()
    {
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId thread = (await _world.Threads.StartAsync(new ScratchpadSource(), "Change it", new Placement(WorkspaceKind.Scratchpad, null), "workflow:flow", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        string name = Path.GetFileName(Directory.EnumerateFiles(Fixture.Paths.ReportDirectory(thread.Value)).Single());

        (await Files.SaveReportToProjectAsync(thread, name, ReportSaving.DefaultFolder, Token)).ShouldBe(new ReportNotSaved(ReportSaveRefusal.NoProject));
        Directory.EnumerateFiles(_world.Root, name, SearchOption.AllDirectories).ShouldBe([Path.Combine(Fixture.Paths.ReportDirectory(thread.Value), name)]);
    }

    [Fact]
    public async Task A_save_waits_while_a_commit_holds_the_work_tree()
    {
        // Infosec re-check, N-2 (reviewer, R7): the save takes the same gate as a commit, keyed by the work tree. The project is a
        // folder below the repository's root, so the working folder and the work tree differ.
        _world.MakeRepository();
        File.WriteAllText(Path.Combine(_world.Home, ".gitconfig"), "[user]\n\tname = Ada Example\n\temail = ada@example.invalid\n");
        await _world.StartAsync(Path.Combine(_world.Repository, "src"));
        Fixture.Provider.Enqueue(_world.Acting(folder => File.WriteAllText(Path.Combine(folder, "new.txt"), "fresh\n"))
            .Emit(new Saffron.Core.Providers.OutputReturned(Built)).Emit(new Saffron.Core.Providers.TurnCompleted()));
        ThreadId committing = await CheckoutDoneAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        ThreadId saving = await CheckoutDoneAsync();
        string name = Path.GetFileName(Directory.EnumerateFiles(Fixture.Paths.ReportDirectory(saving.Value)).Single());
        Saffron.Contracts.Commits.CommitState state = await Fixture.Engine.Commits.ReadStateAsync(committing, Token);
        TaskCompletionSource waiting = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Fixture.Signals.ReportSaveFolderAwaited = () => waiting.TrySetResult();
        Task<ReportSaveResult> save = Task.FromResult<ReportSaveResult>(new ReportNotSaved(ReportSaveRefusal.NoReport));
        Task first = Task.CompletedTask;
        Saffron.Core.Threads.ThreadEngine.BeforeSecondLook.Value = async () =>
        {
            save = Files.SaveReportToProjectAsync(saving, name, ReportSaving.DefaultFolder, Token);
            first = await Task.WhenAny(waiting.Task, save);
        };

        Saffron.Contracts.Commits.CommitResult result;
        try
        {
            result = await Fixture.Engine.Commits.CommitWithoutReviewAsync(new Saffron.Contracts.Commits.CommitRequest(committing, state.Tree!, "Add new") { Listed = state.Listed }, Token);
        }
        finally
        {
            Saffron.Core.Threads.ThreadEngine.BeforeSecondLook.Value = null;
            Fixture.Signals.ReportSaveFolderAwaited = null;
        }

        first.ShouldBeSameAs(waiting.Task);
        result.ShouldBeOfType<Saffron.Contracts.Commits.Committed>();
        (await save.WaitAsync(Token)).ShouldBeOfType<ReportSaved>();
    }

    private static void Mkfifo(string path)
    {
        using System.Diagnostics.Process made = System.Diagnostics.Process.Start("mkfifo", [path])!;
        made.WaitForExit();
        made.ExitCode.ShouldBe(0);
    }

    /// <summary>A My checkout thread of the reported workflow, Done; its turn is the one queued last.</summary>
    private async Task<ThreadId> CheckoutDoneAsync()
    {
        ThreadId thread = (await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Checkout, "workflow:flow", AgentOrigin.EveryProject, Token))
            .ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        return thread;
    }

    /// <summary>A worktree thread of the reported workflow, Done, and its report's file name.</summary>
    private async Task<(ThreadId Thread, string Name)> ReportedAsync()
    {
        _world.MakeRepository();
        await _world.StartAsync();
        Fixture.Provider.Enqueue(FakeTurn.Returning(Built));
        StartThreadResult result = await _world.Threads.StartAsync(new ProjectSource(_world.ProjectId), "Change it", SnapshotWorld.Worktree, "workflow:flow", AgentOrigin.EveryProject, Token);
        ThreadId thread = result.ShouldBeOfType<ThreadStarted>().Id;
        await using (ThreadView view = Fixture.Observe(thread))
        {
            await view.WaitForStateAsync(ThreadState.Done);
        }

        string name = Path.GetFileName(Directory.EnumerateFiles(Fixture.Paths.ReportDirectory(thread.Value)).Single());
        return (thread, name);
    }
}
