using Saffron.Contracts.Workspace;
using Saffron.Core.Projects;
using Saffron.Core.Storage;
using Saffron.Engine.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0047, round D, infosec N-1: Settings, Projects on a project whose folder doesn't answer, on a clock the test moves.</summary>
public sealed class ProjectFolderNeverAnswersTests : IAsyncDisposable
{
    private readonly ManualTimeProvider _time = new();
    private readonly EngineFixture _fixture;

    public ProjectFolderNeverAnswersTests() => _fixture = new EngineFixture(_time);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string Project => Path.Combine(_fixture.Root, "projects", "far");

    private IProjectSettings Settings => _fixture.Engine.ProjectSettings;

    public ValueTask DisposeAsync() => _fixture.DisposeAsync();

    /// <summary>A network folder that is gone: the look at it never returns, and heeds nothing. The change is made, the page says what it couldn't read, and the next request goes on.</summary>
    [Fact]
    public async Task A_folder_that_never_answers_is_given_up_after_the_limit_and_a_withdrawal_is_made()
    {
        Directory.CreateDirectory(Project);
        TaskCompletionSource detected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _fixture.Signals.CommandsDetected = () => detected.TrySetResult();
        await _fixture.StartAsync();
        string project = ((ProjectAdded)await _fixture.Engine.Workspace.AddProjectAsync(Project, Token)).ProjectId;
        await detected.Task.WaitAsync(Token);
        await _fixture.Store.WriteAsync(
            new WriteCommand([new AcceptProjectCommandsFile(project, "file-hash"), new SetUserProjectCommand(project, "build", "mine")], Flush: true), Token);
        using ManualResetEventSlim answers = new();
        using SemaphoreSlim looked = new(0);
        _fixture.Files.Looking = path =>
        {
            if (path == Project)
            {
                looked.Release();
                answers.Wait(CancellationToken.None);
            }
        };

        try
        {
            Task<ProjectSettings?> withdrawing = Settings.WithdrawAcceptanceAsync(project, Token);
            await looked.WaitAsync(Token);
            _time.Advance(IProjectSettings.FolderLimit - TimeSpan.FromMilliseconds(1));
            withdrawing.IsCompleted.ShouldBeFalse();
            _time.Advance(TimeSpan.FromMilliseconds(1));
            ProjectSettings withdrawn = (await withdrawing)!;

            (withdrawn.HasAcceptance, withdrawn.FileProblem, withdrawn.Problem).ShouldBe((false, "Couldn't read this project's settings.", null));
            withdrawn.Commands.ShouldContain(command => command.Name == "build" && command.Line == "mine");
            (await _fixture.Store.ReadProjectCommandsAsync(project, Token)).State.AcceptedFileSha256.ShouldBeNull();

            Task<ProjectSettings?> detecting = Settings.DetectAgainAsync(project, Token);
            for (int look = 0; look < 2; look++)
            {
                await looked.WaitAsync(Token);
                _time.Advance(IProjectSettings.FolderLimit);
            }

            (await detecting)!.Problem.ShouldBe(ProjectSettingsService.CouldNotDetect);
        }
        finally
        {
            _fixture.Files.Looking = null;
            answers.Set();
        }
    }
}
