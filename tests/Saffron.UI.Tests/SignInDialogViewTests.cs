using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Saffron.Contracts.Connections;
using Saffron.Contracts.Fakes;
using Saffron.Contracts.Input;
using Saffron.UI.Controls;
using Saffron.UI.Design;
using Saffron.UI.Settings;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0043, AC-10: how the dialog before a sign-in is drawn, and that Open in browser takes no press that was on its way when it came.</summary>
public sealed class SignInDialogViewTests
{
    private readonly ManualTimeProvider _time = new();
    private readonly TestKeyboard _keyboard = new();
    private readonly DialogPresenter _dialogs;
    private readonly DialogHost _host;

    public SignInDialogViewTests()
    {
        ManualDispatch.Begin();
        _dialogs = new DialogPresenter(_keyboard, _time);
        _host = new DialogHost { Presenter = _dialogs };
    }

    private Task<int> Show(ConnectionSignInQuestion question, bool isUsers = true, string called = "docs")
    {
        Task<int> answer = _dialogs.ShowAsync(SignInDialog.For(question, called, isUsers));
        for (int pass = 0; pass < 2; pass++)
        {
            ManualDispatch.Pump();
            LaidOut.Attach(_host);
            _ = ((IView)_host).Measure(Metrics.MinimumWindow.Width, Metrics.MinimumWindow.Height);
            ((IView)_host).Arrange(new Rect(0, 0, Metrics.MinimumWindow.Width, Metrics.MinimumWindow.Height));
            ManualDispatch.Pump();
        }

        return answer;
    }

    private Label[] Labels() => [.. ((IVisualTreeElement)_host).GetVisualTreeDescendants().OfType<Label>().Where(label => label.IsVisible && TextOf(label).Length > 0)];

    private static string TextOf(Label label) => label.FormattedText is { } formatted ? string.Concat(formatted.Spans.Select(span => span.Text)) : label.Text ?? string.Empty;

    private static bool IsIn(Element part, Element area)
    {
        for (Element? at = part; at is not null; at = at.Parent)
        {
            if (ReferenceEquals(at, area))
            {
                return true;
            }
        }

        return false;
    }

    private static ConnectionSignInQuestion Long => SignInRows.LongQuestion with { Scopes = [.. Enumerable.Range(0, 64).Select(at => new ConnectionSignInScope($"{at}<b>" + new string('x', 250), IsNew: at == 0))] };

    [Fact]
    public void Who_gets_the_access_and_the_buttons_never_scroll_away_however_much_is_asked_for()
    {
        _ = Show(Long);

        ScrollView area = _host.AddressArea.ShouldNotBeNull();
        Label who = Labels().Single(label => TextOf(label).Contains("will be able to act as you at", StringComparison.Ordinal));
        IsIn(who, area).ShouldBeFalse();
        _host.Buttons.ShouldAllBe(button => !IsIn(button, area));
        TextOf(Labels()[1]).ShouldBe(TextOf(who), "after the title it comes first");
        View box = ((IVisualTreeElement)_host).GetVisualTreeDescendants().OfType<Border>().First();
        ((IView)box).Measure(double.PositiveInfinity, double.PositiveInfinity).Height.ShouldBeLessThanOrEqualTo(Metrics.MinimumWindow.Height);
        Labels().ShouldContain(label => TextOf(label) == SignInSentences.MoreBelow && !IsIn(label, area));
    }

