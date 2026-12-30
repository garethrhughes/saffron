using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Saffron.Core.Diagnostics;
using Saffron.Platform.Logging;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Tests;

public sealed class SaffronFileLoggingTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("saffron-logs-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Writes_one_compact_json_line_per_event_into_a_dated_file_under_logs()
    {
        Log(new LoggingOptions(), logger => AppLog.Started(logger, "1.2.3", "linux", "dark"));

        string file = Directory.GetFiles(Path.Combine(_root, "logs")).ShouldHaveSingleItem();
        Path.GetFileName(file).ShouldMatch(@"^saffron-\d{8}\.log$");
        using JsonDocument line = JsonDocument.Parse(File.ReadAllLines(file).ShouldHaveSingleItem());
        line.RootElement.GetProperty("@mt").GetString().ShouldBe("Saffron {Version} started on {Platform} with theme {Theme}");
        line.RootElement.GetProperty("Version").GetString().ShouldBe("1.2.3");
        line.RootElement.TryGetProperty("@t", out _).ShouldBeTrue();
    }

    /// <summary>Feature 0048, AC-8a: of an exception in a thread's view the file has the type's name; there is no way to give it more.</summary>
    [Fact]
    public void What_fails_in_a_threads_view_is_written_as_its_type_alone()
    {
        const string Canary = "canary-selected-text-7741";
        InvalidOperationException failure = new(Canary);

        Log(new LoggingOptions(), logger => ThreadViewLog.Failed(logger, failure.GetType().Name));

        string line = File.ReadAllLines(SingleLogFile()).ShouldHaveSingleItem();
        line.ShouldContain(nameof(InvalidOperationException));
        line.ShouldNotContain(Canary);
    }

    [Fact]
    public void Carries_the_run_correlation_fields_of_the_enclosing_scope()
    {
        Log(new LoggingOptions(), logger =>
        {
            using (logger.BeginScope(new Dictionary<string, object> { ["threadId"] = "t-1", ["runId"] = "r-2", ["stepExecutionId"] = "s-3" }))
            {
                AppLog.Stopping(logger);
            }
        });

        using JsonDocument line = JsonDocument.Parse(File.ReadAllLines(SingleLogFile()).ShouldHaveSingleItem());
        line.RootElement.GetProperty("threadId").GetString().ShouldBe("t-1");
        line.RootElement.GetProperty("runId").GetString().ShouldBe("r-2");
        line.RootElement.GetProperty("stepExecutionId").GetString().ShouldBe("s-3");
    }

    [Fact]
    public void Drops_events_below_the_minimum_level()
    {
        Log(new LoggingOptions { MinimumLevel = LogLevel.Warning }, logger =>
        {
            AppLog.Stopping(logger);
            TestLog.Kept(logger);
        });

        File.ReadAllLines(SingleLogFile()).ShouldHaveSingleItem().ShouldContain("kept");
    }

    [Fact]
    public void Keeps_only_warnings_and_errors_from_code_that_is_not_saffrons()
    {
        Log(new LoggingOptions(), logger =>
        {
            AppLog.Stopping(logger);
            TestLog.Kept(logger);
        }, category: "Microsoft.Maui.Dispatching.Dispatcher");

        File.ReadAllLines(SingleLogFile()).ShouldHaveSingleItem().ShouldContain("\"SourceContext\":\"Microsoft.Maui.Dispatching.Dispatcher\"");
    }

    /// <summary>
    /// Saffron's own messages are written to be safe to keep. A framework's are not ours to vouch for: its
    /// warning may quote a path, a value or user text. Only where it came from, how bad, which event and which
    /// kind of exception are kept.
    /// </summary>
    [Fact]
    public void A_framework_warning_is_kept_without_its_message_its_values_or_its_exceptions_message()
    {
        const string Canary = "canary-phrase-wombat-3391";
        Log(
            new LoggingOptions(),
            logger => TestLog.Framework(logger, new InvalidOperationException("the exception says " + Canary), Canary, "/home/someone/" + Canary),
            category: "Microsoft.Maui.Controls.Something");

        string line = File.ReadAllLines(SingleLogFile()).ShouldHaveSingleItem();

        line.ShouldNotContain(Canary);
        line.ShouldNotContain("The framework says");
        line.ShouldNotContain("/home/someone");
        using JsonDocument written = JsonDocument.Parse(line);
        written.RootElement.GetProperty("SourceContext").GetString().ShouldBe("Microsoft.Maui.Controls.Something");
        written.RootElement.GetProperty("@l").GetString().ShouldBe("Warning");
        written.RootElement.GetProperty("ForeignEventId").GetInt32().ShouldBe(4242);
        written.RootElement.GetProperty("ExceptionType").GetString().ShouldBe("System.InvalidOperationException");
        written.RootElement.TryGetProperty("@x", out _).ShouldBeFalse();
    }

    [Fact]
    public void A_saffron_event_keeps_its_message_and_values()
    {
        Log(new LoggingOptions(), logger => AppLog.Started(logger, "1.2.3", "linux", "dark"), category: "Saffron.Core.Something");

        File.ReadAllLines(SingleLogFile()).ShouldHaveSingleItem().ShouldContain("\"Platform\":\"linux\"");
    }

    [Fact]

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void The_data_folder_the_log_folder_and_the_log_file_are_made_for_the_owner_only_before_anything_else_exists()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes are checked on Unix only.");

        string data = Path.Combine(_root, "not-made-yet");
        using (ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddSaffronFileLogging(new LoggingOptions(), new FixedPaths(data))))
        {
            ILogger logger = factory.CreateLogger("Saffron.Tests");
            AppLog.Stopping(logger);
        }

        UnixFileMode folder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        File.GetUnixFileMode(data).ShouldBe(folder);
        File.GetUnixFileMode(Path.Combine(data, "logs")).ShouldBe(folder);
        File.GetUnixFileMode(Directory.GetFiles(Path.Combine(data, "logs")).ShouldHaveSingleItem()).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }

    [Fact]

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void A_log_folder_that_was_open_to_others_is_narrowed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "File modes are checked on Unix only.");

        string logs = Directory.CreateDirectory(Path.Combine(_root, "logs")).FullName;
        File.SetUnixFileMode(logs, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        Log(new LoggingOptions(), logger => AppLog.Stopping(logger));

        File.GetUnixFileMode(logs).ShouldBe(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    [Fact]
    public void Keeps_no_more_than_the_retained_number_of_daily_files()
    {
        string logs = Directory.CreateDirectory(Path.Combine(_root, "logs")).FullName;
        for (int day = 1; day <= 20; day++)
        {
            File.WriteAllText(Path.Combine(logs, $"saffron-202001{day:00}.log"), "{}\n");
        }

        Log(new LoggingOptions { RetainedDailyFiles = 14 }, logger => AppLog.Stopping(logger));

        string[] kept = [.. Directory.GetFiles(logs).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];
        kept.Length.ShouldBe(14);
        kept[0].ShouldBe("saffron-20200108.log");
    }

    [Fact]
    public void Refuses_invalid_options_before_writing_anything()
    {
        LoggingOptions options = new() { RetainedDailyFiles = 0 };

        Should.Throw<OptionsValidationException>(() => Log(options, logger => AppLog.Stopping(logger)));

        Directory.Exists(Path.Combine(_root, "logs")).ShouldBeFalse();
    }

    private string SingleLogFile() => Directory.GetFiles(Path.Combine(_root, "logs")).ShouldHaveSingleItem();

    /// <summary>Builds the logging pipeline against the temp folder, logs, and disposes it so the file is flushed and closed.</summary>
    private void Log(LoggingOptions options, Action<ILogger> write, string category = "Saffron.Tests")
    {
        using ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddSaffronFileLogging(options, new FixedPaths(_root)));
        write(factory.CreateLogger(category));
    }
}

