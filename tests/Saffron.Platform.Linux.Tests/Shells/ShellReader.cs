using System.Text;
using Saffron.Core.Diagnostics;
using Saffron.Core.Shells;
using Saffron.Platform.Linux.Processes;
using Saffron.Platform.Linux.Shells;

namespace Saffron.Platform.Linux.Tests.Shells;

/// <summary>Reads a shell a test started, on a thread of its own as a terminal does, and ends all of it with the test.</summary>
internal sealed class ShellReader : IDisposable
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(60);

    private readonly Lock _gate = new();
    private readonly StringBuilder _printed = new();
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<(string Text, int From, TaskCompletionSource<string> Seen)> _waits = [];
    private readonly LinuxShellProcess _process;
    private readonly Thread _thread;
    private volatile bool _isClosing;
    private int _read;

    public ShellReader(ShellStartResult result)
    {
        _process = (LinuxShellProcess)(result.Process ?? throw new InvalidOperationException($"No shell: {result.Refusal}"));
        _thread = new Thread(Run) { IsBackground = true };
        _thread.Start();
    }

    public LinuxShellProcess Process => _process;

    public bool IsDisposed { get; private set; }

    public int Pid => _process.Pid;

    public Task Ended => _ended.Task.WaitAsync(Guard);

    public static ShellEnvironment Environment(string home) => ShellEnvironment.From(Encoding.UTF8.GetBytes($"HOME={home}\0PATH=/usr/bin:/bin\0LANG=C.UTF-8\0PS1=$ \0"));

    public static FolderId IdOf(string folder) => ShellNative.FolderAt(folder) ?? throw new InvalidOperationException("No such folder.");

    /// <summary>What was printed from where the last one ended, once <paramref name="text"/> is in it.</summary>
    public async Task<string> Until(string text)
    {
        TaskCompletionSource<string> seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _waits.Add((text, _read, seen));
            Check();
        }

        try
        {
            return await seen.Task.WaitAsync(Guard);
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException($"'{text}' never came after: {_printed}");
        }
    }

    public void Type(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (_process.Write(bytes) != bytes.Length)
        {
            throw new InvalidOperationException("The terminal had no room.");
        }
    }

    public IReadOnlyList<int> SessionPids() => [.. ProcFsProcessInspector.LivingInSession(Pid).Select(facts => facts.Pid)];

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        _isClosing = true;
        _process.Wake();
        _thread.Join();
        _process.Dispose();
    }

    private void Run()
    {
        byte[] bytes = new byte[32 * 1024];
        Decoder decoder = Encoding.UTF8.GetDecoder();
        char[] text = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        while (!_isClosing)
        {
            // Looked at first, so that what it printed before it ended is read after.
            bool hasEnded = _process.ReadExit() is not null;
            int read;
            while ((read = _process.Read(bytes)) > 0)
            {
                lock (_gate)
                {
                    _printed.Append(text, 0, decoder.GetChars(bytes, 0, read, text, 0));
                    Check();
                }
            }

            if (hasEnded)
            {
                _ended.TrySetResult();
            }

            _process.Wait(wantsRoom: false, watches: !hasEnded, read < 0 ? TimeSpan.FromMilliseconds(250) : null);
        }
    }

    private void Check()
    {
        string printed = _printed.ToString();
        foreach ((string text, int from, TaskCompletionSource<string> seen) in _waits)
        {
            int at = printed.IndexOf(text, from, StringComparison.Ordinal);
            if (at >= 0 && seen.TrySetResult(printed[from..(at + text.Length)]))
            {
                _read = at + text.Length;
            }
        }
    }
}
