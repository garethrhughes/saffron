using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Contracts.Common;
using Saffron.Contracts.Connections;
using Saffron.Core.Secrets;
using Saffron.Core.Storage;
using Saffron.Core.Text;

namespace Saffron.Core.Connections;

/// <summary>What one start of a server is given besides Saffron's own environment.</summary>
/// <param name="Values">By name, one for each the connection lists; none when there is a <paramref name="Problem"/>.</param>
/// <param name="Problem">One of <see cref="ConnectionCodes"/>; null when all of them are here.</param>
public sealed record ConnectionValuesRead(IReadOnlyDictionary<string, SecretText> Values, string? Problem);

/// <summary>The values of the user's connections as a server's start asks for them (feature 0040, AC-13).</summary>
public interface IConnectionValues
{
    /// <summary>
    /// Each value <paramref name="connection"/> lists, or why it can't start: one is missing, was entered for another way of running, or
    /// can't be read. Only what the user just pressed may give <see cref="SecretPrompt.Allowed"/>. Nothing is kept.
    /// </summary>
    Task<ConnectionValuesRead> ReadAsync(ConnectionDefinition connection, SecretPrompt prompt, CancellationToken cancellationToken);
}

/// <summary>A value that is in the keychain, or may be. Holds nothing of it.</summary>
/// <param name="RunsAs">How the connection was run when the user entered it, or said that it may have it since (<see cref="ConnectionDefinition.RunsAsDigest"/>); empty until the keychain has taken it.</param>
/// <param name="Owed">Its deletion was asked for: it is given to nothing any more, and stays on the list until the keychain has let it go.</param>
internal sealed record KeptConnectionValue(ConnectionRef Connection, string Name, string RunsAs, bool Owed)
{
    /// <summary>
    /// For a web server's, the whole address it was entered for, or that the user said it may go to since; null for a command's, as every value kept before there
    /// were others is (feature 0042, AC-15).
    /// </summary>
    public string? Address { get; init; }

    /// <summary>
    /// Whether it may be given to <paramref name="connection"/> once the user says so: one of the same kind and, for a web server, at the same scheme, host and
    /// port. A project's has to be at the very same address, as many hosts serve different people by path. Nothing else can make a value go elsewhere.
    /// </summary>
    public bool MayServe(ConnectionDefinition connection) =>
        Connection == connection.Ref && !Owed && (connection.Web is ConnectionWeb web
            ? connection.Ref.IsUsers ? OriginOf(Address) == web.Address.Origin : Address == web.Address.Text
            : Address is null);

    /// <summary>An <see cref="Address"/> that is no connection's of either kind.</summary>
    internal const string NoPlace = "";

    private static string? OriginOf(string? address) => address is not null && WebAddress.TryRead(address, out WebAddress? read, out _) ? read.Origin : null;

    /// <summary>For a project's connection, the project's name when the value was entered: it is still listed when the project is gone (feature 0040, AC-23).</summary>
    public string? ProjectName { get; init; }

    public override string ToString() => nameof(KeptConnectionValue);
}

/// <summary>
/// The values the user's connections need (feature 0040, AC-12 to AC-15; ADR 0083, point 9): in the keychain, one item for each, and in
/// Saffron's database only that there is one, whose it is and what it was entered for. That list is what is believed: an item it does not
/// have is not looked for, so a value is never found by accident, and one it has is never forgotten before the keychain says it is gone.
/// A value is not kept here and never logged.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The semaphore's wait handle is never asked for, so there is nothing to dispose.")]
internal sealed class ConnectionValues(ISecretStore secrets, IThreadStore store, TimeProvider time) : IConnectionValues
{
    public const string SecretKind = "connection-value";
    public const string SettingPrefix = "connections.value.";

    /// <summary>The most characters a value can have: the kernel takes 128 KiB for one, in bytes.</summary>
    public const int MostCharacters = 16 * 1024;

    // One change at a time. A read takes no turn: it could wait for a prompt the user leaves open.
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly ConcurrentDictionary<SecretKey, KeptConnectionValue> _kept = new();

    /// <summary>
    /// The one item of the keychain that is this value's. An id and a value's name have no '/' (<see cref="ConnectionToolNames.IsId"/>), so whatever a
    /// project's stored id has, no two of the three give one text.
    /// </summary>
    public static SecretKey KeyOf(ConnectionRef connection, string name) => new(SecretKind, $"{ConnectionScope.Of(connection)}/{connection.Id}/{name}");

