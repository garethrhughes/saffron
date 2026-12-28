using CommunityToolkit.Mvvm.Input;
using Microsoft.Maui.Controls;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Where the keyboard goes as a list closes, for every list (feature 0046). In the keyboard-focus collection: it sets how the platform tells and moves focus.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class PopoverFocusTests : IDisposable
{
    private readonly Harness _harness = new();
    private readonly List<View> _focused = [];
    private readonly Grid _host = new();
    private readonly ContentButton _button = new();
    private readonly Popover _popover = new();
    private View? _holder;

    static PopoverFocusTests() => PopoverHeightTests.Prepare();

    public PopoverFocusTests()
    {
        _host.Children.Add(_button);
        _host.Children.Add(_popover);
        _popover.Anchor = _button;
        KeyboardStop.FocusRequested = view =>
        {
            _focused.Add(view);
            _holder = view;
            return true;
        };
        KeyboardFocus.IsInPlatform = view => _holder is not null && (ReferenceEquals(view, _holder) || ((Microsoft.Maui.IVisualTreeElement)view).GetVisualTreeDescendants().Contains(_holder));
    }

    public void Dispose()
    {
        KeyboardFocus.IsInPlatform = null;
        KeyboardStop.Reset();
        _harness.Dispose();
    }

    [Fact]
    public void It_goes_back_to_the_button_the_list_belongs_to()
    {
        _popover.IsOpen = true;
        _holder = _popover;

        _popover.IsOpen = false;

        _focused.ShouldBe([_button]);
    }

    /// <summary>A choice that has moved it already, or a page that was left, has the last word.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void It_stays_where_it_is_once_it_left_the_list_or_the_page_is_gone(bool left)
    {
        _popover.IsOpen = true;
        _holder = left ? new ContentButton() : _popover;
        _host.IsVisible = left;

        _popover.IsOpen = false;

        _focused.ShouldBeEmpty();
    }

    /// <summary>A list beside something that takes no keyboard, or whose button was drawn anew: what had it when the list opened, or shows the same now.</summary>
    [Fact]
    public void Else_it_goes_back_to_what_had_it()
    {
        ContentButton opener = new();
        _host.Children.Add(opener);
        _popover.Anchor = new Grid();
        _holder = opener;
        _popover.IsOpen = true;
        _holder = _popover;

        _popover.IsOpen = false;

        _focused.ShouldBe([opener]);
    }

    /// <summary>Each thing the engine says of the thread makes the composer's chips anew: the button is the same one, so it keeps the keyboard, also when its words changed under a dialog.</summary>
    [Fact]
    public void A_chip_with_other_words_is_the_same_button_and_the_same_place()
    {
        ComposerViewModel composer = _harness.Ui.Run(() => new ComposerViewModel(ComposerForm.Reply, _harness.Services.Providers, _ => Task.CompletedTask, () => { }));
        ComposerView view = new() { BindingContext = composer };
        composer.Apply(new ComposerState(SendBlock.None, [Chip("Ask before commands")]) { Allowances = [ThreadAllowance.Reading] });
        ContentButton before = view.ChipButton(ComposerChipIds.Permissions).ShouldNotBeNull();
        _holder = before;
        KeyboardPlace place = KeyboardPlace.Around(view).ShouldNotBeNull();

        composer.Apply(new ComposerState(SendBlock.None, [Chip("Answered for you")]) { Allowances = [ThreadAllowance.Reading] });

        view.ChipButton(ComposerChipIds.Permissions).ShouldBeSameAs(before);
        place.Now.ShouldBeSameAs(before);
    }

    private static ComposerChip Chip(string label) => new(ComposerChipIds.Permissions, label, IsLiteral: false, HasMenu: false);
}
