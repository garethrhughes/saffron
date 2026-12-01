using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.Contracts.Workspace;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>DQ-51: in place of the composer, a missing project's folder sentence and a ghost Remove project.</summary>
public sealed class MissingProjectComposerTests
{
    [Fact]
    public async Task A_new_thread_in_a_missing_project_says_where_its_folder_was_and_offers_remove_project()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        using NewThreadViewModel form = new(harness.Services, harness.World.Workspace, new ProjectSource("fragile"));
        form.SetProjects(harness.World.Workspace.Snapshot.Projects);

        form.Activate();
        await harness.Ui.Until(() => form.Composer.IsProjectMissing);

        form.Composer.ShowsInput.ShouldBeFalse();
        form.Composer.HasBlockSentence.ShouldBeFalse();
        form.Composer.ProjectMissingSentence.ShouldBe("This project's folder isn't at ~/Documents/fragile any more. Put it back, or remove the project.");
        form.Composer.OffersRemoveProject.ShouldBeTrue();

        form.Composer.RemoveProjectCommand.ShouldNotBeNull().Execute(null);
        // The removal goes to the service off the UI thread and posts nothing back: wait for the call itself.
        for (int attempt = 0; attempt < 500 && harness.World.Workspace.RemovedProjects.Count == 0; attempt++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        harness.World.Workspace.RemovedProjects.ShouldBe(["fragile"]);
    }

    [Fact]
    public void A_composer_that_can_send_shows_its_input()
    {
        using Harness harness = new();
        ComposerViewModel composer = new(ComposerForm.Reply, harness.Providers, _ => Task.CompletedTask, () => { });

        composer.Apply(new ComposerState(SendBlock.None, []));

        (composer.IsProjectMissing, composer.ShowsInput).ShouldBe((false, true));
    }
}
