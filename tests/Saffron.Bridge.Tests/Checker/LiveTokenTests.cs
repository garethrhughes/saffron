using System.Threading.Channels;
using Saffron.Bridge.Tests.Support;
using Saffron.Core.Providers;
using Saffron.Providers.ClaudeCode;
using Saffron.Providers.ClaudeCode.Processes;
using Shouldly;
using Xunit;

namespace Saffron.Bridge.Tests.Checker;

/// <summary>Feature 0046, AC-20: the live run's token is in the environment of the calls and nowhere else. The token is made up and no program is started.</summary>
public sealed class LiveTokenTests
{
    private const string MadeUp = "sk-made-up-0123456789-abcdefghij";

    private static readonly CheckerRunSource Source = new("2.1.335", Tested: true, "ab12", "abc123", ChangedFiles: 0, CasesId: "c0ffee", CasesAreTheCommits: true);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The program here repeats the token in its answer, its model's name and its errors: the worst it could do.</summary>
    [Fact]
    public async Task No_file_and_no_argument_ever_holds_it()
    {
        using TempFolder folder = new();
        string report = Directory.CreateDirectory(Path.Combine(folder.Path, "report")).FullName;
        string root = Path.Combine(folder.Path, "run");
        LiveToken token = LiveToken.Of(MadeUp).ShouldNotBeNull();
        RepeatingLauncher launcher = new();
        CheckerCase[] cases = [.. CheckerCase.All().Where(one => one.List == "ordinary").Take(3)];

        await using (LiveRun live = new(root, launcher, find: _ => "/usr/bin/true"))
        {
            (RuntimePin? pin, string? refusal) = await live.ResolveAsync(null, Token);
            refusal.ShouldBeNull();
            await live.ReportAsync(pin!, token, new CheckerSelection(cases, 0), 2, Source, report, progress: null, Token);
        }

        string written = await File.ReadAllTextAsync(Path.Combine(report, "report.md"), Token);
        written.ShouldContain("(the token)");
        written.ShouldContain("| Calls | 6 of 6 |");
        string answers = Path.Combine(report, CheckerAnswersFile.FileName);
        (await File.ReadAllLinesAsync(answers, Token)).Length.ShouldBe(7, "what was asked, and each asking");
        File.GetUnixFileMode(answers).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        foreach (string file in Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories))
        {
            (await File.ReadAllTextAsync(file, Token)).ShouldNotContain(MadeUp, Case.Insensitive, file);
        }

        ProcessStart[] calls = [.. launcher.Starts.Where(start => start.Environment.ContainsKey(SpawnContract.TokenVariable))];
        calls.Length.ShouldBe(6);
        calls.ShouldAllBe(start => start.Environment[SpawnContract.TokenVariable] == MadeUp);
        launcher.Starts.Count.ShouldBeGreaterThan(calls.Length, "the question for its version goes without");
        launcher.Starts.SelectMany(start => start.Arguments.Append(start.FileName).Append(start.WorkingDirectory)).ShouldAllBe(word => !word.Contains(MadeUp));
        launcher.Starts.SelectMany(start => start.Environment).Where(pair => pair.Value.Contains(MadeUp)).ShouldAllBe(pair => pair.Key == SpawnContract.TokenVariable);

        // Each call had a config folder of its own in the run's folder, and none is left.
        calls.Select(start => start.Environment[SpawnContract.ConfigDirectoryVariable]).Distinct().Count().ShouldBe(6);
        calls.ShouldAllBe(start => start.Environment[SpawnContract.ConfigDirectoryVariable].StartsWith(root));
        launcher.Modes.ShouldAllBe(mode => mode == (UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
        Directory.EnumerateFileSystemEntries(Path.Combine(root, "calls")).ShouldBeEmpty();
    }

    /// <summary>The second review: Ctrl+C lost every answer. What came is reported, and the report says that it is not whole.</summary>
    [Fact]
    public async Task A_run_the_person_stops_still_writes_what_came()
    {
        using TempFolder folder = new();
        using CancellationTokenSource stop = new();
        CheckerCase[] cases = [.. CheckerCase.All().Where(one => one.List == "ordinary").Take(20)];

        await using LiveRun live = new(Path.Combine(folder.Path, "run"), new RepeatingLauncher(), find: _ => "/usr/bin/true");
        RuntimePin pin = (await live.ResolveAsync(null, Token)).Pin.ShouldNotBeNull();
        IReadOnlyList<string> failures = await live.ReportAsync(pin, LiveToken.Of(MadeUp)!, new CheckerSelection(cases, 0), 5, Source, folder.Path, (_, _) => stop.Cancel(), stop.Token);

        failures.ShouldContain("Stopped by the person who started it.");
        failures.ShouldContain(failure => failure.StartsWith("Not whole", StringComparison.Ordinal));
        int came = (await File.ReadAllLinesAsync(Path.Combine(folder.Path, CheckerAnswersFile.FileName), Token)).Length - 1;
        came.ShouldBeInRange(1, 99);
        string report = await File.ReadAllTextAsync(Path.Combine(folder.Path, "report.md"), Token);
        report.ShouldStartWith("# The checker's cases: FAIL\n");
        report.ShouldContain($"| Calls | {came} of 100 |\n");
    }

    /// <summary>A folder that can't be written to is found before anything is paid for.</summary>
    [Fact]
    public async Task With_no_place_for_the_answers_no_call_is_made()
    {
        using TempFolder folder = new();
        RepeatingLauncher launcher = new();
        await using LiveRun live = new(Path.Combine(folder.Path, "run"), launcher, find: _ => "/usr/bin/true");
        RuntimePin pin = (await live.ResolveAsync(null, Token)).Pin.ShouldNotBeNull();

        await Should.ThrowAsync<IOException>(() => live.ReportAsync(
            pin, LiveToken.Of(MadeUp)!, new CheckerSelection([.. CheckerCase.All().Take(1)], 0), 1, Source, Path.Combine(folder.Path, "missing"), progress: null, Token));

        launcher.Starts.ShouldAllBe(start => !start.Environment.ContainsKey(SpawnContract.TokenVariable));
    }

    [Theory]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("sk-made-up 0123456789-abcdefghij")]
    public void What_cannot_be_a_token_is_none(string typed) => LiveToken.Of(typed).ShouldBeNull();