/// <summary>Only the data folder matters to the log files; the rest of the layout is the real one's.</summary>
internal sealed record FixedPaths(string DataDirectory) : IAppPaths
{
    public string DatabaseFile => Path.Combine(DataDirectory, "saffron.db");

    public string ScratchRoot => Path.Combine(DataDirectory, "scratch");

    public string ProviderRoot => Path.Combine(DataDirectory, "provider");

    public string ScratchDirectory(string threadId) => Path.Combine(ScratchRoot, threadId);

    public string ProviderDirectory(string providerId) => Path.Combine(ProviderRoot, providerId);

    public string ProviderStateDirectory(string providerId, string threadId) => Path.Combine(ProviderDirectory(providerId), "threads", threadId);

    public string BlobRoot => Path.Combine(DataDirectory, "blobs");

    public string BlobDirectory(string threadId) => Path.Combine(BlobRoot, threadId);

    public string WorktreeRoot => Path.Combine(DataDirectory, "worktrees");

    public string WorktreeDirectory(string projectId, string threadId) => Path.Combine(WorktreeRoot, projectId, threadId);

    public string SnapshotRoot => Path.Combine(DataDirectory, "snapshots");

    public string SnapshotDirectory(string threadId) => Path.Combine(SnapshotRoot, threadId);

    public string RunRoot => Path.Combine(DataDirectory, "runs");

    public string RunDirectory(string threadId) => Path.Combine(RunRoot, threadId);

    public string ReportRoot => Path.Combine(DataDirectory, "reports");

    public string ReportDirectory(string threadId) => Path.Combine(ReportRoot, threadId);

    public string TemporaryRoot => Path.Combine(DataDirectory, "tmp");

    public string TemporaryDirectory(string threadId) => Path.Combine(TemporaryRoot, threadId);

    public string ConnectionRoot => Path.Combine(DataDirectory, "connections");

    public string ConnectionDirectory(string folderName) => Path.Combine(ConnectionRoot, folderName);
}

internal static partial class TestLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "kept")]
    public static partial void Kept(ILogger logger);

    [LoggerMessage(EventId = 4242, Level = LogLevel.Warning, Message = "The framework says {Detail} about {Other}")]
    public static partial void Framework(ILogger logger, Exception exception, string detail, string other);
}
