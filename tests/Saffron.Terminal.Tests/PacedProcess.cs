using Saffron.Contracts.Shells;
using Saffron.Core.Shells;

namespace Saffron.Terminal.Tests;

/// <summary>
/// A real shell whose prompt a test can call read and at rest, or not yet, for one key. The system says whether a shell sleeps only when it is asked, and sends nothing when it falls asleep, so a test can't wait
/// for it (ADR 0056): it says itself on which side of that moment the user presses. All else, and all that is printed, is the shell's own.
/// </summary>
internal sealed class PacedProcess(IShellProcess shell) : IShellProcess
{
    private volatile Pace _pace;

    private enum Pace { AsItIs, Rests, Reads }

    public ShellKind Kind => shell.Kind;

    public int ForegroundGroup => shell.ForegroundGroup;

    /// <summary>What is given in <paramref name="press"/> meets a shell that has read all it was sent and sleeps, or one that still reads.</summary>
    /// <param name="press">Ends once the terminal has taken the key.</param>
    public async Task While(bool rests, Func<Task> press)
    {
        _pace = rests ? Pace.Rests : Pace.Reads;
        try
        {
            await press();
        }
        finally
        {
            _pace = Pace.AsItIs;
        }
    }

    public ShellPromptFacts ReadPrompt()
    {
        ShellPromptFacts facts = shell.ReadPrompt();
        return _pace switch
        {
            Pace.Rests => facts with { HasUnreadInput = false, IsBusy = false },
            Pace.Reads => facts with { HasUnreadInput = true, IsBusy = true },
            _ => facts,
        };
    }

    public ShellSignals Wait(bool wantsRoom, bool watches, TimeSpan? limit) => shell.Wait(wantsRoom, watches, limit);

    public void Wake() => shell.Wake();

    public int Read(Span<byte> into) => shell.Read(into);

    public int Write(ReadOnlySpan<byte> bytes) => shell.Write(bytes);

    public void Resize(ShellSize size) => shell.Resize(size);

    public ShellExit? ReadExit() => shell.ReadExit();

    public IReadOnlyList<string> ReadPrograms() => shell.ReadPrograms();

    public Task<IReadOnlyList<string>> EndAsync(TimeSpan grace) => shell.EndAsync(grace);

    public void Dispose() => shell.Dispose();
}
