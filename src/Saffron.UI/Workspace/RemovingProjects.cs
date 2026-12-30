using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Settings;

namespace Saffron.UI.Workspace;

/// <summary>The one question before a project is removed (DQ-52, DQ-503), wherever it is asked for: Settings, Projects, and a new thread's form.</summary>
internal static class RemovingProjects
{
    /// <summary>What goes is read at the press. Where that couldn't be read, all there can be is named: nothing is said to be absent that wasn't looked for.</summary>
    /// <param name="hasMessage">A new thread's form for it has text, which may not be saved yet.</param>
    /// <returns>True when the user chose Remove.</returns>
    public static async Task<bool> AskAsync(IWorkspaceService workspace, DialogPresenter dialogs, IUiDispatcher ui, ProjectRow? project, bool hasMessage = false)
    {
        if (project is null)
        {
            return false;
        }

        ProjectBelongings goes;
        try
        {
            goes = await Task.Run(() => workspace.ReadBelongingsAsync(project.Id, CancellationToken.None)).ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            goes = new ProjectBelongings(OwnCommands: true, LeftOut: true, ReviewRule: true, Accepted: true, ConnectionValues: true, Choices: true, Draft: true);
        }

        DialogRequest question = ProjectSentences.RemoveDialog(project.Name, Points(goes with { Draft = goes.Draft || hasMessage }));
        return await dialogs.ShowFromAnyThreadAsync(ui, question).ConfigureAwait(false) != question.CancelButton;
    }

    private static IReadOnlyList<string> Points(ProjectBelongings goes) =>
    [
        .. new[]
        {
            (goes.OwnCommands, ProjectSentences.OwnCommands), (goes.LeftOut, ProjectSentences.LeftOutFolders), (goes.ReviewRule, ProjectSentences.ItsRule), (goes.Accepted, ProjectSentences.WhatYouAccepted),
            (goes.ConnectionValues, ProjectSentences.ConnectionValues), (goes.Choices, ProjectSentences.Choices),
            (goes.Draft, ProjectSentences.Draft),
        }.Where(each => each.Item1).Select(each => each.Item2),
    ];
}
