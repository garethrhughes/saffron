using System.Text;
using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;
using Serilog.Parsing;
using Serilog.Sinks.File;

namespace Saffron.Platform.Logging;

/// <summary>
/// Local log files: Serilog behind <c>ILogger&lt;T&gt;</c>, configured in code, compact JSON, one file a day
/// under the app-data folder (ADR 0014). Values of an <c>ILogger</c> scope (threadId, runId, stepExecutionId)
/// become properties of every line written inside the scope; the Serilog provider does that itself. There is no console sink and no network sink.
///
/// The data folder, the log folder and each log file are made for the owner only (0700, 0600) before the first
/// line is written, whether or not the engine ever starts: the log is the first thing Saffron writes.
/// </summary>
public static class SaffronFileLogging
{
    private const string FileExtension = ".log";
    private const string SaffronCategoryPrefix = "Saffron.";
    private const long BytesPerMegabyte = 1024 * 1024;

    /// <summary>
    /// Validates <paramref name="options"/> (throwing <see cref="Microsoft.Extensions.Options.OptionsValidationException"/>
    /// before anything is written) and routes every <c>ILogger</c> to the rolling file.
    /// </summary>
    public static ILoggingBuilder AddSaffronFileLogging(this ILoggingBuilder builder, LoggingOptions options, IAppPaths paths)
    {
        LoggingOptionsValidator.ThrowIfInvalid(options);
        ArgumentNullException.ThrowIfNull(paths);
        PrivateFiles.CreateDirectory(paths.DataDirectory);
        PrivateFiles.CreateDirectory(LogDirectory(options, paths));

        Logger file = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.File(
                new CompactJsonFormatter(),
                LogFilePathPattern(options, paths),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: options.RetainedDailyFiles,
                fileSizeLimitBytes: options.FileSizeLimitMegabytes * BytesPerMegabyte,
                rollOnFileSizeLimit: false,
                shared: false,
                hooks: new OwnerOnlyFiles())
            .CreateLogger();

        Logger logger = new LoggerConfiguration()
            .MinimumLevel.Is(ToSerilogLevel(options.MinimumLevel))

            // Saffron's own messages are written to be safe to keep (no content, no secrets, no absolute
            // paths). A framework's are not ours to vouch for, so only its warnings and errors are kept, and of
            // those only where each came from, how bad it was, which event and which kind of exception.
            .Filter.ByIncludingOnly(logEvent => logEvent.Level >= LogEventLevel.Warning || IsFromSaffron(logEvent))
            .WriteTo.Sink(new ForeignEventsWithoutTheirText(file))
            .CreateLogger();

        builder.ClearProviders();
        builder.SetMinimumLevel(options.MinimumLevel);
        builder.AddSerilog(logger, dispose: true);
        return builder;
    }

    private static bool IsFromSaffron(LogEvent logEvent) =>
        logEvent.Properties.TryGetValue(Constants.SourceContextPropertyName, out LogEventPropertyValue? source)
        && source is ScalarValue { Value: string category }
        && category.StartsWith(SaffronCategoryPrefix, StringComparison.Ordinal);

    /// <summary>The folder the day files are written to.</summary>
    public static string LogDirectory(LoggingOptions options, IAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(paths);
        return Path.Combine(paths.DataDirectory, options.DirectoryName);
    }

    // Serilog inserts the date before the extension: saffron-20261130.log.
    private static string LogFilePathPattern(LoggingOptions options, IAppPaths paths) =>
        Path.Combine(LogDirectory(options, paths), options.FileNamePrefix + FileExtension);

    private static LogEventLevel ToSerilogLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => LogEventLevel.Verbose,
        LogLevel.Debug => LogEventLevel.Debug,
        LogLevel.Information => LogEventLevel.Information,
        LogLevel.Warning => LogEventLevel.Warning,
        LogLevel.Error => LogEventLevel.Error,
        _ => LogEventLevel.Fatal,
    };

    /// <summary>Narrows each day's file to its owner as it is opened.</summary>
    private sealed class OwnerOnlyFiles : FileLifecycleHooks
    {
        public override Stream OnFileOpened(string path, Stream underlyingStream, Encoding encoding)
        {
            PrivateFiles.Narrow(path);
            return underlyingStream;
        }
    }

    /// <summary>
    /// Passes Saffron's own events through as they are. An event from any other category is written as a fixed
    /// sentence with four facts: its category, its level, its event id and the type of its exception. Its
    /// message, the values in it and the exception's message and stack are not kept: a framework may put a
    /// path, a value or a piece of the user's text in any of them.
    /// </summary>
    private sealed class ForeignEventsWithoutTheirText(Logger file) : ILogEventSink, IDisposable
    {
        private const string EventIdProperty = "EventId";
        private const string ForeignEventIdProperty = "ForeignEventId";
        private const string ExceptionTypeProperty = "ExceptionType";
        private const string NoException = "none";

        private static readonly MessageTemplate Template = new MessageTemplateParser().Parse("A framework event {ForeignEventId} was logged; exception type {ExceptionType}");

        public void Emit(LogEvent logEvent)
        {
            if (IsFromSaffron(logEvent))
            {
                file.Write(logEvent);
                return;
            }

            List<LogEventProperty> kept =
            [
                new LogEventProperty(ForeignEventIdProperty, new ScalarValue(EventIdOf(logEvent))),
                new LogEventProperty(ExceptionTypeProperty, new ScalarValue(logEvent.Exception?.GetType().FullName ?? NoException)),
            ];
            if (logEvent.Properties.TryGetValue(Constants.SourceContextPropertyName, out LogEventPropertyValue? source) && source is ScalarValue { Value: string category })
            {
                kept.Add(new LogEventProperty(Constants.SourceContextPropertyName, new ScalarValue(category)));
            }

            file.Write(new LogEvent(logEvent.Timestamp, logEvent.Level, exception: null, Template, kept));
        }

        public void Dispose() => file.Dispose();

        /// <summary>The numeric id of the event as the logging provider recorded it, or 0.</summary>
        private static int EventIdOf(LogEvent logEvent)
        {
            if (logEvent.Properties.TryGetValue(EventIdProperty, out LogEventPropertyValue? id) && id is StructureValue structure)
            {
                foreach (LogEventProperty part in structure.Properties)
                {
                    if (part.Name == "Id" && part.Value is ScalarValue { Value: int number })
                    {
                        return number;
                    }
                }
            }

            return 0;
        }
    }
}
