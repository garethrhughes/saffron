using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Core.Shells;
using Saffron.Engine.Testing;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests.Shells;

/// <summary>The user's shells over fakes: threads that are only folders, a host that starts nothing, and terminals that keep what they are told.</summary>
internal sealed class ShellWorld : IShellThreads, IDisposable
{
    private readonly TempFolder _temp = new();

    public ShellWorld()
    {
        Host.Account = new ShellAccount(_temp.Folder("home"), "/bin/bash");
        Shells = new UserShells(new ShellParts(Host, Terminals, Files, folder => IsBusy(folder), Time)) { Threads = this };
    }

    public static readonly ThreadId One = new("one");
    public static readonly ThreadId Two = new("two");
    public static readonly ShellSize Size = new(80, 24);

    public FakeShellHost Host { get; } = new();

    public FakeShellTerminals Terminals { get; } = new();

    public FakeFileIdentityReader Files { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public UserShells Shells { get; }

    public HashSet<ThreadId> Gone { get; } = [];

    public Func<string, bool> IsBusy { get; set; } = _ => false;

    public RanCommand? Ran { get; set; } = new("npm test", string.Empty);

    public List<ThreadId> Closed { get; } = [];

    public string Home => Host.Account!.Home;

    public string FolderOf(ThreadId thread) => _temp.Folder(thread.Value);

    public void Dispose() => _temp.Dispose();

    bool IShellThreads.Exists(ThreadId thread) => !Gone.Contains(thread);

    ShellPlace IShellThreads.FindPlace(ThreadId thread, string? below) => ShellFolders.Look(FolderOf(thread), recorded: null, below, _ => false, Files);

    Task<RanCommand?> IShellThreads.ReadRanCommandAsync(ThreadId thread, long callSeq, CancellationToken cancellationToken) => Task.FromResult(Ran);

    string IShellThreads.Shown(string folder) => "shown:" + Path.GetFileName(folder);

    void IShellThreads.ShellsClosed(ThreadId thread) => Closed.Add(thread);

    public Task<ShellOpenResult> TryOpenAsync(ThreadId thread, ShellFolderAnswer? answer = null) =>
        Shells.OpenAsync(new ShellOpenRequest(thread, Size, answer), TestContext.Current.CancellationToken);

    public async Task<ShellId> OpenAsync(ThreadId thread) => (await TryOpenAsync(thread)).ShouldBeOfType<ShellOpened>().Shell;

    public async Task<ShellRefusal> RefusedAsync(ThreadId thread, ShellFolderAnswer? answer = null) => (await TryOpenAsync(thread, answer)).ShouldBeOfType<ShellRefused>().Reason;

    public Task<ShellCloseResult> CloseAsync(ShellId shell, bool endPrograms = false) => Shells.CloseAsync(shell, endPrograms, TestContext.Current.CancellationToken);

    public async Task<ShellTabs> TabsAsync(ThreadId thread) => await Shells.ObserveAsync(thread, TestContext.Current.CancellationToken).FirstAsync(TestContext.Current.CancellationToken);

    public Task<RunAgainResult> RunAgainAsync(ShellId? shown = null, string? text = null, ShellFolderAnswer? folder = null) =>
        Shells.RunAgainAsync(new RunAgainRequest(One, 5, shown, Size, text, folder), TestContext.Current.CancellationToken);
}
