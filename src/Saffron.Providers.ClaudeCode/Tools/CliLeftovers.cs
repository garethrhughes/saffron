using System.Text;
using System.Text.Json;
using Saffron.Core.Providers;
using Saffron.Core.Workspace;

namespace Saffron.Providers.ClaudeCode.Tools;

/// <summary>
/// The entries the CLI makes in a project at every start, and its <c>info/exclude</c> block (feature 0004, section 5.2,
/// point 3; Z-1; V2c-2): the one place the names appear. The CLI process makes them itself, outside its sandbox, so
/// <c>denyWrite</c> cannot stop it. The record and the tidy-up are Core's <see cref="LeftoverTidy"/> (stream A, X2c-A4); this
/// class gives it the places and the block, and keeps the pending record that tidies a turn cut short.
/// What it does not cover (R-039): an empty file or folder on the list that an agent made on purpose is removed; a CLI
/// version that writes another name or another block leaves it in place (and the canary's <c>wrote_files</c> fails it).
/// </summary>
public static class CliLeftovers
{
    /// <summary>
    /// The block CLI 2.1.333 appends to a main checkout's <c>info/exclude</c> at every start with the scrub on, byte for
    /// byte (276 bytes, recorded 2026-12-01 for slice 2c).
    /// </summary>
    public const string ExcludeBlock =
        "\n# claude-code scrub-mode stubs\n/bunfig.toml\n/package.json\n/.npmrc\n/.yarnrc\n/.yarnrc.yml\n/.gitmodules\n/package-lock.json\n/yarn.lock\n"
        + "/pnpm-lock.yaml\n/.env\n/.env.local\n/.env.development\n/.env.development.local\n/.env.test\n/.env.test.local\n/.env.production\n"
        + "/.env.production.local\n";

    private const string WorktreesFolder = "worktrees";

    /// <summary>
    /// In the working folder: the 17 placeholder files and five folders (feature 0002, V-10), and the empty
    /// <c>.claude/.cc-writes</c> folder CLI 2.1.333 makes in a project on a turn that runs a command (X2c-I3, the 2c integrated run).
    /// </summary>
    public static IReadOnlyList<string> WorkingFolderEntries { get; } = [.. FolderPlaceholders.Files, .. FolderPlaceholders.Folders, ".claude/.cc-writes"];

    /// <summary>
    /// In each git folder (the git dir, the common dir): the CLI's mount-point entries (V2c-2). CLI 2.1.340 adds its Git LFS
    /// write-guard stubs: <c>lfs</c>, <c>lfs/tmp</c> and a <c>.claude-sandbox-noreplace</c> in each. The tidy removes the
    /// deepest first, so <c>lfs</c> goes only once it is empty of them.
    /// </summary>
    public static IReadOnlyList<string> GitFolderEntries { get; } =
    [
        "branches", "remotes", "glab-cli", "NOTES_MERGE_WORKTREE", "worktrees", "config.worktree", "objects/info/alternates",
        "objects/info/commit-graphs", "info/.claude-sandbox-noreplace", "objects/info/.claude-sandbox-noreplace",
        "objects/info/commit-graphs/.claude-sandbox-noreplace", "commondir", "modules",
        "lfs", "lfs/tmp", "lfs/.claude-sandbox-noreplace", "lfs/tmp/.claude-sandbox-noreplace",
    ];

    /// <summary>
    /// In a worktree turn's main checkout (the common dir's parent): CLI 2.1.333 makes <c>.claude/.cc-writes</c>, and
    /// <c>.claude</c> when absent, there too on a turn that runs a command (X2c-I3, the 2c integrated run).
    /// </summary>
    public static IReadOnlyList<string> MainCheckoutEntries { get; } = [".claude", ".claude/.cc-writes"];

    /// <summary>The block as bytes, for <see cref="LeftoverTidy.Tidy"/>.</summary>
    public static ReadOnlySpan<byte> ExcludeBlockBytes => Encoding.UTF8.GetBytes(ExcludeBlock);

    /// <summary>The places the CLI writes for a project turn: its working folder and each git folder. None for the Scratchpad.</summary>
    public static IReadOnlyList<LeftoverPlace> Places(FolderPolicy folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (folder.Kind == FolderKind.Scratchpad)
        {
            return [];
        }

        List<LeftoverPlace> places = [new LeftoverPlace(folder.WorkingDirectory, WorkingFolderEntries), .. GitFolders(folder).Select(git => new LeftoverPlace(git, GitFolderEntries))];
        if (folder.Kind == FolderKind.Worktree && MainCheckout(folder) is string main)
        {
            places.Add(new LeftoverPlace(main, MainCheckoutEntries));
        }

        return places;
    }

