using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Storage;

namespace Saffron.Core.Connections;

/// <summary>Clears what Saffron keeps of connections that are gone: their values and sign-ins, what is known of their tools and allowed of them, and whom they were given to.</summary>
/// <param name="forget">Forgets what Saffron keeps of these connections' tools and what threads allow of them; false when the store did not take all of it.</param>
internal sealed class ConnectionClearing(ConnectionValues values, SignIns signIns, SignInAttempts attempts, ProjectConnections projectFiles, Func<Func<ConnectionRef, bool>, CancellationToken, Task<bool>> forget)
{
    public Task<bool> ForgetToolsAsync(Func<ConnectionRef, bool> gone) => forget(gone, CancellationToken.None);

    /// <summary>Ends the sign-in that is under way for one of these, and completes once nothing of it goes on.</summary>
    public Task EndSignInAsync(Func<ConnectionRef, bool> gone) => attempts.EndAsync(gone, SignInCodes.Changed);

    /// <summary>What the user signed in to for these connections goes from the keychain, and all that is kept of it (feature 0043, AC-21).</summary>
    /// <returns>Why one is still there.</returns>
    public async Task<SecretStoreProblem> ForgetSignInsAsync(Func<ConnectionRef, bool> gone)
    {
        await EndSignInAsync(gone).ConfigureAwait(false);
        attempts.Forget(gone);
        SecretStoreProblem kept = SecretStoreProblem.None;
        foreach (KeptSignIn each in signIns.All.Where(each => gone(each.Connection)))
        {
            SecretStoreProblem problem = await signIns.ForgetAsync(each.Connection).ConfigureAwait(false);
            kept = problem == SecretStoreProblem.None ? kept : problem;
        }

        return kept;
    }

    /// <summary>Clears what is left of connections that are gone. Values that can't be deleted don't stop the rest. An access goes whatever becomes of the values.</summary>
    public async Task<ConnectionChange> ClearAsync(Func<ConnectionRef, bool> gone, bool deleteValues)
    {
        SecretStoreProblem kept = SecretStoreProblem.None;
        bool saved = !deleteValues || await ConnectionChanges.SavedAsync(async () =>
        {
            kept = await DeleteValuesAsync(gone).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        SecretStoreProblem access = SecretStoreProblem.None;
        saved &= await ConnectionChanges.SavedAsync(async () =>
        {
            access = await ForgetSignInsAsync(gone).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
        saved &= await ConnectionChanges.SavedAsync(() => forget(gone, CancellationToken.None)).ConfigureAwait(false);
        return access != SecretStoreProblem.None ? ConnectionSignInService.NotDeleted(access)
            : kept != SecretStoreProblem.None ? ConnectionChanges.NotDeleted(kept)
            : saved ? ConnectionChange.Done : ConnectionChanges.NotSaved();
    }

    /// <summary>Deletes every value of these connections that the keychain lets go.</summary>
    /// <returns>Why one is still there.</returns>
    public async Task<SecretStoreProblem> DeleteValuesAsync(Func<ConnectionRef, bool> of)
    {
        SecretStoreProblem kept = SecretStoreProblem.None;
        foreach (KeptConnectionValue value in values.All.Where(value => of(value.Connection)))
        {
            SecretStoreProblem problem = await values.DeleteAsync(value.Connection, value.Name, CancellationToken.None).ConfigureAwait(false);
            kept = problem == SecretStoreProblem.None ? kept : problem;
        }

        return kept;
    }

    public async Task<bool> ForgetAgentsAsync(ConnectionRef connection)
    {
        await projectFiles.WriteAsync(new ForgetConnectionAgents(connection)).ConfigureAwait(false);
        return true;
    }
}
