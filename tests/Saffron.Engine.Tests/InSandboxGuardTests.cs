using NSubstitute;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>
/// Feature 0023, AC-13: a test that starts Saffron's real git, run inside Saffron's own sandbox without [HostOnly], fails
/// with the reason, not with a timeout or an error that says nothing.
/// </summary>
public sealed class InSandboxGuardTests
{
    [Fact]
    public async Task An_engine_on_the_real_git_inside_the_sandbox_refuses_to_start_and_says_the_test_needs_host_only()
    {
        await using EngineFixture fixture = new() { RealGit = _ => null!, InSandbox = true };

        InvalidOperationException refused = await Should.ThrowAsync<InvalidOperationException>(fixture.StartAsync());

        refused.Message.ShouldBe(InSandbox.Message);
    }

    [Fact]
    public async Task An_engine_on_real_file_identities_inside_the_sandbox_refuses_to_start()
    {
        await using EngineFixture fixture = new() { RealFiles = Substitute.For<Saffron.Core.Diagnostics.IFileIdentityReader>(), InSandbox = true };

        await Should.ThrowAsync<InvalidOperationException>(fixture.StartAsync());
    }

    [Fact]
    public async Task An_engine_on_the_stand_ins_inside_the_sandbox_starts()
    {
        await using EngineFixture fixture = new() { InSandbox = true };

        await fixture.StartAsync();

        fixture.Engine.ShouldNotBeNull();
    }
}
