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

    /// <summary>Feature 0055 (infosec, L-2): bash ends a word, a quote or a text elsewhere than it looks, so a <c>cd</c> could go unseen.</summary>
    [Theory]
    [InlineData(">&-cd /; ls")]
    [InlineData(">& -cd /; ls")]
    [InlineData("<&-cd /; ls")]
    [InlineData("<& \\\n-cd /; ls")]
    [InlineData(">\\\n&-cd /; ls")]
    [InlineData("cat <\\\n<E\n'\nE\ncd /\necho a # '")]
    [InlineData("ls \"$(echo ${x%)}\"'\" ) \"; cd / # '\nls")]
    [InlineData("ls $(echo ${x%)} ' ) '; cd / # '\nls")]
    [InlineData("ls \"$(echo $[1)]\"'\" ) \"; cd / # '\nls")]
    [InlineData("ls \"$$(\" ; cd / # \")\"\nls")]
    [InlineData("echo $'\\''; cd /; echo $'\\''")]
    [InlineData("cat <<E\nE\\\n\ncd /\ncat <<E\nE")]
    [InlineData("cat <<E\na\\\nE\ncat <<'X'\nE\ncd /\ncat <<'X'\nX")]
    [InlineData("cat <<EOF\nE\\\nO\\\nF\ncd /\ncat <<EOF\nEOF")]
    [InlineData("cat <<-EOF\n\tE\\\n\tOF\ncd /\ncat <<EOF\nEOF")]
    [InlineData("cat <<$(a)\n$(a)\ncd /\n(a\nls)")]
    [InlineData("cat <<`a`\n`a`\ncd /\n(a\nls)")]
    [InlineData("cat <<E; echo \"\nE\ncd /\n\"\nE\nls")]
    [InlineData("cat <<E; echo $(ls\n)\ncd /\nE\n")]
    [InlineData("echo $(cat <<E)\ncd /\nE\nls")]
    [InlineData("$''cd /")]
    [InlineData("$\"\"cd /")]
    [InlineData("$'cd' /")]
    [InlineData("`#`cd /")]
    [InlineData("ls `ls # a`; cd /")]
    [InlineData("ls `echo '`; cd / # '`")]
    [InlineData("ls \"`echo \"`; cd / # \"`\"")]
    [InlineData("echo \"`cd /; ls`\"")]
    [InlineData("echo `cd src`; cd ..")]
    [InlineData("echo `ls")]
    [InlineData("echo `)`")]
    [InlineData("(echo `)`; cd /)")]
    [InlineData("x=${ cd /; pwd; }; ls")]
    [InlineData("echo ${| cd /; }; ls")]
    [InlineData("echo ${\ncd /; }; ls")]
    [InlineData("echo ${ cd /; }; ls")]
    [InlineData("echo ${\tcd /; }; ls")]
    [InlineData("echo \"${ cd /; }\"; ls")]
    [InlineData("echo ${(cd /); }; ls")]
    [InlineData("echo $(ls)#; cd /; ls")]
    [InlineData("echo `ls`#; cd /; ls")]
    [InlineData("echo \"$(ls)\"#; cd /; ls")]
    [InlineData("echo \"`ls`\"#; cd /; ls")]
    [InlineData("cat <(ls)#; cd /; ls")]
    [InlineData("a=(b)#; cd /; ls")]
    [InlineData("echo $(ls)\\\n#; cd /; ls")]
    [InlineData("echo $((1))#; cd /; ls")]
    [InlineData("echo ''#; cd /; ls")]
    [InlineData("ls \"${x#\"'\"}\"; cd / # '")]
    [InlineData("ls ${x- # }; cd /")]
    [InlineData("ls ${x-<<E}\ncd /\nE}")]
    [InlineData("ls `cat <<E\nE`; cd /; ls\nE\ncase x in x) ;; esac")]
    [InlineData("ls $(cat <<E\nE); cd /; ls\nE\ncase x in x) ;; esac")]
    [InlineData("ls \"$(case x in x) echo \"'\" ;; esac)\"; cd / # '")]
    [InlineData("echo $[1<<E]\ncd /\nE]")]
    [InlineData("a[1<<E]=1\ncd /\nE]=1")]
    [InlineData("a=([1<<E]=1\n); cd /; (\nE]=1\n)")]
    [InlineData("ls $\\\n{x- # }; cd /")]
    [InlineData("ls `cat <<EO\nE\\\nO`; cd /; ls\nEO\ncase x in x) ;; esac")]
    [InlineData("ls \"$(if ls; then case x in x) echo \"'\" ;; esac; fi)\"; cd / # '")]
    [InlineData("cat <<E; ls ${x-\n}\ncd /\nE")]
    [InlineData("ls \"${x:-$(cd /)}\"")]
    [InlineData("ls ${x:-$(cd ..)}")]
    [InlineData("a[1 ]=1; ls")]
    [InlineData("a=($(b=(c); ls) [1<<E]=1\n); cd /; (\nE]=1\n)")]
    public void A_text_that_bash_may_end_elsewhere_is_refused(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeTrue();

    /// <summary>The ordinary commands that look like those.</summary>
    [Theory]
    [InlineData("ls >&-; ls 2>&- >&2")]
    [InlineData("grep $'\\t' a.txt; IFS=$'\\n'; echo $'a\\\\'")]
    [InlineData("name=$(basename \"${file%.cs}\"); echo \"$name\"")]
    [InlineData("echo \"/tmp/a.$$\" $$; echo $((1 + 2))")]
    [InlineData("echo \"$(git rev-parse \"${1:-HEAD}\")\"")]
    [InlineData("name=$(basename \"${branch//\\//-}\"); (ls \"${1:-${2:-src}}\")")]
    [InlineData("cat <<E > run.sh\ndotnet build \\\n  --no-restore\nE\nls")]
    [InlineData("cat <<'E'\nE\\\n\nE\nls")]
    [InlineData("echo \"$(cat <<'E'\nit's (a) text\nE\n)\"; ls")]
    [InlineData("(cat <<E\ntext\nE\n); ls")]
    [InlineData("a=`dirname \"$0\"`; echo \"`date '+%d (%a)'`\" `echo \\`ls\\``; ls")]
    [InlineData("echo \"a$\" $\"b\"; ls `cd src && ls`")]
    [InlineData("echo \"${branch//\\//-}\" ${x:-a}")]
    [InlineData("echo \"${x:-$(pwd)}\" ${1:-$(git rev-parse HEAD)}")]
    [InlineData("echo \"$(basename \"${x:-$(pwd)}\")\"")]
    [InlineData("a[0]=1; a[$i]=2; echo ${a[0]} \"${a[@]}\" ${#a[@]}")]
    [InlineData("files=(a.txt \"b c\" [d]*); ls \"${files[@]}\"")]
    [InlineData("a=([0]=x [1]=y); ls file[0-9].txt [a-c]*")]
    [InlineData("if [ -f \"${x}\" ] && [ \"$(ls | wc -l)\" -gt 1 ]; then ls; fi")]
    [InlineData("[[ $x =~ ^[a-z]+$ ]] && ls; x=$([ -f a ] && echo b)")]
    [InlineData("echo \"${x:-no value} (${y#a/}) it's\"")]
    [InlineData("echo ${x:=a} ${x:1:2} ${x^^} ${!x} ${x/a/b} ${x##*/}")]
    [InlineData("echo ${x:-${y:-z}}/a \"${PWD}/b\"")]
    [InlineData("case $x in a) ls ;; *) echo no ;; esac; ls")]
    [InlineData("echo $(grep case a.txt | head -1); (ls case)")]
    [InlineData("cat <<E\nEnd ${x} it's $(a)\nE\nls")]
    [InlineData("git log --format=\"$(cat <<'E'\n%h ${x\nE\n)\"; ls")]
    [InlineData("cat <<<\"$x\" >> a.txt 2>&1; ls &>> b.txt")]
    [InlineData("(ls)# it's a comment; cd /")]
    [InlineData("echo $(ls) # it's a comment; cd /")]
    [InlineData("echo \"$(ls)\" # it's a comment; cd /")]
    public void What_ends_where_it_looks_is_not_refused(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeFalse();

    /// <summary>However long a run of redirections is, no more of it is looked at than the longest operator needs.</summary>
    [Theory]
    [InlineData("<<<", 3)]
    [InlineData(">>&|a", 4)]
    [InlineData("<<<<<", 5)]
    public void A_run_of_redirections_is_looked_at_only_so_far(string run, int looks)
    {
        FolderCheck.RedirectionRun(run, 0).ShouldBe(looks);
        FolderCheck.RedirectionRun(new string('<', 10_000), 0).ShouldBe(5);
        FolderCheck.Leaves(new string('<', 10_000) + "a", Working, Working).ShouldBeTrue();
    }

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

    /// <summary>The review of c90393f, m1: forms that got round the check.</summary>
    [Theory]
    [InlineData("cd >/dev/null /")]
    [InlineData("cd 2>/dev/null /etc")]
    [InlineData("cd ..>/dev/null")]
    [InlineData("cd &>/dev/null /etc")]
    [InlineData("cd >>log /etc")]
    [InlineData("cd 2>&1 /etc")]
    [InlineData("cd </dev/null /etc")]
    [InlineData("cd {..,}")]
    [InlineData("cd {/etc,}")]
    [InlineData("c\\\nd /etc")]
    [InlineData("cd \\\n/etc")]
    [InlineData("builtin cd /")]
    [InlineData("command cd /")]
    [InlineData("exec cd /")]
    [InlineData("command -p cd /")]
    [InlineData("builtin pushd /etc")]
    [InlineData("CDPATH=/ cd etc")]
    [InlineData("export CDPATH=/; cd etc")]
    [InlineData("eval \"cd ..\"")]
    [InlineData("eval ls")]
    [InlineData("command eval ls")]
    [InlineData("sh -c 'cd /; ls'")]
    [InlineData("bash -c 'cd ..'")]
    [InlineData("/bin/dash -c \"cd /etc\"")]
    [InlineData("bash -lc 'cd /'")]
    [InlineData("sh -c \"$X\"")]
    public void A_cd_hidden_behind_a_redirection_a_brace_a_continued_line_or_another_shell_is_refused(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeTrue();

    /// <summary>The review of c90393f, m2: commands that stay in the folder and were refused.</summary>
    [Theory]
    [InlineData("grep -r \"\\.\\./\" .")]
    [InlineData("cat > docs/notes.md <<'EOF'\nSee [the ADR](../decisions/0001.md).\nEOF\nls")]
    [InlineData("cat <<EOF > docs/notes.md\n[up](../../x.md) and cd /\nEOF")]
    [InlineData("cat <<-EOF\n\tcd ..\n\tEOF\nls")]
    [InlineData("sh -c 'ls src'")]
    [InlineData("bash -c 'cd src && ls'")]
    [InlineData("ls >/dev/null 2>&1")]
    [InlineData("cd src 2>/dev/null")]
    [InlineData("command -v dotnet")]
    [InlineData("echo \"a\\nb\"")]
    public void A_command_that_stays_in_the_folder_is_not_refused_for_a_quoted_escape_a_heredoc_or_a_redirection(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeFalse();

    [Fact]
    public void A_heredoc_ends_at_its_word_and_what_follows_is_checked()
    {
        FolderCheck.Leaves("cat <<EOF\n../x\nEOF\ncd ..", Working, Working).ShouldBeTrue();
    }

    /// <summary>
    /// The re-check of 476eff0 (reviewer n1, infosec N-2): text the check cannot finish reading is refused, and arithmetic
    /// <c>&lt;&lt;</c> is not a heredoc, so nothing after it is skipped as a body.
    /// </summary>
    [Theory]
    [InlineData("echo $((1<<2))\ncd ..")]
    [InlineData("echo $(( 2 << 1 ))\ncd ..")]
    [InlineData("(( x = 1 << 3 ))\ncd ..")]
    [InlineData("echo \"$((1<<2))\"\ncd ..")]
    [InlineData("cat <<\"E O\"\nx\nE O\ncd ..")]
    [InlineData("cat <<\"E O\"\nx\nE O\ncd /\nE")]
    [InlineData("cat <<EOF\ncd ..\nls")]
    [InlineData("cat <<EOF")]
    [InlineData("echo 'open")]
    [InlineData("echo \"open")]
    [InlineData("(ls")]
    [InlineData("echo $(ls")]
    [InlineData("(( x = 1")]
    [InlineData("echo $(( 1 + $(cd ..) ))")]
    public void Text_the_check_cannot_finish_reading_or_arithmetic_taken_for_a_heredoc_is_refused(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeTrue();

    [Theory]
    [InlineData("echo $((1<<2))\nls")]
    [InlineData("(( x = 1 << 3 )) && ls")]
    [InlineData("((ls); ls)")]
    [InlineData("cat <<\"E O\"\ncd ..\nE O\nls")]
    [InlineData("cat <<E\\O\ncd ..\nEO\nls")]
    public void Arithmetic_and_a_quoted_heredoc_word_that_stay_in_the_folder_are_not_refused(string command) =>
        FolderCheck.Leaves(command, Working, Working).ShouldBeFalse();
}
