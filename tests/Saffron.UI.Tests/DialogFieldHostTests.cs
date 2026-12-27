using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The dialog's field as drawn (feature 0036, AC-3; DQ-253; review of stream C, Major 1): a token is typed into a password entry,
/// named for a screen reader by its label, and the entry is emptied whenever its dialog closes, saved or cancelled.
/// </summary>
public sealed class DialogFieldHostTests : IDisposable
{
    private const string Label = "Token";

    private const string Typed = "github_pat_0123456789";

    private readonly Harness _harness = new();

    public void Dispose() => _harness.Dispose();

    private static DialogRequest TokenDialog() => new(
        "Paste a GitHub token",
        [new DialogRun("Saffron keeps it only in your keychain.")],
        [],
        [new DialogButton("Cancel", DialogButtonKind.Ghost), new DialogButton("Save", DialogButtonKind.Filled)],
        FocusedButton: 0,
        CancelButton: 0,
        Field: new DialogField(Label, IsPassword: true, SubmitButton: 1));

    private void Choose(int button) => _harness.Ui.Run(() =>
    {
        _harness.Dialogs.Choose(button);
        return button;
    });

    private Entry Shown(DialogHost host)
    {
        _ = _harness.Ui.Run(() => _harness.Dialogs.AskAsync(TokenDialog()));
        return _harness.Ui.Run(() => host.Field).ShouldNotBeNull();
    }

    [Fact]
    public void A_secret_field_is_a_password_entry_named_by_its_label()
    {
        DialogHost host = _harness.Ui.Run(() => new DialogHost { Presenter = _harness.Dialogs });

        Entry entry = Shown(host);

        _harness.Ui.Run(() => (entry.IsPassword, SemanticProperties.GetDescription(entry))).ShouldBe((true, Label));
    }

    // Feature 0047, round B (DQ-253): the list before the field, and what is said under it, are in the dialog as drawn.
    [Fact]
    public void The_facts_the_hint_and_the_problem_are_drawn()
    {
        DialogHost host = _harness.Ui.Run(() => new DialogHost { Presenter = _harness.Dialogs });
        DialogRequest asked = TokenDialog() with
        {
            Width = DialogWidth.Medium,
            Facts = new DialogFacts([("Checks", "read")], "A note."),
            Field = new DialogField(Label, IsPassword: true, SubmitButton: 1, Hint: "A hint.", Problem: "A problem."),
        };

        _ = _harness.Ui.Run(() => _harness.Dialogs.AskAsync(asked));

        IReadOnlyList<string?> words = _harness.Ui.Run(() => host.GetVisualTreeDescendants().OfType<Label>().Select(label => label.Text).ToList());
        words.SkipWhile(word => word != "Checks").Take(6).ShouldBe(["Checks", "read", "A note.", Label, "A hint.", "A problem."]);
    }

    [Fact]
    public void Save_empties_the_entry_that_was_typed_in()
    {
        DialogHost host = _harness.Ui.Run(() => new DialogHost { Presenter = _harness.Dialogs });
        Entry entry = Shown(host);
        _harness.Ui.Run(() => entry.Text = Typed);

        Choose(1);

        _harness.Ui.Run(() => entry.Text).ShouldBeNullOrEmpty();
    }

    [Fact]
    public void Cancel_empties_the_entry_that_was_typed_in()
    {
        DialogHost host = _harness.Ui.Run(() => new DialogHost { Presenter = _harness.Dialogs });
        Entry entry = Shown(host);
        _harness.Ui.Run(() => entry.Text = Typed);

        Choose(0);

        _harness.Ui.Run(() => entry.Text).ShouldBeNullOrEmpty();
    }

    [Fact]
    public async Task What_is_typed_reaches_the_presenter_and_only_the_answer()
    {
        DialogHost host = _harness.Ui.Run(() => new DialogHost { Presenter = _harness.Dialogs });
        Task<DialogAnswer> answer = _harness.Ui.Run(() => _harness.Dialogs.AskAsync(TokenDialog()));
        Entry entry = _harness.Ui.Run(() => host.Field).ShouldNotBeNull();
        _harness.Ui.Run(() => entry.Text = Typed);

        Choose(1);

        DialogAnswer answered = await answer.WaitAsync(TestDispatcher.Patience, TestContext.Current.CancellationToken);
        answered.Field.ShouldNotBeNull().Reveal().ShouldBe(Typed);
    }
}
