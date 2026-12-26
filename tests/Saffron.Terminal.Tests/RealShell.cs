using System.Text;
using Saffron.Contracts.Shells;
using Saffron.Core.Diagnostics;
using Saffron.Core.Shells;
using Saffron.Engine.Testing;
using Saffron.Platform.Linux.Files;
using Saffron.Platform.Linux.Shells;
using Saffron.Testing;

namespace Saffron.Terminal.Tests;

/// <summary>bash or fish without anyone's start-up files, in a home of the test's own, behind Saffron's terminal. Its prompt is <see cref="Prompt"/>.</summary>
internal sealed class RealShell : IAsyncDisposable
{
    public const string Prompt = "READY> ";

    private readonly TestFolder _home = new();
    private readonly IShellProcess _process;
    private readonly TerminalHarness _harness;

    /// <param name="shell">Which.</param>
    /// <param name="prompt">Its prompt, as the shell's own language has it between single quotes (bash) or as arguments (fish); <see cref="Prompt"/> without one.</param>
    /// <param name="waits">The prompt is drawn only once <see cref="Gate"/> was written to: a program the prompt runs reads it.</param>
    public RealShell(string shell, bool waits = false, string? prompt = null)
    {
        string before = string.Empty;
        if (waits)
        {
            NamedPipe.Make(Gate);
            before = shell == "fish" ? $"test -p {Gate}; and cat {Gate}; and rm -f {Gate}; " : $"$(test -p {Gate} && cat {Gate} && rm -f {Gate})";
        }

        ShellEnvironment environment = ShellEnvironment.From(Encoding.UTF8.GetBytes(
            $"HOME={_home.Path}\0PATH=/usr/bin:/bin\0LANG=C.UTF-8\0PS1={before}{prompt ?? Prompt}\0EDITOR=true\0VISUAL=true\0XDG_CONFIG_HOME={_home.Path}\0XDG_DATA_HOME={_home.Path}\0XDG_CACHE_HOME={_home.Path}\0"));
        string[] arguments = shell == "fish" ? ["--no-config", "-C", $"function fish_prompt; {before}echo -en {prompt ?? $"'{Prompt}'"}; end"] : ["--norc", "--noprofile"];
        ShellStartResult started = new LinuxShellHost(environment, TimeProvider.System).Start(new ShellStart("/usr/bin/" + shell, Folder, Id(Folder), new ShellSize(80, 24)), arguments);
        _process = started.Process ?? throw new InvalidOperationException($"No shell: {started.Refusal}");
        _harness = new TerminalHarness(_process);
    }

    public string Gate => _home.File("gate");

    public string Folder => _home.Path;

    public ShellTerminal Terminal => _harness.Terminal;

    public bool HasRun => File.Exists(_home.File("ran"));

    /// <summary>As Core asks it.</summary>
    public static FolderId Id(string folder) =>
        new StatxFileIdentityReader().Read(folder) is FileIdentity found ? new FolderId(found.Device, found.Inode) : throw new InvalidOperationException("No such folder.");

    public string Script(string name, string content)
    {
        string path = _home.File(name);
        File.WriteAllText(path, content);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    public Task<ShellFrame> Until(string text, CancellationToken token) => _harness.ScreenUntil(text, token);

    public Task<ShellFrame> Until(Predicate<ShellFrame> isMet, CancellationToken token) => _harness.FrameUntil(isMet, token);

    /// <summary>Types it, and the Return.</summary>
    public void Enter(string line)
    {
        if (line.Length > 0)
        {
            Terminal.SendText(line);
        }

        Terminal.SendKey(ShellKey.Of(ShellKeyName.Enter));
    }

    /// <summary>A shell that was just started, or one that comes back from a command.</summary>
    public async Task<ShellPlaceOutcome> Place(string? text, CancellationToken token) =>
        (await Terminal.PlaceAsync(new ShellPlacing(text, Id(Folder), TimeSpan.FromSeconds(60)), token)).Outcome;

    /// <summary>The cells its prompt leaves in the row, as a new shell is asked.</summary>
    public async Task<ShellPlaced> Measure(CancellationToken token) => await Terminal.PlaceAsync(new ShellPlacing(null, Id(Folder), TimeSpan.FromSeconds(60)), token);

    /// <summary>Now or not at all.</summary>
    public async Task<ShellPlaceOutcome> PlaceNow(string? text, CancellationToken token) =>
        (await Terminal.PlaceAsync(new ShellPlacing(text, Id(Folder), null), token)).Outcome;

    public async ValueTask DisposeAsync()
    {
        await _process.EndAsync(TimeSpan.Zero);
        await _harness.DisposeAsync();
        _home.Dispose();
    }
}
