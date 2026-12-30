using System.Text;
using System.Text.RegularExpressions;
using Saffron.Core.Commands;
using Saffron.Core.Permissions;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Sandbox.Tests;

/// <summary>
/// Feature 0055: short texts put together at random, each read by Saffron and then by real bash. A git in one the guard calls plain has the folder and the
/// environment it would have alone, and one the folder check lets through ends in the folder it began in.
/// <para>
/// Nothing here can do harm, whatever bash makes of it. A text is made of <see cref="Pieces"/> alone, which name no program but git, no path and no number; none can
/// define a function, so nothing calls itself; and only a text that Saffron's reader lets through is run. It runs in Saffron's own sandbox, without the network, in
/// a new folder that holds one empty folder, where the only program on the path is a stand-in for git that says where it was started. The limits are a net, not a wait.
/// </para>
/// </summary>
[HostOnly(HostNeed.BwrapAndNetwork)]
public sealed partial class ReadersBesideBashTests : IDisposable
{
    private const string Change = "cd x";

    private const string Git = "git status";

    private const string Home = "HOME=z";

    /// <summary>What starts a new command.</summary>
    private static readonly string[] Lines = [";", "\n"];

    /// <summary>Longer pieces, each of which opens or closes what holds the marks after it.</summary>
    private static readonly string[] Openers = [" ", "${ ", "${x-", "case a in a)", "esac", "<<a"];

    private static readonly string[] Pieces = [Change, Git, "a", Home, "'", "\"", "$", "(", ")", "{", "}", "<", ">", "&", "-", "#", "\\", "`", ";", "\n", .. Openers];

    /// <summary>Forms infosec found by reading, too long to be drawn. Each of them ends in the folder its <c>cd</c> names.</summary>
    private static readonly string[] Found =
    [
        "ls \"${x#\"'\"}\"; cd x # '",
        "ls ${x- # }; cd x",
        "ls ${x-<<E}\ncd x\nE}",
        "ls `cat <<E\nE`; cd x; ls\nE\ncase x in x) ;; esac",
        "ls $(cat <<E\nE); cd x; ls\nE\ncase x in x) ;; esac",
        "ls \"$(case x in x) echo \"'\" ;; esac)\"; cd x # '",
        "echo $[1<<E]\ncd x\nE]",
        "a[1<<E]=1\ncd x\nE]=1",
        "a=([1<<E]=1\n); cd x; (\nE]=1\n)",
        "ls $\\\n{x- # }; cd x",
    ];

    private const int MostPieces = 14;

    private const int Seed = 54;

    private const int AllMarks = 3;

    /// <summary>How many texts drawn at random are run for each reader, and how many texts in one start of the sandbox.</summary>
    private const int Texts = 2000;

    private const int InOneRun = 500;

    /// <summary>For the stand-in's own words: no text here can close or write to it.</summary>
    private const string Stream = "7";

    /// <summary>Says the folder and the environment it was started with, on one line, but for what differs at each start.</summary>
    private const string StandIn = "#!/bin/bash\nfolder=$PWD\nunset OLDPWD SHLVL\nexport -n PWD\nseen=$(export -p)\nprintf 'GIT %s %s\\n' \"$folder\" \"${seen//$'\\n'/ }\" >&" + Stream + "\n";

    /// <summary>
    /// Runs each text of the file <c>$1</c>, in a folder of its own under <c>$2</c>, and says on a line each git that isn't as the first one was and each text that ends in
    /// another folder. The first text is <see cref="Git"/> alone.
    /// </summary>
    private const string Driver = """
        ulimit -u 256; ulimit -t 50
        n=0; gits=0; first=
        while IFS= read -r -d '' text; do
          folder=$2/$n
          said=$(cd "$folder" && exec 7>&1 >/dev/null 2>&1 </dev/null && PATH=$2/programs HOME=/home/none /bin/bash -c 'trap '\''wait; printf "END %s\n" "$PWD" >&7'\'' EXIT; eval "$1"' - "$text")
          ended=
          while IFS= read -r line; do
            line=${line//"$folder"/HERE}
            case $line in
              GIT*) gits=$((gits + 1)); [ -n "$first" ] || first=$line; [ "$line" = "$first" ] || echo "git $n" ;;
              END*) ended=1; [ "$line" = "END HERE" ] || echo "folder $n" ;;
            esac
          done <<<"$said"
          [ -n "$ended" ] || echo "noend $n"
          n=$((n + 1))
        done < "$1"
        echo "ran $n $gits"
        """;

    private readonly SandboxRig _rig = new();

    public void Dispose() => _rig.Dispose();

    [GeneratedRegex(@"\((?:\s|\\\n)*\)")]
    private static partial Regex MayDefineFunction();

    /// <summary>A change that an expansion makes the name of, holds, or leaves to be the name when it is empty: the folder check doesn't follow what a name may expand to (R-075).</summary>
    [GeneratedRegex(@"\$\{x-\s*(\}cd x|cd x\s*\})|\$[a-z]+ +cd x")]
    private static partial Regex HidesTheChange();

