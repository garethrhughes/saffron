using System.Collections.Concurrent;
using Saffron.Contracts.Common;
using Saffron.Core.Connections;

namespace Saffron.Engine.Testing;

/// <summary>
/// The network, the port and the browser of a sign-in, as a test says they answer. <see cref="At"/> is told each step before it is answered, and can hold it or fail it:
/// <c>find</c>, <c>listen</c>, <c>register</c>, <c>open</c>, <c>wait</c>, <c>close</c>, <c>exchange</c>, <c>renew</c> and <c>revoke</c>.
/// </summary>
public sealed class FakeSignInWeb : ISignInWeb, ISignInPageOpener
{
    private readonly ConcurrentQueue<string> _steps = new();
    private int _given;

    public IReadOnlyList<string> Steps => [.. _steps];

    public Func<string, Task>? At { get; set; }

    public string Issuer { get; set; } = "https://accounts.example.org/";

    public IReadOnlyList<string> Scopes { get; set; } = ["notes.read"];

    /// <summary>What is found, in place of what the rest says.</summary>
    public Func<SignInFound, SignInFound> Finds { get; set; } = found => found;

    public bool TakesApps { get; set; } = true;

    public bool OffersOfflineAccess { get; set; }

    /// <summary>What the service gives; its refresh token is there unless this says otherwise.</summary>
    public Func<SignInTokens, SignInTokens> Gives { get; set; } = tokens => tokens;

    public bool Revokes { get; set; } = true;

    public bool Opens { get; set; } = true;

    /// <summary>In place of <see cref="Opens"/>: how opening the browser goes, which nobody can stop, as with a window of the system's that stays open.</summary>
    public Func<Task<bool>>? Opening { get; set; }

    /// <summary>What the browser comes back with.</summary>
    public TaskCompletionSource<SignInAnswer> Answer { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Each address the browser was given.</summary>
    public List<string> Opened { get; } = [];

    /// <summary>The access tokens that were withdrawn.</summary>
    public ConcurrentQueue<string> Revoked { get; } = new();

    /// <summary>The client ids tokens were asked with.</summary>
    public List<string> Clients { get; } = [];

    public string LastAccess => $"access-{_given}";

    private async Task StepAsync(string step, CancellationToken cancellationToken)
    {
        _steps.Enqueue(step);
        if (At is Func<string, Task> at)
        {
            await at(step).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<SignInFound> FindAsync(ConnectionDefinition connection, SignInChallenge? heard, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await StepAsync("find", cancellationToken).ConfigureAwait(false);
        SignInService service = new(Issuer, AddressOf("authorize"), AddressOf("token"))
        {
            Registration = TakesApps ? AddressOf("register") : null,
            Revocation = AddressOf("revoke"),
            OffersOfflineAccess = OffersOfflineAccess,
        };
        return Finds(new SignInFound(connection.Web!.Address, connection.Ref.IsUsers, connection.Web.Address.Text, service, heard is { Scopes.Count: > 0 } ? heard.Scopes : Scopes));
    }

    private WebAddress AddressOf(string path) => WebAddress.TryRead(Issuer + path, out WebAddress? address, out _) ? address : throw new InvalidOperationException(path);

    public ISignInPort Listen()
    {
        _steps.Enqueue("listen");
        return new Port(this);
    }

    public async Task<SignInClient> RegisterAsync(SignInFound found, string returnAddress, CancellationToken cancellationToken)
    {
        await StepAsync("register", cancellationToken).ConfigureAwait(false);
        return new SignInClient("registered", null, SignInDocuments.NoSecret) { IsOwn = true };
    }

    public async Task<bool> OpenAsync(SecretText address, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        await StepAsync("open", cancellationToken).ConfigureAwait(false);
        Opened.Add(address.Reveal());
        return Opening is Func<Task<bool>> opening ? await opening().ConfigureAwait(false) : Opens;
    }

    public async Task<SignInTokens> ExchangeAsync(SignInFound found, SignInClient client, SecretText code, SecretText verifier, string returnAddress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        await StepAsync("exchange", cancellationToken).ConfigureAwait(false);
        Clients.Add(client.Id);
        return Give();
    }

    public async Task<SignInTokens> RenewAsync(SignInEntry entry, bool isUsersOwn, CancellationToken cancellationToken)
    {
        await StepAsync("renew", cancellationToken).ConfigureAwait(false);
        return Give();
    }

    public async Task<bool> RevokeAsync(SignInEntry entry, bool isUsersOwn, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        await StepAsync("revoke", cancellationToken).ConfigureAwait(false);
        Revoked.Enqueue(entry.Access.Reveal());
        return Revokes;
    }

    private SignInTokens Give()
    {
        int number = Interlocked.Increment(ref _given);
        return Gives(new SignInTokens(new SecretText($"access-{number}"), new SecretText($"refresh-{number}"), TimeSpan.FromHours(1), null));
    }

    private sealed class Port(FakeSignInWeb web) : ISignInPort
    {
        private readonly CancellationTokenSource _closed = new();

        public int Number => 41234;

        public async Task<SignInAnswer> AnswerAsync(SignInReturn expected, CancellationToken cancellationToken)
        {
            using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closed.Token);
            await web.StepAsync("wait", either.Token).ConfigureAwait(false);
            return await web.Answer.Task.WaitAsync(either.Token).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_closed.IsCancellationRequested)
            {
                web._steps.Enqueue("close");
                await _closed.CancelAsync().ConfigureAwait(false);
            }
        }
    }
}
