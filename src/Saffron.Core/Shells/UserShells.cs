using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Saffron.Contracts.Shells;
using Saffron.Contracts.Threads;
using Saffron.Core.Diagnostics;

namespace Saffron.Core.Shells;

/// <summary>What <see cref="UserShells"/> is made of.</summary>
/// <param name="IsCommandAround">An agent's command runs in the folder, or in one inside or around it (AC-21). The path has its links resolved.</param>
internal sealed record ShellParts(IShellHost Host, IShellTerminals? Terminals, IFileIdentityReader Files, Func<string, bool> IsCommandAround, TimeProvider Time);

/// <summary>
/// The user's own shells (feature 0045): their tabs, limits and lifetime. What each shows is its <see cref="IShellTerminal"/>'s; the processes are <see cref="IShellHost"/>'s.
/// Everything here is in memory, and nothing of it is logged or stored, or given to an agent (AC-8, AC-19).
/// </summary>
internal sealed partial class UserShells(ShellParts parts) : IUserShells, IShellScreens
{
    /// <summary>How long a hung-up program has to end by itself before it is killed (AC-5).</summary>
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long the end of a thread, or of Saffron, waits for a shell that is starting: a folder on a network mount that is gone answers never. One that comes later still is ended then.
    /// </summary>
    internal static readonly TimeSpan StartPatience = TimeSpan.FromSeconds(5);

    /// <summary>What a cell and a line of scrollback take in the engine, for sharing <see cref="ShellLimits.ScrollbackBytes"/>.</summary>
    private const long BytesInCell = 24;
    private const long BytesInLine = 200;

    private readonly Lock _gate = new();
    private readonly Dictionary<ShellId, Shell> _shells = [];
    private readonly Dictionary<ThreadId, ThreadShells> _threads = [];
    private ShellColours? _colours;
    private long _lastShell;

    /// <summary>Goes up as a shell gets its tab or loses it, or has another width.</summary>
    private long _shareChanges;
    private bool _isStopped;

    /// <summary>Set once, before the engine starts.</summary>
    public IShellThreads? Threads { private get; set; }

    public bool IsSupported => parts.Host.IsSupported && parts.Terminals is not null;

    private IShellThreads ThreadsOf => Threads ?? throw new InvalidOperationException("The shells have no threads yet.");

    public IAsyncEnumerable<ShellTabs> ObserveAsync(ThreadId thread, CancellationToken cancellationToken)
    {
        Channel<ShellTabs> channel = Channel.CreateBounded<ShellTabs>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
        lock (_gate)
        {
            if (Of(thread) is not { } shells)
            {
                return AsyncEnumerable.Empty<ShellTabs>();
            }

            shells.Observers.Add(channel);
            channel.Writer.TryWrite(shells.Tabs());
            return ReadAsync(shells, channel, cancellationToken);
        }
    }

