using Saffron.Contracts.Workspace;
using Saffron.UI.Controls;
using Saffron.UI.Infrastructure;
using Saffron.UI.Settings;

namespace Saffron.UI.Workspace;

/// <summary>The one question before a project is removed (DQ-52, DQ-503), wherever it is asked for: Settings, Projects, and a new thread's form.</summary>
internal static class RemovingProjects
{
    /// <summary>What goes is read at the press. Where that couldn't be read, all there can be is named: nothing is said to be absent that wasn't looked for.</summary>
    /// <returns>True when the user chose Remove.</returns>
    public static async Task<bool> AskAsync(IWorkspaceService workspace, DialogPresenter dialogs, IUiDispatcher ui, ProjectRow? project)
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
            goes = new ProjectBelongings(OwnCommands: true, ReviewRule: true, Accepted: true, ConnectionValues: true, Choices: true);
        }

        DialogRequest question = ProjectSentences.RemoveDialog(project.Name, Points(goes));
        return await dialogs.ShowFromAnyThreadAsync(ui, question).ConfigureAwait(false) != question.CancelButton;
    }

    private static IReadOnlyList<string> Points(ProjectBelongings goes) =>
    [
        .. new[]
        {
            (goes.OwnCommands, ProjectSentences.OwnCommands), (goes.ReviewRule, ProjectSentences.ItsRule), (goes.Accepted, ProjectSentences.WhatYouAccepted),
            (goes.ConnectionValues, ProjectSentences.ConnectionValues), (goes.Choices, ProjectSentences.Choices),
        }.Where(each => each.Item1).Select(each => each.Item2),
    ];
}
