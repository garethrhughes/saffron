using Saffron.Contracts.Common;
using Saffron.Core.Secrets;
using Saffron.Platform.Secrets;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Tests;

public sealed class UnavailableSecretStoreTests
{
    private static readonly SecretKey Key = new("some-kind", "default");

    [Theory]
    [InlineData(SecretPrompt.Never)]
    [InlineData(SecretPrompt.Allowed)]
    public async Task Every_call_fails_closed_and_nothing_is_kept(SecretPrompt prompt)
    {
        UnavailableSecretStore store = new();

        (await store.SetAsync(Key, new SecretText("a-value"), "label", prompt, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.NotSupportedOnThisPlatform);
        (await store.GetAsync(Key, prompt, TestContext.Current.CancellationToken)).ShouldBe(new SecretUnavailable(SecretStoreProblem.NotSupportedOnThisPlatform));
        (await store.DeleteAsync(Key, prompt, TestContext.Current.CancellationToken)).ShouldBe(SecretStoreProblem.NotSupportedOnThisPlatform);
    }
}
