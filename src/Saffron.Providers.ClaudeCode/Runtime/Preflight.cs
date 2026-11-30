using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Saffron.Core.Providers;
using Saffron.Core.Timing;
using Saffron.Providers.ClaudeCode.Processes;

namespace Saffron.Providers.ClaudeCode;

/// <summary>
/// The preflight (feature 0002, section 2.5 with departure X-3; risk R-021): the turn contract exactly, with no
/// token variable, fresh folders and a fixed text, against the pinned program. It passes only when every init
/// check holds and the CLI could not authenticate. Without a token no tool is called: it does not test the tool
/// policy, which rests on the per-turn init check, the tripwire and the manual checks per tested version.
/// </summary>
public sealed partial class ClaudeCodeProvider
{
    public const string PreflightText = "Saffron preflight";

    /// <summary>The model the preflight names. No request is made without a token, so which one does not matter; it is the default.</summary>
    private const string PreflightModel = "sonnet";

    private const string PreflightFolders = "preflight_folders";
    private const string PreflightTimeout = "preflight_timeout";
    private const string PreflightNoResult = "preflight_no_result";
    private const string PreflightVersionMismatch = "preflight_version_mismatch";
    private const string PreflightAuthenticated = "preflight_authenticated";
    private const string PreflightWroteFiles = "preflight_wrote_files";
    private const string PreflightManagedSettings = "preflight_managed_settings";

    /// <summary>The empty folders the CLI makes in its working directory on every start (V-10: its sandbox's placeholders).</summary>
    private static readonly string[] PlaceholderFolders = [".claude", ".claude/agents", ".claude/commands", "node_modules", "node_modules/.bin"];

    /// <summary>The empty files it makes beside them (V-10). Together with the folders, the 22 entries of the recording.</summary>
    private static readonly string[] PlaceholderFiles =
    [
        ".env", ".env.development", ".env.development.local", ".env.local", ".env.production", ".env.production.local", ".env.test", ".env.test.local",
        ".gitmodules", ".npmrc", ".yarnrc", ".yarnrc.yml", "bunfig.toml", "package.json", "package-lock.json", "pnpm-lock.yaml", "yarn.lock",
    ];