    /// <summary>Infosec B-1 and B-3, with the longest a host can be, three times.</summary>
    [Fact]
    public void The_longest_hosts_leave_the_warnings_the_buttons_and_the_details_in_the_smallest_window()
    {
        ConnectionSignInQuestion question = Fixtures.LongestSignInQuestion;
        question.Server.Host.Length.ShouldBe(253 + ":65535".Length);
        question.ServiceAddress.Length.ShouldBe(2_048);
        string called = ConnectionSentences.Called(new ConnectionRef("p1", Fixtures.LongestConnection), question.ProjectName);
        _ = Show(question, isUsers: false, called);

        ScrollView area = _host.AddressArea.ShouldNotBeNull();
        foreach (string words in (string[])[question.Server.Host, question.Service.Host, question.Page!.Host, SignInSentences.ChosenByProject])
        {
            Labels().ShouldContain(label => !IsIn(label, area) && TextOf(label).Contains(words, StringComparison.Ordinal));
        }

        View box = ((IVisualTreeElement)_host).GetVisualTreeDescendants().OfType<Border>().First();
        ((IView)box).Measure(double.PositiveInfinity, double.PositiveInfinity).Height.ShouldBeLessThanOrEqualTo(Metrics.MinimumWindow.Height);
        Labels()[0].LineBreakMode.ShouldBe(LineBreakMode.TailTruncation, "the title has one line");
        TextOf(Labels().First(label => IsIn(label, area))).ShouldBe(SignInSentences.Lasts);
        Labels().Where(label => !IsIn(label, area)).Skip(1).ShouldNotContain(label => TextOf(label).Contains(new string('W', 30), StringComparison.Ordinal), "the title apart");
        Labels().ShouldContain(label => IsIn(label, area) && TextOf(label) == called);
    }

    /// <summary>An address is the service's own text: under a label of Saffron's, from its host to its end, and in no sentence.</summary>
    [Fact]
    public void Both_addresses_are_drawn_whole_each_under_its_label()
    {
        ConnectionSignInQuestion question = Fixtures.LongestSignInQuestion;
        _ = Show(question, isUsers: false);

        ScrollView area = _host.AddressArea.ShouldNotBeNull();
        foreach ((string label, string address) in ((string, string)[])[(SignInSentences.LastTimeLabel, question.LastServiceAddress!), (SignInSentences.ThisTimeLabel, question.ServiceAddress)])
        {
            Label drawn = Labels().Single(one => TextOf(one).Contains(address, StringComparison.Ordinal));
            TextOf(drawn).ShouldBe(address);
            (drawn.LineBreakMode, drawn.TextType, drawn.MaxLines).ShouldBe((LineBreakMode.CharacterWrap, TextType.Text, -1));
            IsIn(drawn, area).ShouldBeTrue();
            TextOf(((Layout)drawn.Parent).Children.OfType<Label>().First()).ShouldBe(label);
        }
    }

    [Fact]
    public void Every_scope_is_drawn_whole_as_a_literal_and_never_as_markup()
    {
        ConnectionSignInQuestion question = Long;
        _ = Show(question);

        foreach (ConnectionSignInScope scope in question.Scopes)
        {
            Label label = Labels().Single(label => TextOf(label) == scope.Shown);
            (label.LineBreakMode, label.TextType, label.MaxLines).ShouldBe((LineBreakMode.CharacterWrap, TextType.Text, -1));
            label.StyleClass.ShouldContain(ControlClasses.NoHyphens);
        }
    }

    [Fact]
    public void A_short_one_has_no_word_of_more_below()
    {
        _ = Show(SignInRows.Question with { Scopes = [.. SignInRows.Question.Scopes.Take(1)] });

        Labels().ShouldNotContain(label => TextOf(label) == SignInSentences.MoreBelow);
        Labels().ShouldContain(label => TextOf(label) == SignInSentences.ScopesTitle(1));
    }

    [Fact]
    public void The_keys_scroll_what_does_not_fit()
    {
        _ = Show(Long);
        ScrollView area = _host.AddressArea.ShouldNotBeNull();
        double at = 0;
        area.ScrollToRequested += (_, asked) => ((IScrollView)area).VerticalOffset = at = asked.ScrollY;

        _keyboard.Press(new KeyChord(KeyModifiers.None, KeyboardStop.End)).ShouldBeTrue();
        ManualDispatch.Pump();

        at.ShouldBe(area.ContentSize.Height - area.Height);
        at.ShouldBeGreaterThan(0);
    }

    [Theory]
    [InlineData(SignInDialog.OpenButton)]
    [InlineData(SignInDialog.ClientIdButton)]
    public async Task A_press_that_was_on_its_way_when_it_came_answers_nothing(int button)
    {
        Task<int> answer = Show(SignInRows.Question);

        ((IButtonController)_host.Buttons[button]).SendClicked();
        _dialogs.Current.ShouldNotBeNull();

        _time.Advance(CardPointerGuard.Length);
        ((IButtonController)_host.Buttons[button]).SendClicked();
        (await answer).ShouldBe(button);
    }
}
