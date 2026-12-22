using System.Text;
using Microsoft.Win32.SafeHandles;
using Saffron.Core.Commands;

namespace Saffron.Sandbox;

/// <summary>
/// ADR 0081: the git folders one command may not write (<see cref="GitFolderSearch"/>), and every folder between the working
/// folder and each, held open until bwrap has started. Each is opened step by step from the working folder, no step through a
/// link, and bwrap mounts what is held (<c>--ro-bind-fd</c>, <c>--bind-fd</c>), so a folder swapped for a link meanwhile is never
/// followed: bwrap mounts the folder Saffron looked at, or ends. The folders above are bound onto themselves, writable: a mount
/// point, so no command moves a repository away and puts another in its place.
/// </summary>
internal sealed class HeldGitFolders : IDisposable
{
    private readonly Dictionary<string, SafeFileHandle> _held = new(StringComparer.Ordinal);
    private readonly List<string> _folders = [];
    private readonly List<string> _above = [];

    private HeldGitFolders()
    {
    }

    /// <summary>What is bound read-only.</summary>
    public IReadOnlyList<string> Folders => _folders;

    /// <summary>The folders above them, below the working folder.</summary>
    public IReadOnlyList<string> Above => _above;

    public IEnumerable<SafeFileHandle> Handles => _held.Values;

    /// <summary>Each path's descriptor.</summary>
    public IReadOnlyDictionary<string, int> Descriptors => _held.ToDictionary(held => held.Key, held => (int)held.Value.DangerousGetHandle(), StringComparer.Ordinal);

    /// <summary>Opens each of <paramref name="folders"/>, in <paramref name="work"/> (both resolved). One gone since it was found is left out.</summary>
    public static HeldGitFolders Open(string work, IReadOnlyList<string> folders)
    {
        HeldGitFolders held = new();
        if (folders.Count == 0)
        {
            return held;
        }

        string root = Path.TrimEndingDirectorySeparator(work);
        try
        {
            using SafeFileHandle top = Posix.OpenPath(null, root) ?? throw new SandboxStartException(SandboxReasons.GitFolderUnsafe);
            foreach (string folder in folders)
            {
                held.Hold(top, root, folder);
            }

            return held;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            held.Dispose();
            throw new SandboxStartException(SandboxReasons.GitFolderUnsafe, failure);
        }
        catch
        {
            held.Dispose();
            throw;
        }
    }

    private void Hold(SafeFileHandle top, string root, string folder)
    {
        if (string.Equals(folder, root, StringComparison.Ordinal))
        {
            // The working folder is itself a bare repository.
            Keep(folder, Posix.OpenPath(null, root) ?? throw new SandboxStartException(SandboxReasons.GitFolderUnsafe), _folders);
            return;
        }

        string[] steps = folder[(root.Length + 1)..].Split('/');
        SafeFileHandle parent = top;
        string path = root;
        for (int index = 0; index < steps.Length; index++)
        {
            path += "/" + steps[index];
            bool last = index == steps.Length - 1;
            if (!_held.TryGetValue(path, out SafeFileHandle? step))
            {
                step = Posix.OpenPath(parent, steps[index]);
                if (step is null)
                {
                    return;
                }

                Keep(path, step, last ? _folders : _above);
                EntryStat stat = Posix.Fstat((int)step.DangerousGetHandle());
                if (!stat.IsDirectory && !(last && stat.IsRegular))
                {
                    // A link, or no folder: not what was found.
                    throw new SandboxStartException(SandboxReasons.GitFolderUnsafe);
                }
            }

            parent = step;
        }
    }

    private void Keep(string path, SafeFileHandle handle, List<string> kind)
    {
        _held.Add(path, handle);
        kind.Add(path);
    }

    public void Dispose()
    {
        foreach (SafeFileHandle handle in _held.Values)
        {
            handle.Dispose();
        }
    }
}
