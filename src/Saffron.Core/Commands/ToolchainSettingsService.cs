using System.Text.Json;
using System.Text.Json.Serialization;
using Saffron.Contracts.Sandbox;
using Saffron.Core.Storage;

namespace Saffron.Core.Commands;

/// <summary>
/// ADR 0059, point 1: the toolchain folders agent commands may read, kept in Saffron's own settings (the settings table of
/// its database in the app-data folder) and nowhere else: no project file is read for them. Until the user changes the
/// list it is the folders detected now, of <see cref="Defaults"/>, that exist. Every command's policy takes
/// <see cref="Current"/>; the sandbox checks each folder against its deny list when it builds the command's mounts, and
/// the settings show the same check's reason. Never logs a path.
/// </summary>
/// <param name="runtimeFolders">The provider runtimes' own folders, from the head: denied with the sandbox's deny list.</param>
internal sealed class ToolchainSettingsService(
    IThreadStore store, ICommandSandbox? sandbox, string? homeDirectory, string dataDirectory, IReadOnlyList<string> runtimeFolders, TimeProvider time) : IToolchainSettings
{
    /// <summary>The setting: a JSON array of full paths, in the user's order. Absent until the user changes the list.</summary>
    public const string SettingKey = "sandbox.toolchain_folders";

    /// <summary>What Saffron offers when the list is unset, in the home folder, where each exists.</summary>
    public static IReadOnlyList<string> Defaults { get; } = [".dotnet", ".nuget/packages", ".asdf"];

    private const string NotAFullPath = "Type a full path, starting with / or ~/.";

    private readonly Lock _gate = new();

    /// <summary>The last change: each waits for the one before it, so two changes never write over each other.</summary>
    private Task _changing = Task.CompletedTask;

    /// <summary>The user's own list once changed; null while it is the detected one.</summary>
    private volatile string[]? _listed;

    /// <summary>The provider runtimes' own folders, denied with the deny list.</summary>
    public IReadOnlyList<string> RuntimeFolders { get; } = runtimeFolders;

    /// <summary>The folders every command is given now.</summary>
    public IReadOnlyList<string> Current => _listed ?? Detected();

    /// <summary>Reads the stored list, at the engine's start. One that cannot be read is treated as unset.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        string? json = await store.ReadSettingAsync(SettingKey, cancellationToken).ConfigureAwait(false);
        _listed = Parse(json);
    }

    public Task<ToolchainList> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(List(problem: null));

    public async Task<ToolchainList> AddAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (Normalized(path) is not string folder)
        {
            return List(NotAFullPath);
        }

        return await ChangeAsync(current => current.Contains(folder, StringComparer.Ordinal) ? current : [.. current, folder], cancellationToken).ConfigureAwait(false);
    }

    public Task<ToolchainList> RemoveAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        return ChangeAsync(current => [.. current.Where(folder => !string.Equals(folder, path, StringComparison.Ordinal))], cancellationToken);
    }

    private Task<ToolchainList> ChangeAsync(Func<string[], string[]> change, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            Task<ToolchainList> changed = ChangeAfterAsync(_changing, change, cancellationToken);
            _changing = changed;
            return changed;
        }
    }

    private async Task<ToolchainList> ChangeAfterAsync(Task previous, Func<string[], string[]> change, CancellationToken cancellationToken)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        string[] changed = change([.. Current]);
        string json = JsonSerializer.Serialize(changed, ToolchainJson.Default.StringArray);
        await store.WriteAsync(new WriteCommand([new SetSetting(SettingKey, json, time.GetUtcNow())], Flush: true), cancellationToken).ConfigureAwait(false);
        _listed = changed;
        return List(problem: null);
    }

    private ToolchainList List(string? problem)
    {
        string[]? listed = _listed;
        IReadOnlyList<string> folders = listed ?? Detected();
        return new ToolchainList([.. folders.Select(Row)], Detected: listed is null, problem);
    }

    private ToolchainFolderRow Row(string folder)
    {
        ToolchainRefusal? refusal = string.IsNullOrEmpty(homeDirectory) ? null : sandbox?.CheckToolchain(folder, homeDirectory, dataDirectory, RuntimeFolders);
        return new ToolchainFolderRow(folder, ToolchainMessages.Tilde(folder, homeDirectory), refusal is null ? null : ToolchainMessages.For(refusal, homeDirectory));
    }

    private string[] Detected()
    {
        if (string.IsNullOrEmpty(homeDirectory))
        {
            return [];
        }

        return [.. Defaults.Select(name => Path.Combine(homeDirectory, name)).Where(Directory.Exists)];
    }

    /// <summary>A full path, or <c>~</c> and <c>~/…</c> in the home folder, without <c>.</c> and <c>..</c> steps; null for anything else.</summary>
    private string? Normalized(string path)
    {
        string trimmed = path.Trim();
        if (!string.IsNullOrEmpty(homeDirectory) && (trimmed == "~" || trimmed.StartsWith("~/", StringComparison.Ordinal)))
        {
            trimmed = homeDirectory + trimmed[1..];
        }

        return trimmed.Length > 0 && Path.IsPathFullyQualified(trimmed) && trimmed.IndexOfAny(['\0', '\n', '\r']) < 0
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(trimmed))
            : null;
    }

    private static string[]? Parse(string? json)
    {
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(json, ToolchainJson.Default.StringArray) is string[] folders && folders.All(folder => folder is not null && Path.IsPathFullyQualified(folder))
                ? folders
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

[JsonSerializable(typeof(string[]))]
internal sealed partial class ToolchainJson : JsonSerializerContext;
