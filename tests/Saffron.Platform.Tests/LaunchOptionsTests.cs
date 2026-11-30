using Saffron.Platform.Startup;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Tests;

public sealed class LaunchOptionsTests
{
    [Fact]
    public void No_arguments_means_the_defaults()
    {
        LaunchOptions.Parse([], out string? error).ShouldBe(new LaunchOptions());
        error.ShouldBeNull();
    }

    [Fact]
    public void Reads_the_theme()
    {
        LaunchOptions.Parse(["--theme", "light"], out _)!.Theme.ShouldBe("light");
    }

    [Fact]
    public void Reads_the_fidelity_directory_and_fixture_in_either_order()
    {
        LaunchOptions? options = LaunchOptions.Parse(["--fidelity-fixture", "Main", "--fidelity-out", "/tmp/out"], out _);

        options.ShouldBe(new LaunchOptions(FidelityOutputDirectory: "/tmp/out", FidelityFixture: "Main"));
    }

    [Fact]
    public void Rejects_an_option_it_does_not_know()
    {
        LaunchOptions.Parse(["--verbose", "yes"], out string? error).ShouldBeNull();
        error.ShouldBe("Unknown option --verbose.");
    }

    [Fact]
    public void Rejects_an_option_with_no_value()
    {
        LaunchOptions.Parse(["--theme"], out string? error).ShouldBeNull();
        error.ShouldBe("--theme needs a value.");
    }

    [Fact]
    public void Rejects_a_fixture_without_somewhere_to_write()
    {
        LaunchOptions.Parse(["--fidelity-fixture", "Main"], out string? error).ShouldBeNull();
        error.ShouldBe("--fidelity-fixture needs --fidelity-out.");
    }
}
