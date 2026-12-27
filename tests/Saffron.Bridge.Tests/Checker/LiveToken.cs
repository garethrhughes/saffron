using Saffron.Contracts.Common;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>
/// The token of the live run (feature 0046, AC-20): what a person typed for this one run. It goes to the program the way the app's does, and
/// everything that is written passes <see cref="Clean"/> first, so that a program that repeats it puts it nowhere.
/// </summary>
internal sealed class LiveToken
{
    private readonly string _token;

    private LiveToken(string token) => _token = token;

    public SecretText Secret => new(_token);

    /// <summary>Takes it out of this process's environment, so that nothing started later has it; null when there is none, or it can't be one.</summary>
    public static LiveToken? Take()
    {
        string token = Environment.GetEnvironmentVariable(SpawnContract.TokenVariable) ?? string.Empty;
        Environment.SetEnvironmentVariable(SpawnContract.TokenVariable, null);
        return Of(token);
    }

    public static LiveToken? Of(string token) =>
        new ClaudeCredentialScheme().Check(ClaudeCredentialScheme.Token, new SecretText(token)) == CredentialShape.Ok ? new LiveToken(token) : null;

    public string Clean(string text) => text.Replace(_token, "(the token)", StringComparison.Ordinal);

    public CheckReply? Clean(CheckReply? reply) => reply is null ? null : reply with
    {
        Text = reply.Text is null ? null : Clean(reply.Text),
        FailureCode = reply.FailureCode is null ? null : Clean(reply.FailureCode),
        Model = reply.Model is null ? null : Clean(reply.Model),
    };
}
