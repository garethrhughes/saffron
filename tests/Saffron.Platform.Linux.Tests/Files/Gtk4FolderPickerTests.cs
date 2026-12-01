using Microsoft.Extensions.Logging.Abstractions;
using Saffron.Platform.Linux.Files;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Files;

/// <summary>
/// What the folder chooser hands on (feature 0004, section 2.2, Z-6). The dialog itself needs a person and a desktop:
/// it is the owner's manual check (V2c-11, <c>owner-run-2c.sh --dialog</c>).
/// </summary>
public sealed class Gtk4FolderPickerTests
{
    [Theory]
    [InlineData("/home/someone/code/orchard")]
    [InlineData("/run/media/someone/disk/project")]
    [InlineData("/run/user/1000/projects/orchard")]
    public void A_real_absolute_folder_is_handed_on_as_it_is(string path) => Gtk4FolderPicker.Accept(path).ShouldBe(path);

    [Theory]
    [InlineData("/run/user/1000/doc/5f2a/orchard")]
    [InlineData("/run/user/1000/doc/")]
    public void A_document_portal_path_is_refused(string path) => Gtk4FolderPicker.Accept(path).ShouldBeNull();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("code/orchard")]
    [InlineData("~/code/orchard")]
    public void Cancel_and_a_path_that_is_not_absolute_answer_nothing(string? path) => Gtk4FolderPicker.Accept(path).ShouldBeNull();

    [Fact]
    public async Task Before_the_window_exists_it_answers_nothing_and_opens_no_dialog()
    {
        Gtk4FolderPicker picker = new(NullLogger<Gtk4FolderPicker>.Instance);

        (await picker.PickFolderAsync(TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task A_token_cancelled_before_the_dialog_opens_is_honoured()
    {
        Gtk4FolderPicker picker = new(NullLogger<Gtk4FolderPicker>.Instance);
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => picker.PickFolderAsync(cancelled.Token));
    }
}
