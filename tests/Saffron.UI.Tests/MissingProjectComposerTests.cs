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
        harness.Ui.Post(() => form.SetProjects(harness.World.Workspace.Snapshot.Projects));

        harness.Ui.Post(() => form.Activate());
        await harness.Ui.Until(() => form.Composer.IsProjectMissing);

        harness.Ui.Run(() => form.Composer.ShowsInput).ShouldBeFalse();
        harness.Ui.Run(() => form.Composer.HasBlockSentence).ShouldBeFalse();
        harness.Ui.Run(() => (form.Composer.ProjectMissingLead, form.Composer.ProjectMissingPath, form.Composer.ProjectMissingTail)).ShouldBe(("This project's folder isn't at ", "~/Documents/fragile", " any more. Put it back, or remove the project."));
        harness.Ui.Run(() => form.Composer.OffersRemoveProject).ShouldBeTrue();

        TaskCompletionSource removed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.World.Workspace.OnRemoveProject = _ => removed.TrySetResult();
        harness.Ui.Run(() => form.Composer.RemoveProjectCommand).ShouldNotBeNull().Execute(null);
        await harness.Ui.Until(() => harness.Services.Dialogs.Current is not null);
        harness.Ui.Post(() => harness.Services.Dialogs.Choose(1));

        // The removal goes to the service off the UI thread and posts nothing back: wait for the call itself.
        await removed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        harness.World.Workspace.RemovedProjects.ShouldBe(["fragile"]);
    }

    /// <summary>DQ-53's reason for a missing project is DQ-51's sentence, which the composer's place already says: once only.</summary>
    [Fact]
    public async Task A_new_thread_in_a_missing_project_says_its_sentence_once()
    {
        using Harness harness = new(Fixtures.Create(Fixtures.ProjectMissing)!);
        using NewThreadViewModel form = new(harness.Services, harness.World.Workspace, new ProjectSource("fragile"));
        harness.Ui.Post(() => form.SetProjects(harness.World.Workspace.Snapshot.Projects));

        harness.Ui.Post(() => form.Activate());
        await harness.Ui.Until(() => form.Composer.IsProjectMissing);

        harness.Ui.Run(() => form.HasStatusLine).ShouldBeFalse();
    }

    [Fact]
    public void A_thread_in_a_missing_project_says_where_its_folder_was_and_to_put_it_back_or_delete_the_thread()
    {
        using Harness harness = new();
        ComposerViewModel composer = new(ComposerForm.Reply, harness.Providers, _ => Task.CompletedTask, () => { });

        harness.Ui.Post(() => composer.ProjectPath = "~/code/old-site");
        harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.ProjectMissing, [])));

        harness.Ui.Run(() => (composer.ProjectMissingLead, composer.ProjectMissingPath, composer.ProjectMissingTail)).ShouldBe(("This project's folder isn't at ", "~/code/old-site", " any more. Put it back to carry on, or delete this thread."));
    }

    [Fact]
    public void A_thread_in_a_missing_project_offers_delete_this_thread_and_not_remove_project()
    {
        using Harness harness = new();
        int deletes = 0;
        ComposerViewModel composer = new(ComposerForm.Reply, harness.Providers, _ => Task.CompletedTask, () => { })
        {
            DeleteThreadCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() => deletes++),
        };

        harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.ProjectMissing, [])));
        harness.Ui.Post(() => composer.DeleteThreadCommand.Execute(null));

        harness.Ui.Run(() => (composer.OffersDeleteThread, composer.OffersRemoveProject, composer.DeleteThreadText, deletes)).ShouldBe((true, false, "Delete this thread…", 1));
    }

    [Fact]
    public void A_new_thread_in_a_missing_project_offers_no_delete_this_thread()
    {
        using Harness harness = new();
        ComposerViewModel composer = new(ComposerForm.NewThread, harness.Providers, _ => Task.CompletedTask, () => { });

        harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.ProjectMissing, [])));

        harness.Ui.Run(() => composer.OffersDeleteThread).ShouldBeFalse();
    }

    [Fact]
    public void A_composer_that_can_send_shows_its_input()
    {
        using Harness harness = new();
        ComposerViewModel composer = new(ComposerForm.Reply, harness.Providers, _ => Task.CompletedTask, () => { });

        harness.Ui.Post(() => composer.Apply(new ComposerState(SendBlock.None, [])));

        harness.Ui.Run(() => (composer.IsProjectMissing, composer.ShowsInput)).ShouldBe((false, true));
    }
}