    /// <summary>Why <paramref name="value"/> can't be one, as a sentence; null when it can.</summary>
    public static string? WhyNot(SecretText value)
    {
        ArgumentNullException.ThrowIfNull(value);
        string text = value.Reveal();
        return text.Length == 0 ? "The value is empty."
            : text.Length > MostCharacters ? "The value is too long."
            : !IsText(text) ? "The value holds a character no program can be given."
            : null;
    }

    /// <summary>The same for a value of <paramref name="connection"/>'s: one that goes into a header has a rule of its own.</summary>
    public static string? WhyNot(ConnectionDefinition connection, SecretText value)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return connection.Web is null ? WhyNot(value) : HeaderValue.WhyNot(value);
    }

    /// <summary>All that is kept, in no order.</summary>
    public IReadOnlyList<KeptConnectionValue> All => [.. _kept.Values];

    /// <summary>
    /// Reads what is kept, at the engine's start. The setting's key says whose a value is. When the row under it doesn't say the rest, or says it of
    /// another, the value is listed to be deleted and is given to nothing: the keychain may have it still.
    /// </summary>
    /// <returns>How many rows say nothing at all.</returns>
    public async Task<int> LoadAsync(CancellationToken cancellationToken)
    {
        int unreadable = 0;
        foreach ((string setting, string json) in await store.ReadSettingsAsync(SettingPrefix, cancellationToken).ConfigureAwait(false))
        {
            if (Named(setting[SettingPrefix.Length..]) is not (ConnectionRef connection, string name))
            {
                unreadable++;
                continue;
            }

            _kept[KeyOf(connection, name)] = Parse(json) is KeptConnectionValue kept && kept.Connection == connection && kept.Name == name ? kept : new KeptConnectionValue(connection, name, string.Empty, Owed: true);
        }

        return unreadable;
    }

    /// <summary>What <see cref="KeyOf"/> made <paramref name="id"/> of; null when it made no such thing. Only a project's stored id can have a '/' in it.</summary>
    private static (ConnectionRef Connection, string Name)? Named(string id)
    {
        int name = id.LastIndexOf('/');
        int connection = name <= 0 ? -1 : id.LastIndexOf('/', name - 1);
        if (connection < 0 || name == id.Length - 1 || !ConnectionToolNames.IsId(id[(connection + 1)..name]))
        {
            return null;
        }

        try
        {
            return (ConnectionScope.Read(id[..connection], id[(connection + 1)..name]), id[(name + 1)..]);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public async Task<ConnectionValuesRead> ReadAsync(ConnectionDefinition connection, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        Dictionary<string, SecretText> values = new(StringComparer.Ordinal);
        foreach (string name in connection.ValueNames)
        {
            SecretKey key = KeyOf(connection.Ref, name);
            if (!IsFor(connection, key) || await secrets.GetAsync(key, prompt, cancellationToken).ConfigureAwait(false) is not SecretFound { Value: SecretText value }
                || WhyNot(connection, value) is not null || !IsFor(connection, key))
            {
                return new ConnectionValuesRead(new Dictionary<string, SecretText>(), ConnectionCodes.NeedsValues);
            }

            values[name] = value;
        }

        return new ConnectionValuesRead(values, null);
    }

    /// <summary>Whether a value is there, without reading it. One that is not on the list is missing, whatever the keychain has.</summary>
    /// <returns>The state, and why the keychain could not be asked.</returns>
    public async Task<(ConnectionValueState State, SecretStoreProblem Problem)> StateAsync(ConnectionDefinition connection, string name, SecretPrompt prompt, CancellationToken cancellationToken)
    {
        SecretKey key = KeyOf(connection.Ref, name);
        if (_kept.GetValueOrDefault(key) is not { Owed: false })
        {
            return (ConnectionValueState.Missing, SecretStoreProblem.None);
        }

        return await secrets.ExistsAsync(key, prompt, cancellationToken).ConfigureAwait(false) switch
        {
            SecretPresent => (IsFor(connection, key) ? ConnectionValueState.Kept
                : _kept.GetValueOrDefault(key)?.MayServe(connection) == true ? ConnectionValueState.ForAnotherCommand : ConnectionValueState.ForAnotherPlace, SecretStoreProblem.None),
            SecretPresenceUnknown unknown => (ConnectionValueState.Unknown, unknown.Problem),
            _ => (ConnectionValueState.Missing, SecretStoreProblem.None),
        };
    }

    /// <summary>
    /// Keeps <paramref name="value"/> for <paramref name="connection"/> as it is run now, in place of one that is there. On the list before it is
    /// in the keychain, so there is none that Saffron doesn't know of; given to a server only once both have it.
    /// </summary>
    /// <param name="projectName">For a project's connection, the project's name: in the keychain's own list too, where the user may meet it.</param>
    public Task<SecretStoreProblem> SaveAsync(ConnectionDefinition connection, string name, SecretText value, string? projectName, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            SecretKey key = KeyOf(connection.Ref, name);
            KeptConnectionValue? before = _kept.GetValueOrDefault(key);
            KeptConnectionValue kept = new(connection.Ref, name, string.Empty, Owed: false) { ProjectName = projectName, Address = connection.Web?.Address.Text };
            bool isElsewhere = before is { Owed: false } && (!before.MayServe(connection) || before.Address != kept.Address);
            if (before is null || isElsewhere)
            {
                // From here on the keychain may have either value, and neither place may be sent the other's. Whatever stops this in the middle, it is for none.
                await WriteAsync(isElsewhere ? kept with { Address = KeptConnectionValue.NoPlace } : kept).ConfigureAwait(false);
            }

            SecretStoreProblem problem = await secrets.SetAsync(key, value, $"Value {name} of the connection {ConnectionWords.Named(connection.Id, projectName is null ? null : HiddenCharacters.Replace(projectName))}", SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false);
            if (problem == SecretStoreProblem.None)
            {
                await WriteAsync(kept with { RunsAs = connection.RunsAsDigest() }).ConfigureAwait(false);
            }
            else if (before is null && (problem != SecretStoreProblem.Failed || await secrets.ExistsAsync(key, SecretPrompt.Never, cancellationToken).ConfigureAwait(false) is SecretAbsent))
            {
                // Any problem but Failed means that the keychain was never written to, so there is nothing to list.
                await DropAsync(key).ConfigureAwait(false);
            }
            else if (isElsewhere && problem != SecretStoreProblem.Failed)
            {
                await WriteAsync(before!).ConfigureAwait(false);
            }

            return problem;
        },
        cancellationToken);

    /// <summary>The user said that what is kept for <paramref name="connection"/> may be given to it as it is run now. What can't be (<see cref="KeptConnectionValue.MayServe"/>) stays as it is.</summary>
    public Task UseKeptAsync(ConnectionDefinition connection, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            foreach (string name in connection.ValueNames)
            {
                if (_kept.GetValueOrDefault(KeyOf(connection.Ref, name)) is KeptConnectionValue kept && kept.MayServe(connection))
                {
                    await WriteAsync(kept with { RunsAs = connection.RunsAsDigest(), Address = connection.Web?.Address.Text }).ConfigureAwait(false);
                }
            }

            return true;
        },
        cancellationToken);

    /// <summary>
    /// The user changed the names <paramref name="before"/> lists on the page, so that it is <paramref name="after"/>: what was for the one is for
    /// the other. A value that was for neither stays so.
    /// </summary>
    public Task FollowAsync(ConnectionDefinition before, ConnectionDefinition after, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            string old = before.RunsAsDigest();
            foreach (KeptConnectionValue kept in _kept.Values.Where(kept => kept.Connection == before.Ref && kept.RunsAs == old && kept.Address == after.Web?.Address.Text))
            {
                await WriteAsync(kept with { RunsAs = after.RunsAsDigest() }).ConfigureAwait(false);
            }

            return true;
        },
        cancellationToken);

    /// <summary>
    /// Deletes a value. From the first moment it is given to nothing; it is off the list only once the keychain has let it go. One that is not on
    /// the list is gone already.
    /// </summary>
    /// <param name="prompt"><see cref="SecretPrompt.Never"/> for what the user didn't just press for.</param>
    public Task<SecretStoreProblem> DeleteAsync(ConnectionRef connection, string name, CancellationToken cancellationToken, SecretPrompt prompt = SecretPrompt.Allowed) => AloneAsync(
        async () =>
        {
            SecretKey key = KeyOf(connection, name);
            if (_kept.GetValueOrDefault(key) is not KeptConnectionValue kept)
            {
                return SecretStoreProblem.None;
            }

            await WriteAsync(kept with { Owed = true }).ConfigureAwait(false);
            SecretStoreProblem problem = await secrets.DeleteAsync(key, prompt, cancellationToken).ConfigureAwait(false);
            if (problem == SecretStoreProblem.None)
            {
                await DropAsync(key).ConfigureAwait(false);
            }

            return problem;
        },
        cancellationToken);

    /// <summary>Whether the value may be given to <paramref name="connection"/> as it is run now.</summary>
    private bool IsFor(ConnectionDefinition connection, SecretKey key) =>
        _kept.GetValueOrDefault(key) is KeptConnectionValue kept && kept.MayServe(connection) && string.Equals(kept.RunsAs, connection.RunsAsDigest(), StringComparison.Ordinal);

    /// <summary>The whole address a web server's value was entered for, when that is another than <paramref name="connection"/>'s; else null.</summary>
    public string? OtherAddressOf(ConnectionDefinition connection, string name) =>
        _kept.GetValueOrDefault(KeyOf(connection.Ref, name))?.Address is { Length: > 0 } address && address != connection.Web?.Address.Text ? address : null;

    /// <summary>From now on the value is given to nothing: the first half of <see cref="DeleteAsync"/>, for what must be done before the second.</summary>
    /// <returns>Whether there is one.</returns>
    public Task<bool> WithdrawAsync(ConnectionRef connection, string name, CancellationToken cancellationToken) => AloneAsync(
        async () =>
        {
            if (_kept.GetValueOrDefault(KeyOf(connection, name)) is not KeptConnectionValue kept)
            {
                return false;
            }

            await WriteAsync(kept with { Owed = true }).ConfigureAwait(false);
            return true;
        },
        cancellationToken);

    /// <summary>The user pressed to have the keychain unlocked: asks whether one of the values is there, which is all it takes. Nothing when none is kept.</summary>
    public async Task UnlockAsync(CancellationToken cancellationToken)
    {
        if (!_kept.IsEmpty)
        {
            await secrets.ExistsAsync(_kept.Keys.First(), SecretPrompt.Allowed, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DropAsync(SecretKey key)
    {
        await store.WriteAsync(new WriteCommand([new SetSetting(SettingPrefix + key.Id, null, time.GetUtcNow())], Flush: true), CancellationToken.None).ConfigureAwait(false);
        _kept.TryRemove(key, out _);
    }

    /// <summary>What the store refuses is not so here either.</summary>
    private async Task WriteAsync(KeptConnectionValue kept)
    {
        SecretKey key = KeyOf(kept.Connection, kept.Name);
        string json = JsonSerializer.Serialize(new Row(ConnectionScope.Of(kept.Connection), kept.Connection.Id, kept.Name, kept.RunsAs, kept.Owed, kept.ProjectName, kept.Address), ConnectionValueJson.Default.Row);
        await store.WriteAsync(new WriteCommand([new SetSetting(SettingPrefix + key.Id, json, time.GetUtcNow())], Flush: true), CancellationToken.None).ConfigureAwait(false);
        _kept[key] = kept;
    }

    private static KeptConnectionValue? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, ConnectionValueJson.Default.Row) is { Scope: string scope, Connection: string id, Name: string name, RunsAs: string runsAs } row
                ? new KeptConnectionValue(ConnectionScope.Read(scope, id), name, runsAs, row.Owed) { ProjectName = row.Project, Address = row.Address }
                : null;
        }
        catch (Exception unreadable) when (unreadable is JsonException or FormatException)
        {
            return null;
        }
    }

    /// <summary>Whole characters, none of them NUL.</summary>
    private static bool IsText(string text)
    {
        ReadOnlySpan<char> left = text;
        while (!left.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(left, out Rune rune, out int length) != System.Buffers.OperationStatus.Done || rune.Value == 0)
            {
                return false;
            }

            left = left[length..];
        }

        return true;
    }

    private async Task<T> AloneAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await _one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            _one.Release();
        }
    }

    internal sealed record Row(string Scope, string Connection, string Name, string RunsAs, bool Owed, string? Project = null, string? Address = null);
}

[JsonSerializable(typeof(ConnectionValues.Row))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class ConnectionValueJson : JsonSerializerContext;
