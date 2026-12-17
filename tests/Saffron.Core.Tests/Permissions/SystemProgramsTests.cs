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

    private static SystemPrograms With(params string[] present) => new(() => [Toolchain], path => present.Contains(path));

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
}
