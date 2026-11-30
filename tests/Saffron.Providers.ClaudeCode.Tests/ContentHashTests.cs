using Saffron.Core.Providers;
using Shouldly;
using Xunit;

namespace Saffron.Providers.ClaudeCode.Tests;

/// <summary>R-024 (feature 0003, D-14; AC-10): the pinned binary's content hash, taken at resolve and checked at start.</summary>
public sealed class ContentHashTests : IDisposable
{
    private readonly AdapterFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Resolving_records_the_content_hash()
    {
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");

        RuntimeResolution resolution = await _fixture.Provider.ResolveRuntimeAsync(Token);

        resolution.Pin!.Sha256.ShouldBe(AdapterFixture.CliSha256);
    }

    [Fact]
    public async Task A_target_that_cannot_be_read_whole_is_refused()
    {
        _fixture.Hashes.Remove(AdapterFixture.Executable);
        _fixture.Launcher.Enqueue("2.1.332 (Claude Code)");

        RuntimeResolution resolution = await _fixture.Provider.ResolveRuntimeAsync(Token);

        (resolution.Pin, resolution.RefusedCode).ShouldBe((null, "refused_unreadable"));
    }

    /// <summary>D-14: a pin stored before 2b has no hash and shows Changed until the user checks again.</summary>
    [Fact]
    public void A_pin_without_a_hash_is_changed()
    {
        _fixture.Provider.CheckRuntime(_fixture.Pin() with { Sha256 = null }).ShouldBe("runtime_changed");
        _fixture.Provider.CheckRuntime(_fixture.Pin()).ShouldBeNull();
    }

    /// <summary>A rewrite that keeps every identity field (size, times) is still caught at start, by the content.</summary>
    [Fact]
    public void At_start_a_rewritten_target_with_the_same_identity_is_changed()
    {
        IProvider provider = _fixture.Provider;
        provider.VerifyRuntime(_fixture.Pin()).ShouldBeNull();

        _fixture.Hashes[AdapterFixture.Executable] = new string('a', 64);

        provider.CheckRuntime(_fixture.Pin()).ShouldBeNull();
        provider.VerifyRuntime(_fixture.Pin()).ShouldBe("runtime_changed");
    }
}
