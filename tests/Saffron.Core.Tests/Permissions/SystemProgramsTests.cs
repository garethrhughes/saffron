using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0031, round 2 (infosec L-3): a reading program is covered only when the sandbox's PATH finds it in /usr/bin or
/// /bin: not in a listed toolchain folder (its own folder, <c>shims</c> or <c>bin</c>), which go ahead of the fixed path, nor
/// in /usr/local/bin, which goes ahead of /usr/bin.
/// </summary>
public sealed class SystemProgramsTests
{
    private const string Toolchain = "/home/u/.dotnet";

    private static readonly CommandPlatform Linux = new(["/usr/local/bin"], ["/usr/bin", "/bin"], [], "/bin/true");

    private static SystemPrograms With(params string[] present) => new(() => [Toolchain], Linux, path => present.Contains(path));

    [Fact]
    public void A_program_in_usr_bin_is_a_system_program()
    {
        With("/usr/bin/grep").Resolves("grep").ShouldBeTrue();
    }

    [Fact]
    public void A_program_in_bin_is_a_system_program()
    {
        With("/bin/cat").Resolves("cat").ShouldBeTrue();
    }

    [Theory]
    [InlineData("/home/u/.dotnet/grep")]
    [InlineData("/home/u/.dotnet/shims/grep")]
    [InlineData("/home/u/.dotnet/bin/grep")]
    [InlineData("/usr/local/bin/grep")]
    public void A_program_found_first_anywhere_else_is_not(string shadow)
    {
        With(shadow, "/usr/bin/grep").Resolves("grep").ShouldBeFalse();
    }

    [Fact]
    public void A_program_found_nowhere_is_not()
    {
        With().Resolves("grep").ShouldBeFalse();
    }

    [Fact]
    public void A_name_with_a_path_is_not()
    {
        With("/usr/bin/grep").Resolves("../grep").ShouldBeFalse();
    }

    // --- feature 0054, AC-4: the folders are the sandbox's own

    [Theory]
    [InlineData(true, "/sys/a/grep")]
    [InlineData(true, "/sys/b/grep")]
    [InlineData(false, "/own/grep", "/sys/a/grep")]
    [InlineData(false, "/usr/bin/grep")]
    public void The_folders_are_those_the_sandboxs_search_path_is_made_of(bool found, params string[] present)
    {
        CommandPlatform platform = new(["/own"], ["/sys/a", "/sys/b"], [], "/sys/a/true");

        platform.SearchPath.ShouldBe("/own:/sys/a:/sys/b");
        new SystemPrograms(() => [], platform, path => present.Contains(path)).Resolves("grep").ShouldBe(found);
    }

    [Fact]
    public void With_no_sandbox_no_program_is_the_systems()
    {
        new SystemPrograms(() => [], platform: null, _ => true).Resolves("grep").ShouldBeFalse();
        new SystemPrograms(() => [], platform: null, _ => true).Holds("/usr/bin/grep", "grep").ShouldBeFalse();
    }

    [Theory]
    [InlineData("/usr/bin/git", true)]
    [InlineData("/bin/git", true)]
    [InlineData("/usr/local/bin/git", false)]
    [InlineData("/usr/bin/sub/git", false)]
    [InlineData("/usr/bin/git2", false)]
    [InlineData(null, false)]
    public void A_path_is_the_systems_only_in_one_of_its_folders_by_that_name(string? path, bool holds) => With().Holds(path, "git").ShouldBe(holds);
}