    /// <summary>A worktree's main checkout: the folder holding its common dir, when the common dir is a <c>.git</c> folder. Else null.</summary>
    private static string? MainCheckout(FolderPolicy folder) =>
        ExcludeFile(folder) is string exclude && Path.GetDirectoryName(Path.GetDirectoryName(exclude)) is string common
        && string.Equals(Path.GetFileName(common), ".git", StringComparison.Ordinal)
            ? Path.GetDirectoryName(common)
            : null;

    /// <summary>
    /// The exclude file the CLI appends to: the common dir's <c>info/exclude</c>, which git reads for every worktree (V2c-2
    /// saw it in a main checkout). The common dir is the git folder that is not a <c>worktrees/&lt;id&gt;</c> folder. Null for a
    /// folder that is not a repository.
    /// </summary>
    public static string? ExcludeFile(FolderPolicy folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        string? common = GitFolders(folder).FirstOrDefault(git => Path.GetFileName(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(git))) != WorktreesFolder);
        return common is null ? null : Path.Combine(common, "info", "exclude");
    }

    /// <summary>Before a project turn: what is absent and the exclude file's bytes (Core's <see cref="LeftoverTidy.Record"/>).</summary>
    public static LeftoverRecord Record(FolderPolicy folder) => LeftoverTidy.Record(Places(folder), ExcludeFile(folder));

    /// <summary>
    /// Issue #2: of a record, the placeholder files absent from <paramref name="workingDirectory"/> before the spawn: what the
    /// CLI makes there as it starts, which Core keeps out of the agent's git while they are empty
    /// (<see cref="ITurnHost.NoteRuntimeStubs"/>). Folders are not named: git lists no empty folder.
    /// </summary>
    public static IReadOnlyList<string> Stubs(LeftoverRecord record, string workingDirectory)
    {
        ArgumentNullException.ThrowIfNull(record);
        HashSet<string> files = [.. FolderPlaceholders.Files.Select(name => Path.Combine(workingDirectory, name))];
        return [.. record.AbsentPaths.Where(files.Contains)];
    }

    /// <summary>After the turn, the CLI gone (Core's <see cref="LeftoverTidy.Tidy"/> with the recorded block).</summary>
    public static TidyResult Tidy(LeftoverRecord record) => LeftoverTidy.Tidy(record, ExcludeBlockBytes);

    /// <summary>
    /// What CLI 2.1.333 makes as it starts is made within this of the spawn (V2c-16: about 0.7 s to <c>init</c>); a late
    /// replay removes nothing changed later (review G).
    /// </summary>
    public static TimeSpan StartUpWindow { get; } = TimeSpan.FromSeconds(10);

    /// <summary>A turn cut short, before the thread's next turn (review G; Core's <see cref="LeftoverTidy.TidyLate"/>).</summary>
    public static TidyResult TidyLate(LeftoverRecord record, Func<string, long?> changedAt) => LeftoverTidy.TidyLate(record, ExcludeBlockBytes, changedAt, StartUpWindow);

    /// <summary>The pending record (as section 4.1's): written before the spawn so a turn cut short is tidied before the thread's next.</summary>
    public static void WritePending(string path, LeftoverRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("absent");
            foreach (string absent in record.AbsentPaths)
            {
                writer.WriteStringValue(absent);
            }

            writer.WriteEndArray();
            if (record.ExcludeFile is string exclude)
            {
                writer.WriteString("exclude", exclude);
            }

            if (record.ExcludeBytes is byte[] bytes)
            {
                writer.WriteBase64String("excludeBytes", bytes);
            }

            if (record.StartedAtUnixMs is long started)
            {
                writer.WriteNumber("startedAt", started);
            }

            writer.WriteEndObject();
        }

        // In the thread's state folder (0700); the file itself made private too.
        File.WriteAllBytes(path, buffer.ToArray());
        Core.Diagnostics.PrivateFiles.Narrow(path);
    }

    /// <summary>The pending record, or null when there is none or it cannot be read.</summary>
    public static LeftoverRecord? ReadPending(string path)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement root = document.RootElement;
            List<string> absent = [.. root.GetProperty("absent").EnumerateArray().Select(entry => entry.GetString()!)];
            string? exclude = root.TryGetProperty("exclude", out JsonElement file) ? file.GetString() : null;
            byte[]? bytes = root.TryGetProperty("excludeBytes", out JsonElement recorded) ? recorded.GetBytesFromBase64() : null;
            long? started = root.TryGetProperty("startedAt", out JsonElement at) ? at.GetInt64() : null;
            return new LeftoverRecord(absent, exclude, bytes, started);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The write-protected folders that are git folders: the git dir and the common dir, not a tree hooks folder.</summary>
    private static IEnumerable<string> GitFolders(FolderPolicy folder)
    {
        IReadOnlyList<string> hooks = folder.HooksFolders();
        return folder.WriteProtected.Where(candidate => !hooks.Contains(FolderPolicy.RelativeInside(candidate, folder.WorkingDirectory) ?? string.Empty, StringComparer.Ordinal));
    }
}
