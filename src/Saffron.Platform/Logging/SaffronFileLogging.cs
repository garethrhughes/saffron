using Microsoft.Extensions.Logging;
using Saffron.Core.Diagnostics;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace Saffron.Platform.Logging;

/// <summary>
/// Local log files: Serilog behind <c>ILogger&lt;T&gt;</c>, configured in code, compact JSON, one file a day
/// under the app-data folder (ADR 0014). Values of an <c>ILogger</c> scope (threadId, runId, stepExecutionId)
/// become properties of every line written inside the scope; the Serilog provider does that itself. There is no console sink and no network sink.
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

        Logger logger = new LoggerConfiguration()
            .MinimumLevel.Is(ToSerilogLevel(options.MinimumLevel))

            // Saffron's own messages are written to be safe to keep (no content, no secrets, no absolute
            // paths). A framework's are not ours to vouch for, so only its warnings and errors are kept.
            .Filter.ByIncludingOnly(logEvent => logEvent.Level >= LogEventLevel.Warning || IsFromSaffron(logEvent))
            .WriteTo.File(
                new CompactJsonFormatter(),
                LogFilePathPattern(options, paths),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: options.RetainedDailyFiles,
                fileSizeLimitBytes: options.FileSizeLimitMegabytes * BytesPerMegabyte,
                rollOnFileSizeLimit: false,
                shared: false)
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
    public static string LogDirectory(LoggingOptions options, IAppPaths paths) =>
        Path.Combine(paths.DataDirectory, options.DirectoryName);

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
}
