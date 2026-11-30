using Microsoft.Maui.Controls;
using Saffron.Contracts.Input;
using Saffron.UI.Design;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>What the platform asks the composer's input: its height for a natural height, and what a key does.</summary>
public sealed class ComposerInputTests : IDisposable
{
    private readonly Harness _harness = new();
    private readonly List<string> _submitted = [];

    public void Dispose() => _harness.Dispose();

    private (Editor Editor, ScrollView Scroll) Input(ComposerForm form)
    {
        ComposerViewModel composer = new(form, new TestKeyboard(), _harness.Providers, text =>
        {
            _submitted.Add(text);
            return Task.CompletedTask;
        }, () => { });
        Editor editor = new() { BindingContext = composer };
        ScrollView scroll = new() { Content = new Grid { editor } };
        return (editor, scroll);
    }

    [Theory]
    [InlineData(ComposerForm.Reply, 10, 22.5)]
    [InlineData(ComposerForm.Reply, 62, 62)]
    [InlineData(ComposerForm.NewThread, 22, 68)]
    [InlineData(ComposerForm.NewThread, 102, 102)]
    public void The_input_is_as_tall_as_its_text_but_never_below_its_forms_minimum(ComposerForm form, double natural, double expected)
    {
        (Editor editor, ScrollView scroll) = Input(form);

        ComposerView.ApplyNaturalHeight(editor, natural).ShouldBeTrue();

        scroll.HeightRequest.ShouldBe(expected);
    }

    [Fact]
    public void Past_six_lines_the_input_stops_growing_and_says_the_text_no_longer_fits()
    {
        (Editor editor, ScrollView scroll) = Input(ComposerForm.Reply);

        ComposerView.ApplyNaturalHeight(editor, 180).ShouldBeFalse();

        scroll.HeightRequest.ShouldBe(Metrics.Composer.InputMaxHeight);
    }

    [Fact]
    public void A_key_in_the_input_goes_to_its_composer()
    {
        (Editor editor, _) = Input(ComposerForm.Reply);
        ((ComposerViewModel)editor.BindingContext).Text = "hello";

        ComposerView.HandleKey(editor, new KeyChord(KeyModifiers.Shift, KeyNames.Enter)).ShouldBeFalse();
        ComposerView.HandleKey(editor, ComposerViewModel.Enter).ShouldBeTrue();

        _submitted.ShouldBe(["hello"]);
    }

    [Fact]
    public void An_editor_that_is_not_a_composers_is_left_alone()
    {
        Editor stray = new();

        ComposerView.HandleKey(stray, ComposerViewModel.Enter).ShouldBeFalse();
        ComposerView.ApplyNaturalHeight(stray, 500).ShouldBeTrue();
    }
}