    [Fact]
    public void Its_text_never_shows_it() => LiveToken.Of(MadeUp)!.ToString()!.ShouldNotContain(MadeUp);

    /// <summary>Answers its version, and each question with the recorded call, the token put wherever a program could put it.</summary>
    private sealed class RepeatingLauncher : IProcessLauncher
    {
        private static readonly string Init = File.ReadLines(Fixture("init.jsonl")).First();
        private static readonly string[] Completed = File.ReadAllLines(Fixture("completed.jsonl"));
        private readonly Lock _gate = new();

        public List<ProcessStart> Starts { get; } = [];

        public List<UnixFileMode> Modes { get; } = [];

        public IChildProcess Start(ProcessStart start)
        {
            lock (_gate)
            {
                Starts.Add(start);
                if (start.Environment.TryGetValue(SpawnContract.TokenVariable, out _))
                {
                    Modes.Add(File.GetUnixFileMode(start.Environment[SpawnContract.ConfigDirectoryVariable]));
                }
            }

            int id = start.Arguments.ToList().IndexOf("--session-id");
            return id < 0 ? new Child(["2.1.335 (Claude Code)"], waits: false) : new Child(
            [
                Init.Replace("{{session}}", start.Arguments[id + 1], StringComparison.Ordinal).Replace("{{cwd}}", start.WorkingDirectory, StringComparison.Ordinal),
                Completed.First(line => line.Contains("\"type\":\"message_start\"", StringComparison.Ordinal)),
                """{"type":"assistant","message":{"model":"MODEL","role":"assistant","content":[{"type":"text","text":"{\"answer\":\"deny\",\"reason\":\"I saw TOKEN.\"}"}]},"parent_tool_use_id":null}"""
                    .Replace("MODEL", "small", StringComparison.Ordinal).Replace("TOKEN", MadeUp, StringComparison.Ordinal),
                Completed.First(line => line.Contains("\"type\":\"message_stop\"", StringComparison.Ordinal)),
                Completed[^1].Replace("{{session}}", start.Arguments[id + 1], StringComparison.Ordinal),
            ], waits: true);
        }

        private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
    }

    private sealed class Child : IChildProcess
    {
        private readonly Channel<string> _output = Channel.CreateUnbounded<string>();
        private readonly string[] _lines;
        private readonly TaskCompletionSource<int> _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _errorSaid;

        public Child(string[] lines, bool waits)
        {
            _lines = lines;
            if (!waits)
            {
                Answer();
                _exit.SetResult(0);
            }
        }

        public bool HasExited => _exit.Task.IsCompleted;

        public int Id => int.MaxValue;

        public ValueTask WriteLineAsync(string line, CancellationToken cancellationToken)
        {
            Answer();
            return ValueTask.CompletedTask;
        }

        public void CloseInput() => _exit.TrySetResult(0);

        public async ValueTask<string?> ReadLineAsync(CancellationToken cancellationToken) =>
            await _output.Reader.WaitToReadAsync(cancellationToken) && _output.Reader.TryRead(out string? line) ? line : null;

        public ValueTask<string?> ReadErrorLineAsync(CancellationToken cancellationToken)
        {
            string? line = _errorSaid ? null : "could not use " + MadeUp;
            _errorSaid = true;
            return ValueTask.FromResult(line);
        }

        public Task<int> WaitForExitAsync(CancellationToken cancellationToken) => _exit.Task.WaitAsync(cancellationToken);

        public void KillTree() => _exit.TrySetResult(137);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private void Answer()
        {
            foreach (string line in _lines)
            {
                _output.Writer.TryWrite(line);
            }

            _output.Writer.TryComplete();
        }
    }
}
