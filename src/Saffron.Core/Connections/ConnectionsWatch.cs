namespace Saffron.Core.Connections;

/// <summary>
/// Watches the file in Saffron's folder and, from the home folder, the folder itself: a watch stays with the folder it was put on, so one
/// that is moved away and made again, as a tool that puts settings in place does, is watched anew.
/// </summary>
internal sealed class ConnectionsWatch : IDisposable
{
    private readonly Lock _gate = new();
    private readonly string _folder;
    private readonly Action _changed;
    private FileSystemWatcher? _around;
    private FileSystemWatcher? _inside;
    private bool _disposed;

    /// <summary>It said that it failed once: whether it still sees all isn't known.</summary>
    private volatile bool _isLost;

    private ConnectionsWatch(string folder, Action changed)
    {
        _folder = folder;
        _changed = changed;
    }

    /// <summary>Null when neither the folder nor the one it is in can be watched.</summary>
    public static ConnectionsWatch? Begin(string folder, Action changed)
    {
        ConnectionsWatch watch = new(folder, changed);
        lock (watch._gate)
        {
            watch._around = watch.On(Path.GetDirectoryName(folder)!, Path.GetFileName(folder), NotifyFilters.DirectoryName);
            watch._inside = watch.OnTheFile();
            return watch._around is null && watch._inside is null ? null : watch;
        }
    }

    /// <summary>Every change of the file is told: the folder is watched if it is there, and so is its coming and going.</summary>
    public bool IsWhole
    {
        get
        {
            lock (_gate)
            {
                return !_isLost && _around is not null && (_inside is not null || !Directory.Exists(_folder));
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _around?.Dispose();
            _inside?.Dispose();
        }
    }

    private FileSystemWatcher? OnTheFile() => On(_folder, ConnectionsFile.FileName, NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size);

    private FileSystemWatcher? On(string folder, string name, NotifyFilters what)
    {
        FileSystemWatcher? watcher = null;
        bool isStarting = true;
        bool hasFailed = false;
        try
        {
            if (!Directory.Exists(folder))
            {
                return null;
            }

            watcher = new FileSystemWatcher(folder, name) { NotifyFilter = what };
            Action told = what == NotifyFilters.DirectoryName ? FolderChanged : _changed;
            watcher.Changed += (_, _) => told();
            watcher.Created += (_, _) => told();
            watcher.Deleted += (_, _) => told();
            watcher.Renamed += (_, _) => told();

            // Some changes were lost, and this may be one of them. A folder that can't be watched at all is told here too, before the next line ends:
            // to try again at once would fail in the same way, without end.
            watcher.Error += (_, _) =>
            {
                if (isStarting)
                {
                    hasFailed = true;
                    return;
                }

                _isLost = true;
                _changed();
            };
            watcher.EnableRaisingEvents = true;
            isStarting = false;
            if (hasFailed)
            {
                watcher.Dispose();
                return null;
            }

            return watcher;
        }
        catch (Exception failure) when (failure is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // The user's limit on watches is used up, or the folder has just gone.
            watcher?.Dispose();
            return null;
        }
    }

    /// <summary>Watches the folder that is there now, then tells: a change to its file from here on is seen.</summary>
    private void FolderChanged()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _inside?.Dispose();
            _inside = OnTheFile();
        }

        _changed();
    }
}