    public async Task<PreflightResult> PreflightAsync(RuntimePin pin, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pin);
        long started = Stopwatch.GetTimestamp();
        PreflightResult result = await RunPreflightAsync(pin, cancellationToken).ConfigureAwait(false);
        long milliseconds = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        PreflightRan(_logger, result.Passed ? "passed" : "failed", result.Code ?? "none", milliseconds);
        return result;
    }

    private async Task<PreflightResult> RunPreflightAsync(RuntimePin pin, CancellationToken cancellationToken)
    {
        // Step 1.
        if (CheckRuntime(pin) is string refused)
        {
            return new PreflightResult(false, refused);
        }

        // Step 9, taken first (D-7): managed settings can add hooks, and a hook would run during the preflight itself.
        if (_options.ManagedSettingsPaths.Any(path => File.Exists(path) || Directory.Exists(path)))
        {
            return new PreflightResult(false, PreflightManagedSettings);
        }

        // Step 2.
        string root = _options.PreflightDirectory;
        string config = Path.Combine(root, "config");
        string work = Path.Combine(root, "work");
        try
        {
            PrivateFiles.DeleteDirectory(root);
            PrivateFiles.CreateDirectory(root);
            PrivateFiles.CreateDirectory(config);
            PrivateFiles.CreateDirectory(work);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return new PreflightResult(false, PreflightFolders);
        }

        try
        {
            string? code = await RunPreflightProcessAsync(pin, config, work, cancellationToken).ConfigureAwait(false);

            // Step 8, once the process has gone.
            if (code is null && !HoldsOnlyPlaceholders(work))
            {
                code = PreflightWroteFiles;
            }

            return new PreflightResult(code is null, code);
        }
        finally
        {
            // Step 10.
            try
            {
                PrivateFiles.DeleteDirectory(root);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Removed before the next preflight, which starts by deleting the folder.
            }
        }
    }

    /// <summary>Steps 3 to 7: null when the CLI said what an unauthenticated CLI under the contract says, and nothing else.</summary>
    private async Task<string?> RunPreflightProcessAsync(RuntimePin pin, string config, string work, CancellationToken cancellationToken)
    {
        long spawnedAt = Stopwatch.GetTimestamp();
        NewSession session = new(Guid.NewGuid());
        IChildProcess process;
        try
        {
            process = _launcher.Start(SpawnContract.Preflight(pin, session, PreflightModel, config, work, _options.PassThroughEnvironment));
        }
        catch (Win32Exception)
        {
            return RuntimeMissing;
        }

        Task<int> errors = DrainErrorsAsync(process);
        Task<string?>? read = null;
        bool resultSeen = false;
        try
        {
            long deadline = Deadline.In(_time, _options.PreflightTimeout);
            await process.WriteLineAsync(SpawnContract.UserLine(PreflightText), cancellationToken).ConfigureAwait(false);
            bool verified = false;
            while (true)
            {
                read ??= process.ReadLineAsync(CancellationToken.None).AsTask();
                (bool arrived, string? line) = await WithinAsync(read, deadline, cancellationToken).ConfigureAwait(false);
                if (!arrived)
                {
                    return PreflightTimeout;
                }

                read = null;
                if (line is null)
                {
                    return PreflightNoResult;
                }

                // Step 7: any streamed event means a model answered.
                if (StreamLineParser.TypeOf(line) == "stream_event")
                {
                    return PreflightAuthenticated;
                }

                switch (StreamLineParser.Parse(line))
                {
                    case InitLine init:
                        string? mismatch = InitVerifier.FirstMismatch(init, work, SpawnContract.SessionId(session), SpawnContract.FileTools);
                        LogInit(init, mismatch);
                        if (mismatch is not null)
                        {
                            return InitVerifier.CodePrefix + mismatch;
                        }

                        if (!string.Equals(init.Version, pin.Version, StringComparison.Ordinal))
                        {
                            return PreflightVersionMismatch;
                        }

                        verified = true;
                        break;
                    case UnparseableLine:
                        return "stream_unparseable";
                    case AssistantLine or ToolResultLine or ResultLine when !verified:
                        return "init_missing";

                    // Departure X-3: the one assistant line allowed is the CLI's own, saying why it could not go on.
                    case AssistantLine assistant when !assistant.IsSynthetic || assistant.Error is null || assistant.ToolUses.Count > 0:
                        return PreflightAuthenticated;
                    case ToolResultLine:
                        return PreflightAuthenticated;
                    case ResultLine result:
                        resultSeen = true;
                        return result.IsError && result.ApiErrorStatus is null ? null : PreflightAuthenticated;
                    default:
                        break;
                }
            }
        }
        finally
        {
            await StopAsync(process, read, resultSeen, interrupt: false, "preflight", spawnedAt).ConfigureAwait(false);
            await AfterStopAsync(process, errors).ConfigureAwait(false);
        }
    }

    /// <summary>Step 8: the work folder holds nothing but the CLI's empty placeholders (V-10); no link, nothing with content.</summary>
    private static bool HoldsOnlyPlaceholders(string work)
    {
        EnumerationOptions everything = new() { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        try
        {
            foreach (FileSystemInfo entry in new DirectoryInfo(work).EnumerateFileSystemInfos("*", everything))
            {
                string relative = Path.GetRelativePath(work, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                bool expected = entry.LinkTarget is null && entry switch
                {
                    DirectoryInfo => PlaceholderFolders.Contains(relative, StringComparer.Ordinal),
                    FileInfo file => PlaceholderFiles.Contains(relative, StringComparer.Ordinal) && file.Length == 0,
                    _ => false,
                };
                if (!expected)
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [LoggerMessage(EventId = 4015, Level = LogLevel.Information, Message = "CLI preflight: {Outcome}, code {Code}, {Milliseconds} ms")]
    private static partial void PreflightRan(ILogger logger, string outcome, string code, long milliseconds);
}
