using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Saffron.Core.Diagnostics;

/// <summary>
/// How Saffron writes its local log files (ADR 0014: configured in code, rolling daily, 14 files kept).
/// The defaults are the product's settings; nothing reads them from a file yet.
/// </summary>
public sealed class LoggingOptions
{
    public const int DefaultRetainedDailyFiles = 14;

    private const int MaxRetainedDailyFiles = 366;
    private const int MaxFileSizeMegabytes = 1024;

    /// <summary>Folder under the app-data folder.</summary>
    [Required]
    [RegularExpression(@"^[A-Za-z0-9._-]+$", ErrorMessage = "DirectoryName must be a single folder name.")]
    public string DirectoryName { get; set; } = "logs";

    /// <summary>File name before the date, as in saffron-20261130.log.</summary>
    [Required]
    [RegularExpression(@"^[A-Za-z0-9._-]+$", ErrorMessage = "FileNamePrefix must be a file name without a folder.")]
    public string FileNamePrefix { get; set; } = "saffron-";

    /// <summary>One file a day; older files beyond this count are deleted.</summary>
    [Range(1, MaxRetainedDailyFiles)]
    public int RetainedDailyFiles { get; set; } = DefaultRetainedDailyFiles;

    /// <summary>A day's file stops growing at this size, so a fault that logs in a loop cannot fill the disk.</summary>
    [Range(1, MaxFileSizeMegabytes)]
    public int FileSizeLimitMegabytes { get; set; } = 50;

    [EnumDataType(typeof(LogLevel))]
    public LogLevel MinimumLevel { get; set; } = LogLevel.Information;
}

/// <summary>Source-generated validation, so no reflection is needed (AOT-ready, proposal 0001 section 6).</summary>
[OptionsValidator]
public sealed partial class LoggingOptionsValidator : IValidateOptions<LoggingOptions>
{
    /// <summary>Throws <see cref="OptionsValidationException"/> naming every invalid setting.</summary>
    public static void ThrowIfInvalid(LoggingOptions options)
    {
        ValidateOptionsResult result = new LoggingOptionsValidator().Validate(Options.DefaultName, options);
        if (result.Failed)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(LoggingOptions), result.Failures);
        }
    }
}
