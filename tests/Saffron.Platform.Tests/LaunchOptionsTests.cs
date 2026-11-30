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
    public void Accepts_a_fixture_with_nowhere_to_write_so_the_head_can_be_run_by_hand_on_the_fakes()
    {
        LaunchOptions.Parse(["--fidelity-fixture", "Main"], out string? error).ShouldBe(new LaunchOptions(FidelityFixture: "Main"));
        error.ShouldBeNull();
    }

    [Fact]
    public void The_usage_line_shows_the_fixture_as_an_option_of_its_own()
    {
        LaunchOptions.Usage.ShouldBe("usage: saffron [--theme dark|light|flexoki-dark] [--fidelity-fixture <frame>] [--fidelity-out <directory>]");
    }
}