    /// <summary>
    /// The texts, each once, that <paramref name="letsThrough"/>, of one shape: a change for bash to see with marks before it, and last <paramref name="end"/>. Every one with up to
    /// <see cref="AllMarks"/> marks, or fewer with <see cref="Openers"/> among them, and nothing else, then <see cref="Texts"/> with pieces drawn at random before and after the change.
    /// </summary>
    private static List<string> Made(string[] changes, string[] end, Func<string, bool> letsThrough)
    {
        string[] marks = [.. Pieces.Except([Change, Git, Home, "a", .. Openers])];
        IEnumerable<string> every = [.. UpTo(AllMarks, marks), .. UpTo(AllMarks - 1, [.. marks, .. Openers])];

        HashSet<string> seen = new(StringComparer.Ordinal);
        List<string> made = [];
        foreach (string text in every.SelectMany(some => changes.Select(change => some + change + string.Concat(end.Length == 0 ? end : [Lines[0], .. end]))))
        {
            Take(text);
        }

        Random random = new(Seed);
        for (int all = made.Count + Texts; made.Count < all;)
        {
            string[] pieces = [.. Drawn(1, 7), changes[random.Next(changes.Length)], .. Drawn(0, MostPieces - 8 - (3 * end.Length)), .. end.Length == 0 ? end : [Lines[random.Next(Lines.Length)], .. end], .. Drawn(0, end.Length)];
            pieces.Length.ShouldBeLessThanOrEqualTo(MostPieces);
            Take(string.Concat(pieces));
        }

        return made;

        void Take(string text)
        {
            if (!MayDefineFunction().IsMatch(text) && seen.Add(text) && letsThrough(text))
            {
                made.Add(text);
            }
        }

        static IEnumerable<string> UpTo(int count, string[] marks) =>
            count == 0 ? [""] : UpTo(count - 1, marks).SelectMany(text => marks.Select(mark => mark + text)).Append("");

        string[] Drawn(int least, int most) => [.. Enumerable.Range(0, random.Next(least, most + 1)).Select(_ => Pieces[random.Next(Pieces.Length)])];
    }

    /// <summary>The texts that bash read as <paramref name="kind"/> says, of <paramref name="texts"/>; each run also holds a text that must be one, or it says nothing.</summary>
    private async Task<List<string>> DifferingAsync(string kind, IReadOnlyList<string> texts)
    {
        string programs = Path.Combine(_rig.Work, "programs");
        _ = Directory.CreateDirectory(programs);
        string git = Path.Combine(programs, "git");
        await File.WriteAllTextAsync(git, StandIn, TestContext.Current.CancellationToken);
        File.SetUnixFileMode(git, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string driver = Path.Combine(_rig.Work, "driver.sh");
        await File.WriteAllTextAsync(driver, Driver, TestContext.Current.CancellationToken);

        TestContext.Current.SendDiagnosticMessage("{0} texts", texts.Count);
        List<string> differing = [];
        foreach (string[] some in texts.Chunk(InOneRun))
        {
            string run = Path.Combine(_rig.Work, "run" + Guid.NewGuid().ToString("N")[..8]);
            string[] all = [Git, .. some, Change + ";" + Git];
            for (int index = 0; index < all.Length; index++)
            {
                _ = Directory.CreateDirectory(Path.Combine(run, index.ToString(System.Globalization.CultureInfo.InvariantCulture), "x"));
            }

            Directory.Move(programs, Path.Combine(run, "programs"));
            programs = Path.Combine(run, "programs");
            string file = Path.Combine(_rig.Work, "texts");
            await File.WriteAllTextAsync(file, string.Concat(all.Select(text => text + "\0")), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), TestContext.Current.CancellationToken);

            CommandResult result = await _rig.ShAsync($"/bin/bash {driver} {file} {run}");

            string[] lines = result.Kept.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            result.Kept.ShouldNotContain("noend");
            lines[^1].ShouldStartWith($"ran {all.Length} ", customMessage: result.Kept);
            List<string> found = [.. lines.Where(line => line.StartsWith(kind + " ", StringComparison.Ordinal)).Select(line => all[int.Parse(line[(kind.Length + 1)..], System.Globalization.CultureInfo.InvariantCulture)])];
            found[^1].ShouldBe(all[^1]);
            differing.AddRange(found.SkipLast(1));
        }

        return differing;
    }

    [Fact]
    public async Task Real_bash_runs_the_change_in_each_form_that_was_found()
    {
        List<string> differing = await DifferingAsync("folder", Found);

        differing.ShouldBe(Found);
        Found.ShouldAllBe(text => FolderCheck.Leaves(text.Replace(Change, "cd /", StringComparison.Ordinal), "/w", "/w"));
    }

    [Fact]
    public async Task A_git_the_guard_calls_plain_has_the_folder_and_environment_it_would_have_alone()
    {
        // A cd the guard sees and may allow is none of these.
        GitSurroundings noChange = new(static changes => changes.Count == 0, PinsSettings: true);
        List<string> texts = Made(
            [Change, Home],
            [Git],
            text => GitGuard.Read(text, noChange).Verdict == GitGuardVerdict.Plain);

        List<string> differing = await DifferingAsync("git", texts);

        differing.ShouldBeEmpty();
    }

    /// <summary>The folder check is asked about the text with a <c>cd</c> out of the folder in place of one into it, so what is run stays harmless.</summary>
    [Fact]
    public async Task A_text_the_folder_check_lets_through_ends_in_the_folder_it_began_in()
    {
        List<string> texts = Made(
            [Change],
            [],
            text => !HidesTheChange().IsMatch(text) && !FolderCheck.Leaves(text.Replace(Change, "cd /", StringComparison.Ordinal), "/w", "/w"));

        List<string> differing = await DifferingAsync("folder", texts);

        differing.ShouldBeEmpty();
    }
}
