using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Design.Generated;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>A refusal in its parts (CommitMessages, DQ-277, DQ-278, DQ-220).</summary>
public sealed class RefusalViewTests
{
    private static RefusalView Shown(RefusalText? refusal)
    {
        RefusalView view = new() { Refusal = refusal };
        Themes.Apply(new ContentView { Content = view }.Resources, SaffronPalette.Dark);
        return view;
    }

    [Fact]
    public void A_long_refusal_shows_what_happened_the_setting_and_what_to_do_with_why_folded()
    {
        RefusalView view = Shown(new RefusalText("Nothing was committed.", "Move it.", "It is in the project.") { Setting = "filter.x.clean" });

        (view.What.Text, view.Setting.Text, view.Do.Text, view.Why.IsVisible).ShouldBe(("Nothing was committed.", "filter.x.clean", "Move it.", false));
        view.WhyButton.Activate();
        (view.Why.IsVisible, view.Why.Text, SemanticProperties.GetDescription(view.WhyButton)).ShouldBe((true, "It is in the project.", "Why, open"));
        view.WhyButton.Activate();
        (view.Why.IsVisible, SemanticProperties.GetDescription(view.WhyButton)).ShouldBe((false, "Why, closed"));
    }

    [Fact]
    public void A_short_refusal_is_the_first_part_alone_and_no_refusal_is_nothing()
    {
        RefusalView view = Shown(new RefusalText("Write a message to commit."));

        (view.IsVisible, view.Setting.IsVisible, view.Do.IsVisible, view.WhyButton.IsVisible, view.ActionButton.IsVisible).ShouldBe((true, false, false, false, false));
        Shown(null).IsVisible.ShouldBeFalse();
    }

    [Fact]
    public void A_literal_in_what_to_do_is_monospaced_and_the_sentence_is_whole_for_a_reader()
    {
        RefusalView view = Shown(new RefusalText("Nothing was pushed.", [new("They would go to "), new("lfs.example.org", DialogRunStyle.Mono), new(".")], IsWarning: true));

        view.Do.FormattedText.Spans.Select(span => (span.Text, span.FontFamily == Fonts.GeistMono400)).ShouldBe([("They would go to ", false), ("lfs.example.org", true), (".", false)]);
        SemanticProperties.GetDescription(view.Do).ShouldBe("They would go to lfs.example.org.");
    }

    [Fact]
    public void Another_refusal_folds_why_again()
    {
        RefusalView view = Shown(new RefusalText("One.", why: "Because."));
        view.WhyButton.Activate();

        view.Refusal = new RefusalText("Two.", why: "Since.");

        (view.Why.IsVisible, view.Why.Text).ShouldBe((false, "Since."));
    }

    [Fact]
    public void Its_button_shows_only_with_words_and_takes_its_command()
    {
        int pressed = 0;
        RefusalView view = Shown(new RefusalText("Nothing was committed."));
        view.ActionCommand = new RelayCommand(() => pressed++);
        view.ActionText = "Commit without hooks";

        view.ActionButton.Command!.Execute(null);
        view.IsActionEnabled = false;

        (view.ActionButton.IsVisible, SemanticProperties.GetDescription(view.ActionButton), view.ActionButton.IsEnabled, pressed).ShouldBe((true, "Commit without hooks", false, 1));
        view.ActionButton.Content.ShouldNotBeNull().ShouldBeOfType<Border>().Content.ShouldNotBeNull().ShouldBeOfType<Label>().Text.ShouldBe("Commit without hooks");
    }
}
