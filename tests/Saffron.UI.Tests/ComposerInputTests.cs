using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Handlers;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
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

    static ComposerInputTests() => PopoverHeightTests.Prepare();

    public void Dispose() => _harness.Dispose();

    private (Editor Editor, ScrollView Scroll) Input(ComposerForm form)
    {
        ComposerViewModel composer = new(form, _harness.Providers, text =>
        {
            _submitted.Add(text);
            return Task.CompletedTask;
        }, () => { });
        Editor editor = new() { BindingContext = composer };
        ScrollView scroll = new() { Content = editor };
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

    [Theory]
    [InlineData(ComposerForm.Reply, 123.8)]
    [InlineData(ComposerForm.NewThread, 138.4)]
    public void Past_six_lines_the_input_stops_growing_and_says_the_text_no_longer_fits(ComposerForm form, double sixLines)
    {
        (Editor editor, ScrollView scroll) = Input(form);

        ComposerView.ApplyNaturalHeight(editor, 180).ShouldBeFalse();

        scroll.HeightRequest.ShouldBe(sixLines);
    }

    /// <summary>Six lines at the frame's line height and the form's own inset fit, or the sixth is cut (issue #83).</summary>
    [Theory]
    [InlineData(ComposerForm.Reply, TextStyles.ReplyInputLineHeight, Metrics.Composer.ReplyInputInsetVertical)]
    [InlineData(ComposerForm.NewThread, TextStyles.NewThreadInputLineHeight, Metrics.Composer.NewThreadInputInsetVertical)]
    public void Six_lines_of_a_forms_text_fit_in_its_input(ComposerForm form, double lineHeight, double inset)
    {
        const int Lines = 6;
        ComposerView.MaximumInputHeight(form).ShouldBe((Lines * lineHeight * TextStyles.ComposerInputSize) + (2 * inset), 0.001);
    }

    [Theory]
    [InlineData(ComposerForm.Reply, ControlClasses.ReplyInput)]
    [InlineData(ComposerForm.NewThread, ControlClasses.NewThreadInput)]
    public void The_input_scrolls_itself_and_has_its_forms_look(ComposerForm form, string look)
    {
        ComposerViewModel composer = new(form, _harness.Providers, _ => Task.CompletedTask, () => { });
        ComposerView view = _harness.Ui.Run(() => new ComposerView { BindingContext = composer });
        Editor input = (Editor)view.FindByName("Input");

        input.Parent.ShouldBeSameAs(view.FindByName("InputScroll"), "with anything between them GTK doesn't keep the caret in view");
        ControlClasses.GetClass(input).ShouldBe(look);
    }

    /// <summary>
    /// Issue #83: the platform asks the editor for its height again at each change of the text, at the width it has. With MAUI's default for
    /// <see cref="Editor.AutoSize"/> it is given the first answer again and the box stays as it was.
    /// </summary>
    [Fact]
    public void The_input_is_measured_again_when_its_text_has_changed()
    {
        Editor input = _harness.Ui.Run(() => (Editor)new ComposerView().FindByName("Input"));
        MeasuredAs platform = new() { Natural = 22 };
        LaidOut.Attach(input, platform);
        IView view = input;
        view.Measure(300, double.PositiveInfinity).Height.ShouldBe(22);
        view.Arrange(new Rect(0, 0, 300, 22));

        platform.Natural = 62;

        view.Measure(300, double.PositiveInfinity).Height.ShouldBe(62);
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

    /// <summary>A platform's editor that needs the height it is told to.</summary>
    private sealed class MeasuredAs() : ViewHandler<IEditor, object>(ViewMapper)
    {
        public double Natural { get; set; }

        public override Size GetDesiredSize(double widthConstraint, double heightConstraint) => new(widthConstraint, Natural);

        public override void PlatformArrange(Rect frame)
        {
        }

        protected override object CreatePlatformView() => new();
    }
}