    private async IAsyncEnumerable<ShellTabs> ReadAsync(ThreadShells shells, Channel<ShellTabs> channel, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            await foreach (ShellTabs tabs in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return tabs;
            }
        }
        finally
        {
            lock (_gate)
            {
                shells.Observers.Remove(channel);
            }
        }
    }

    public async Task<ShellOpenResult> OpenAsync(ShellOpenRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ShellOpenResult result = await Task.Run(() => Open(request, below: null, offersHome: true), cancellationToken).ConfigureAwait(false);
        if (result is ShellOpened { Shell: var begun } && cancellationToken.IsCancellationRequested)
        {
            await CloseAsync(begun, endPrograms: true, CancellationToken.None).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
        }

        return result;
    }

    /// <summary>Opens a shell in the thread's folder, or in one below it. Blocks while the system starts it.</summary>
    private ShellOpenResult Open(ShellOpenRequest request, string? below, bool offersHome)
    {
        ForgetWhatIsOver(request.Thread);
        if (Reserve(request.Thread, out ThreadShells? shells) is { } full)
        {
            return new ShellRefused(full);
        }

        // From here on the thread's end, and Saffron's, wait for this start and then end what it started.
        Shell? started = null;
        try
        {
            if (parts.Host.ReadAccount() is not { Shell.Length: > 0 } account)
            {
                return new ShellRefused(ShellRefusal.NoShellInAccount);
            }

            ShellPlace place = ThreadsOf.FindPlace(request.Thread, below);
            ShellFolderChoice? choice = TakeAnswer(shells!, place, request.Folder);
            bool isHome = offersHome && choice == ShellFolderChoice.Home;
            if (isHome)
            {
                place = HomeOf(account);
            }

            if (place.Refusal is ShellRefusal gone)
            {
                return new ShellRefused(gone);
            }

            if (place.Finding is ShellFolderFinding finding && choice != ShellFolderChoice.Here)
            {
                return new ShellFolderAsks(new ShellFolderQuestion(Ask(shells!, place), finding, ThreadsOf.Shown(place.Folder), offersHome));
            }

            ShellSize size = Within(request.Size);
            ShellStartResult start = parts.Host.Start(new ShellStart(account.Shell, place.Folder, place.Id, size));
            if (start.Process is not { } process)
            {
                ShellRefusal why = start.Refusal ?? ShellRefusal.StartFailed;
                return new ShellRefused(isHome && why is ShellRefusal.FolderGone or ShellRefusal.FolderChanged ? ShellRefusal.HomeGone : why);
            }

            started = Begin(shells!, process, place.Folder, size, isHome);
            return new ShellOpened(started.Id);
        }
        finally
        {
            Release(shells!, started);
        }
    }

    /// <summary>Takes a place for a shell that is about to start, or says why there is none.</summary>
    private ShellRefusal? Reserve(ThreadId thread, out ThreadShells? shells)
    {
        lock (_gate)
        {
            shells = null;
            if (!IsSupported)
            {
                return ShellRefusal.NotSupported;
            }

            if (_isStopped)
            {
                return ShellRefusal.SaffronClosing;
            }

            shells = Of(thread);
            if (shells is null)
            {
                return ShellRefusal.ThreadNotFound;
            }

            if (shells.IsEnding || shells.IsHeld)
            {
                return ShellRefusal.ThreadEnding;
            }

            if (shells.Count >= ShellLimits.MostInThread)
            {
                return ShellRefusal.TooManyInThread;
            }

            if (_threads.Values.Sum(each => each.Count) >= ShellLimits.MostInAll)
            {
                return ShellRefusal.TooManyInAll;
            }

            shells.Starting++;
            return null;
        }
    }

    /// <summary>The start is over: its shell has its tab, or there is none.</summary>
    private void Release(ThreadShells shells, Shell? started)
    {
        TaskCompletionSource? settled = null;
        ShellColours? colours;
        bool isNone;
        bool isTooLate;
        lock (_gate)
        {
            shells.Starting--;
            isTooLate = shells.IsGivenUp;
            colours = _colours;
            if (started is not null)
            {
                _shells.Add(started.Id, started);
                _shareChanges++;
                shells.Open.Add(started);
                shells.Publish();
            }

            if (shells.Starting == 0)
            {
                settled = shells.Settled;
                shells.Settled = null;
            }

            isNone = IsNoneLeft(shells);
        }

        if (started is not null)
        {
            // What happened before it had its tab.
            if (colours is not null)
            {
                started.Terminal.UseColours(colours);
            }

            Look(started);
            ShareScrollback();
        }

        settled?.TrySetResult();
        if (isTooLate && started is not null)
        {
            _ = EndAsync(started);
        }

        if (isNone)
        {
            // While it was starting it counted as a shell, and a removal may have waited for it.
            ThreadsOf.ShellsClosed(shells.Thread);
        }
    }

    /// <summary>The thread has no shell, and could have one: neither it nor Saffron is ending. Under the lock.</summary>
    private bool IsNoneLeft(ThreadShells shells) => shells is { Count: 0, IsEnding: false } && !_isStopped;

    private Shell Begin(ThreadShells shells, IShellProcess process, string folder, ShellSize size, bool isHome)
    {
        int number;
        ShellId id;
        lock (_gate)
        {
            number = ++shells.LastNumber;
            id = new ShellId(++_lastShell);
        }

        // The callback may come before the terminal is known here: the shell is looked at once it has its tab.
        Shell? made = null;
        IShellTerminal terminal = parts.Terminals!.Start(process, new ShellTerminalStart(size, ShellLimits.ScrollbackLines, Colours: null, () =>
        {
            if (Volatile.Read(ref made) is { } shell)
            {
                Look(shell);
            }
        }));
        ShellTab tab = new(id, number, ThreadsOf.Shown(folder)) { InHomeFolder = isHome };
        Shell begun = new(shells, process, terminal, FolderPaths.Resolved(folder) ?? folder, tab);
        Volatile.Write(ref made, begun);
        return begun;
    }

    /// <summary>The answer to the question asked last in the thread, once; "here" only for the folder and the finding it was asked about.</summary>
    private ShellFolderChoice? TakeAnswer(ThreadShells shells, ShellPlace place, ShellFolderAnswer? answer)
    {
        lock (_gate)
        {
            if (answer is null || shells.Question is not { } asked || asked.Id != answer.Question)
            {
                return null;
            }

            shells.Question = null;
            return answer.Choice == ShellFolderChoice.Home || asked.Place == place ? answer.Choice : null;
        }
    }

    private string Ask(ThreadShells shells, ShellPlace place)
    {
        string id = Guid.NewGuid().ToString("N");
        lock (_gate)
        {
            shells.Question = (id, place);
        }

        return id;
    }

    private ShellPlace HomeOf(ShellAccount account)
    {
        // A home folder may be behind a link of the system's own, as /home is on some.
        string home = FolderPaths.Resolved(account.Home) ?? account.Home;
        return Path.IsPathRooted(home) && parts.Files.Read(home) is { IsDirectory: true, IsLink: false } found
            ? new ShellPlace(home, new FolderId(found.Device, found.Inode))
            : ShellPlace.Refused(ShellRefusal.HomeGone);
    }

    private static ShellSize Within(ShellSize size) =>
        new(Math.Clamp(size.Columns, ShellLimits.LeastColumns, ShellLimits.MostColumns), Math.Clamp(size.Rows, 1, ShellLimits.MostRows));

    public async Task<ShellCloseResult> CloseAsync(ShellId shell, bool endPrograms, CancellationToken cancellationToken)
    {
        if (Find(shell) is not { } closing)
        {
            return new ShellClosed(ShellPrograms.None);
        }

        if (!endPrograms)
        {
            ShellPrograms programs = Named(await Task.Run(closing.Process.ReadPrograms, cancellationToken).ConfigureAwait(false));
            if (programs.Any)
            {
                return new ShellCloseAsks(programs);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new ShellClosed(Named(await EndAsync(closing).ConfigureAwait(false)));
    }

    public async Task<ShellsRunning> ReadRunningAsync(ThreadId? thread, CancellationToken cancellationToken)
    {
        List<Shell> open;
        lock (_gate)
        {
            open = [.. _shells.Values.Where(shell => thread is null || shell.Of.Thread == thread)];
        }

        // An ended shell's session may still have something in it, which its tab's end ends.
        List<string> names = await Task.Run(() => open.SelectMany(shell => shell.Process.ReadPrograms()).ToList(), cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            return new ShellsRunning(open.Count(shell => shell.Tab.IsRunning), Named(names));
        }
    }

    /// <summary>
    /// Ends the thread's shells, before anything of the thread is removed, and lets no new one start (AC-5a). What it returns couldn't be ended: the thread's folder has to stay then.
    /// </summary>
    public async Task<ShellPrograms> EndThreadAsync(ThreadId thread)
    {
        lock (_gate)
        {
            if (Of(thread) is not { } shells)
            {
                return ShellPrograms.None;
            }

            shells.IsEnding = true;
        }

        return await EndAllAsync(thread).ConfigureAwait(false);
    }

    /// <summary>The thread wasn't deleted after all.</summary>
    public void AllowAgain(ThreadId thread)
    {
        lock (_gate)
        {
            if (_threads.TryGetValue(thread, out ThreadShells? shells))
            {
                (shells.IsEnding, shells.IsGivenUp) = (false, false);
            }
        }
    }

    /// <summary>The thread is gone, and its shells were ended.</summary>
    public void Forget(ThreadId thread)
    {
        lock (_gate)
        {
            if (_threads.Remove(thread, out ThreadShells? shells))
            {
                shells.Complete();
            }
        }
    }

    /// <summary>A shell of the thread's is open or starting.</summary>
    public bool HasShell(ThreadId thread)
    {
        lock (_gate)
        {
            return _threads.TryGetValue(thread, out ThreadShells? shells) && shells.Count > 0;
        }
    }

    /// <summary>
    /// For a removal of the worktree that nobody pressed for (AC-5a): null while the thread has a shell, or something runs on that couldn't be ended with one; else none can start until it is disposed.
    /// It only looks: nothing is ended again.
    /// </summary>
    public IDisposable? HoldForRemoval(ThreadId thread)
    {
        ForgetWhatIsOver(thread);
        lock (_gate)
        {
            if (Of(thread) is not { Count: 0, IsHeld: false, LeftBehind.Count: 0 } shells)
            {
                return null;
            }

            shells.IsHeld = true;
            return new Hold(this, shells);
        }
    }

    public async Task<ShellPrograms> CloseAllAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _isStopped = true;
        }

        return await EndAllAsync(thread: null).ConfigureAwait(false);
    }

    /// <summary>Saffron is quitting: ends every shell, and none starts any more.</summary>
    public async Task StopAsync()
    {
        await CloseAllAsync(CancellationToken.None).ConfigureAwait(false);
        lock (_gate)
        {
            foreach (ThreadShells shells in _threads.Values)
            {
                shells.Complete();
            }
        }
    }

    /// <summary>What runs in the sessions of tabs that closed. At the quit they were tried already, and nothing waits for the answer.</summary>
    private List<(ThreadShells Of, IShellProcess Process)> LeftBehind(ThreadId? thread)
    {
        lock (_gate)
        {
            return thread is ThreadId of && _threads.TryGetValue(of, out ThreadShells? shells) ? [.. shells.LeftBehind.Select(process => (shells, process))] : [];
        }
    }

    /// <summary>
    /// Keeps a closed tab's process for as long as something of its session runs on, and forgets it then. Never the terminal, whose text goes with the tab (AC-8).
    /// </summary>
    private void Settle(ThreadShells of, IShellProcess process, bool isOver)
    {
        lock (_gate)
        {
            of.LeftBehind.Remove(process);
            if (!isOver)
            {
                of.LeftBehind.Add(process);
            }
        }
    }

    /// <summary>Forgets what closed tabs left and has ended by now. Looked at when a shell of the thread opens or closes, or its worktree could go: nothing waits for it otherwise.</summary>
    private void ForgetWhatIsOver(ThreadId thread)
    {
        foreach ((ThreadShells of, IShellProcess process) in LeftBehind(thread))
        {
            if (process.ReadExit() is not null && process.ReadPrograms().Count == 0)
            {
                Settle(of, process, isOver: true);
            }
        }
    }

    private async Task<ShellPrograms> EndAllAsync(ThreadId? thread)
    {
        await SettleStartsAsync(thread).ConfigureAwait(false);
        List<Shell> open;
        bool isThreadsStarting;
        lock (_gate)
        {
            // Nobody knows whether it still comes, and works in the thread's folder for a moment. When Saffron goes, it goes too.
            isThreadsStarting = _threads.Values.Any(shells => shells.Thread == thread && shells.Starting > 0);
            open = [.. _shells.Values.Where(shell => thread is null || shell.Of.Thread == thread)];
        }

        // Those of tabs that closed before are tried again.
        IReadOnlyList<string>[] left = await Task.WhenAll([.. open.Select(EndAsync), .. LeftBehind(thread).Select(left => EndAgainAsync(left.Of, left.Process))]).ConfigureAwait(false);
        return Named(left.SelectMany(names => names).Concat(isThreadsStarting ? [string.Empty] : []));
    }

    /// <summary>Waits for the shells that are starting, but not for ever, nor twice for the same.</summary>
    private async Task SettleStartsAsync(ThreadId? thread)
    {
        List<Task> starting;
        lock (_gate)
        {
            starting = [.. Starting().Select(shells => (shells.Settled ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task)];
        }

        try
        {
            await Task.WhenAll(starting).WaitAsync(StartPatience, parts.Time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            lock (_gate)
            {
                Starting().ForEach(shells => shells.IsGivenUp = true);
            }
        }

        List<ThreadShells> Starting() => [.. _threads.Values.Where(shells => shells is { Starting: > 0, IsGivenUp: false } && (thread is null || shells.Thread == thread))];
    }

    /// <summary>Ends a shell's session, then its terminal, and takes its tab away. Returns what couldn't be ended.</summary>
    private Task<IReadOnlyList<string>> EndAsync(Shell shell)
    {
        lock (_gate)
        {
            return shell.Ending ??= Task.Run(() => EndNowAsync(shell));
        }
    }

    private async Task<IReadOnlyList<string>> EndNowAsync(Shell shell)
    {
        // The terminal goes on reading meanwhile, or a program that prints as it ends would wait for ever.
        IReadOnlyList<string> left = await EndSessionAsync(shell.Process).ConfigureAwait(false);
        try
        {
            await shell.Terminal.DisposeAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Its thread never came back: the tab goes all the same, and the folder stays this time.
        catch (Exception)
#pragma warning restore CA1031
        {
            left = left.Count > 0 ? left : [string.Empty];
        }

        ForgetWhatIsOver(shell.Of.Thread);
        bool isLast;
        lock (_gate)
        {
            ThreadShells shells = shell.Of;
            _shells.Remove(shell.Id);
            _shareChanges++;
            shells.Open.Remove(shell);
            Settle(shells, shell.Process, isOver: left.Count == 0);
            shells.Publish();
            isLast = IsNoneLeft(shells);
        }

        ShareScrollback();
        if (isLast)
        {
            ThreadsOf.ShellsClosed(shell.Of.Thread);
        }

        return left;
    }

    /// <summary>Tries once more to end what a closed tab left.</summary>
    private async Task<IReadOnlyList<string>> EndAgainAsync(ThreadShells of, IShellProcess process)
    {
        IReadOnlyList<string> left = await EndSessionAsync(process).ConfigureAwait(false);
        Settle(of, process, isOver: left.Count == 0);
        return left;
    }

    private static async Task<IReadOnlyList<string>> EndSessionAsync(IShellProcess process)
    {
        try
        {
            return await process.EndAsync(Grace).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whatever went wrong, something may still run: what waits for this keeps the folder and tells the user.
        catch (Exception)
#pragma warning restore CA1031
        {
            return [string.Empty];
        }
    }

    /// <summary>Whether an agent's command runs around a shell's folder may have changed.</summary>
    public void LookAtFolders()
    {
        List<Shell> open;
        lock (_gate)
        {
            open = [.. _shells.Values];
        }

        open.ForEach(Look);
    }

    /// <summary>Puts what is true of the shell now in its tab.</summary>
    private void Look(Shell shell)
    {
        bool hasFailed = false;
        lock (_gate)
        {
            if (!_shells.ContainsKey(shell.Id))
            {
                return;
            }

            ShellTab before = shell.Tab;
            ShellEnd? end = before.End;
            if (end is null && shell.Terminal.HowEnded is ShellExit how)
            {
                end = new ShellEnd(how.Kind, how.Code, parts.Time.GetUtcNow());
                hasFailed = how.Kind == ShellEndKind.TerminalFailed;
            }

            shell.Tab = before with { End = end, ScrollbackCut = shell.Terminal.IsScrollbackCut, AgentWorking = parts.IsCommandAround(shell.Place) };
            if (shell.Tab != before)
            {
                shell.Of.Publish();
            }
        }

        if (hasFailed)
        {
            // Nobody reads it any more: its programs would wait for ever. Its tab stays, and says so.
            _ = Task.Run(() => shell.Process.EndAsync(Grace));
        }
    }

    /// <summary>Gives each shell its part of <see cref="ShellLimits.ScrollbackBytes"/> (AC-8), by the width it has now.</summary>
    private void ShareScrollback()
    {
        while (true)
        {
            List<Shell> open;
            long of;
            lock (_gate)
            {
                open = [.. _shells.Values];
                of = _shareChanges;
            }

            foreach (Shell shell in open)
            {
                shell.Terminal.LimitScrollback(LinesFor(open.Count, shell.Terminal.Columns));
            }

            lock (_gate)
            {
                // Another change may have been told first, and this one's older shares after it.
                if (of == _shareChanges)
                {
                    return;
                }
            }
        }
    }

    internal static int LinesFor(int shells, int columns) =>
        (int)Math.Min(ShellLimits.ScrollbackLines, ShellLimits.ScrollbackBytes / shells / ((columns * BytesInCell) + BytesInLine));

    /// <summary>Names as Saffron shows them: cleaned, each once, and the rest counted. One without a name counts too.</summary>
    private static ShellPrograms Named(IEnumerable<string> names)
    {
        string[] all = [.. names];
        string[] distinct = [.. all.Where(name => name.Length > 0).Select(ShellText.ProgramName).Distinct(StringComparer.Ordinal)];
        string[] named = [.. distinct.Take(ShellPrograms.MostNamed)];
        return new ShellPrograms(named, distinct.Length - named.Length + all.Count(name => name.Length == 0));
    }

    private Shell? Find(ShellId shell)
    {
        lock (_gate)
        {
            return _shells.GetValueOrDefault(shell);
        }
    }

    /// <summary>The thread's shells, made when it is first asked for; null for no such thread. Under the lock.</summary>
    private ThreadShells? Of(ThreadId thread)
    {
        if (!_threads.TryGetValue(thread, out ThreadShells? shells) && ThreadsOf.Exists(thread))
        {
            _threads.Add(thread, shells = new ThreadShells(thread));
        }

        return shells;
    }

    /// <summary>A thread's shells; everything in it is under the lock.</summary>
    private sealed class ThreadShells(ThreadId thread)
    {
        public ThreadId Thread { get; } = thread;

        public List<Shell> Open { get; } = [];

        /// <summary>The processes of closed tabs whose sessions something ran on in, that couldn't be ended or may be there.</summary>
        public List<IShellProcess> LeftBehind { get; } = [];

        public int Starting { get; set; }

        public int LastNumber { get; set; }

        /// <summary>The thread is being deleted.</summary>
        public bool IsEnding { get; set; }

        /// <summary>Its end no longer waits for what is still starting.</summary>
        public bool IsGivenUp { get; set; }

        /// <summary>Its worktree is being removed after its merge.</summary>
        public bool IsHeld { get; set; }

        public (string Id, ShellPlace Place)? Question { get; set; }

        /// <summary>What was asked last about a command's text (AC-16).</summary>
        public TextQuestion? Text { get; set; }

        /// <summary>Set by who waits for <see cref="Starting"/> to come to none.</summary>
        public TaskCompletionSource? Settled { get; set; }

        public List<Channel<ShellTabs>> Observers { get; } = [];

        public int Count => Open.Count + Starting;

        public ShellTabs Tabs() => new(Thread, [.. Open.OrderBy(shell => shell.Tab.Number).Select(shell => shell.Tab)], EverOpened: LastNumber > 0);

        public void Publish()
        {
            ShellTabs tabs = Tabs();
            Observers.ForEach(observer => observer.Writer.TryWrite(tabs));
        }

        public void Complete() => Observers.ForEach(observer => observer.Writer.TryComplete());
    }

    /// <param name="Place">The folder it was started in, its links resolved.</param>
    private sealed class Shell(ThreadShells of, IShellProcess process, IShellTerminal terminal, string place, ShellTab tab)
    {
        public ShellId Id { get; } = tab.Id;

        public ThreadShells Of { get; } = of;

        public IShellProcess Process { get; } = process;

        public IShellTerminal Terminal { get; } = terminal;

        public string Place { get; } = place;

        /// <summary>Under the lock.</summary>
        public ShellTab Tab { get; set; } = tab;

        public Task<IReadOnlyList<string>>? Ending { get; set; }
    }

    private sealed class Hold(UserShells shells, ThreadShells of) : IDisposable
    {
        public void Dispose()
        {
            lock (shells._gate)
            {
                of.IsHeld = false;
            }
        }
    }
}
