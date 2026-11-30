using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Saffron.Core.Diagnostics;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests;

public sealed class LoggingOptionsTests
{
    [Fact]
    public void Defaults_keep_fourteen_daily_files_at_information_level()
    {
        LoggingOptions options = new();

        options.RetainedDailyFiles.ShouldBe(14);
        options.MinimumLevel.ShouldBe(LogLevel.Information);
        options.DirectoryName.ShouldBe("logs");
    }

    [Fact]
    public void Defaults_are_valid()
    {
        Should.NotThrow(() => LoggingOptionsValidator.ThrowIfInvalid(new LoggingOptions()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(367)]
    public void Rejects_a_retention_outside_one_to_a_year(int retained)
    {
        LoggingOptions options = new() { RetainedDailyFiles = retained };

        Should.Throw<OptionsValidationException>(() => LoggingOptionsValidator.ThrowIfInvalid(options))
            .Message.ShouldContain(nameof(LoggingOptions.RetainedDailyFiles));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../elsewhere")]
    [InlineData("/var/log")]
    [InlineData("logs/nested")]
    public void Rejects_a_directory_name_that_is_not_a_single_folder(string name)
    {
        LoggingOptions options = new() { DirectoryName = name };

        Should.Throw<OptionsValidationException>(() => LoggingOptionsValidator.ThrowIfInvalid(options))
            .Message.ShouldContain(nameof(LoggingOptions.DirectoryName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("../saffron-")]
    public void Rejects_a_file_name_prefix_that_could_leave_the_folder(string prefix)
    {
        LoggingOptions options = new() { FileNamePrefix = prefix };

        Should.Throw<OptionsValidationException>(() => LoggingOptionsValidator.ThrowIfInvalid(options))
            .Message.ShouldContain(nameof(LoggingOptions.FileNamePrefix));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1025)]
    public void Rejects_a_file_size_limit_outside_one_megabyte_to_a_gigabyte(int megabytes)
    {
        LoggingOptions options = new() { FileSizeLimitMegabytes = megabytes };

        Should.Throw<OptionsValidationException>(() => LoggingOptionsValidator.ThrowIfInvalid(options))
            .Message.ShouldContain(nameof(LoggingOptions.FileSizeLimitMegabytes));
    }

    [Fact]
    public void Rejects_a_level_that_is_not_a_log_level()
    {
        LoggingOptions options = new() { MinimumLevel = (LogLevel)42 };

        Should.Throw<OptionsValidationException>(() => LoggingOptionsValidator.ThrowIfInvalid(options))
            .Message.ShouldContain(nameof(LoggingOptions.MinimumLevel));
    }

    [Fact]
    public void Names_every_invalid_setting_at_once()
    {
        LoggingOptions options = new() { RetainedDailyFiles = 0, DirectoryName = "a/b" };

        string message = Should.Throw<OptionsValidationException>(() => LoggingOptionsValidator.ThrowIfInvalid(options)).Message;

        message.ShouldContain(nameof(LoggingOptions.RetainedDailyFiles));
        message.ShouldContain(nameof(LoggingOptions.DirectoryName));
    }
}
