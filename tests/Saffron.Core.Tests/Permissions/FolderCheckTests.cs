using Saffron.Core.Permissions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Permissions;

/// <summary>
/// Feature 0022, AC-9 and AC-12: a command that leaves the thread's working folder by its text is refused before it is
/// asked about or run. A pure, lexical check: <c>cd</c> and <c>pushd</c> targets resolved from the folder the command
/// starts in, the targets that cannot be known from the text, and any word whose <c>..</c> climbs above the folder.
/// </summary>
public sealed class FolderCheckTests
{
    private const string Working = "/w/proj";
    private const string Spaced = "/w/my proj";

    [Theory]
    [InlineData("cd ../../../../")]
    [InlineData("cd ..")]
    [InlineData("cd ../other")]
    [InlineData("cd /etc")]
    [InlineData("cd /w")]
    [InlineData("cd /w/project-other")]
    [InlineData("pushd ..")]
    [InlineData("ls && cd ..")]
    [InlineData("ls; cd ..")]
    [InlineData("false || cd ..")]
    [InlineData("echo hi | cd ..")]
    [InlineData("(cd ..)")]
    [InlineData("ls\ncd ..")]
    [InlineData("x=$(cd ..; pwd)")]
    [InlineData("echo \"$(cd .. && pwd)\"")]
    [InlineData("echo `cd ..`")]
    [InlineData("cd src && cd ../..")]
    [InlineData("if cd ..; then ls; fi")]
    [InlineData("FOO=1 cd ..")]
    [InlineData("cd -P ..")]
    [InlineData("cd -- ..")]
    public void A_cd_or_pushd_out_of_the_working_folder_is_refused(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeTrue();

    [Theory]
    [InlineData("cd")]
    [InlineData("cd ~")]
    [InlineData("cd ~/src")]
    [InlineData("cd ~gareth")]
    [InlineData("cd -")]
    [InlineData("popd")]
    [InlineData("pushd")]
    [InlineData("pushd +1")]
    [InlineData("cd $HOME")]
    [InlineData("cd \"$OLDPWD\"")]
    [InlineData("cd `dirname x`")]
    [InlineData("cd $(git rev-parse --show-toplevel)")]
    [InlineData("cd sr*")]
    [InlineData("cd sr?")]
    [InlineData("cd [s]rc")]
    [InlineData("ls && cd")]
    public void A_cd_whose_target_is_home_the_last_folder_or_unknown_is_refused(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeTrue();

    [Theory]
    [InlineData("cat ../secret")]
    [InlineData("cat '../secret'")]
    [InlineData("cat \"../secret\"")]
    [InlineData("ls src/../..")]
    [InlineData("cp a ../../b")]
    [InlineData("../bin/tool")]
    [InlineData("dotnet build --output=../out")]
    [InlineData("cat ../proj/file")]
    public void A_word_whose_dot_dot_climbs_above_the_working_folder_is_refused(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeTrue();

    [Theory]
    [InlineData("cd src")]
    [InlineData("cd ./src/lib")]
    [InlineData("cd src && cd ..")]
    [InlineData("cd /w/proj/src")]
    [InlineData("cd /w/proj")]
    [InlineData("cd \"src\"")]
    [InlineData("cd 'src dir'")]
    [InlineData("pushd src")]
    [InlineData("ls src/..")]
    [InlineData("cat src/../README.md")]
    [InlineData("ls /usr/include")]
    [InlineData("/bin/ls -la")]
    [InlineData("cat /etc/hostname")]
    [InlineData("echo '..'x")]
    [InlineData("echo a..b")]
    [InlineData("git log --oneline main..HEAD")]
    [InlineData("echo 'cd ..'")]
    [InlineData("# cd ..")]
    [InlineData("dotnet test")]
    [InlineData("")]
    public void A_command_that_stays_in_the_working_folder_is_allowed(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeFalse();

    [Theory]
    [InlineData("cd ..", false)]
    [InlineData("cd ../x", false)]
    [InlineData("cat ../README.md", false)]
    [InlineData("cd ../..", true)]
    [InlineData("ls ../../..", true)]
    public void Dot_dot_is_resolved_from_the_folder_the_command_starts_in(string command, bool refused) =>
        FolderCheck.Leaves(command, Working, Working + "/src").ShouldBe(refused);

    [Fact]
    public void A_cd_in_a_subshell_does_not_move_the_folder_the_rest_of_the_command_starts_from()
    {
        // After the subshell the shell is back in the start folder, so the second cd leaves it.
        FolderCheck.Leaves("(cd src); cd ..", Working, Working).ShouldBeTrue();
        FolderCheck.Leaves("(cd src && cd ..); ls", Working, Working).ShouldBeFalse();
    }

    [Theory]
    [InlineData("cd \"/w/my proj/src\"", false)]
    [InlineData("cd '/w/my proj'", false)]
    [InlineData("cd /w/my\\ proj/src", false)]
    [InlineData("cd /w/my", true)]
    [InlineData("cd \"/w/my proj-2\"", true)]
    [InlineData("cd ..", true)]
    public void A_folder_name_with_spaces_is_compared_whole(string command, bool refused) =>
        FolderCheck.Leaves(command, Spaced, Spaced).ShouldBe(refused);

    [Fact]
    public void A_start_folder_outside_the_working_folder_is_taken_as_the_working_folder()
    {
        // AC-11: the command starts in the working folder whenever the remembered one is outside it.
        FolderCheck.Leaves("cd src", Working, "/tmp").ShouldBeFalse();
        FolderCheck.Leaves("cd ..", Working, "/tmp").ShouldBeTrue();
    }
}
