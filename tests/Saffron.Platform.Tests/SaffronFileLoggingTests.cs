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

        File.ReadAllLines(SingleLogFile()).ShouldHaveSingleItem().ShouldContain("kept");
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
}

internal static partial class TestLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "kept")]
    public static partial void Kept(ILogger logger);
}
