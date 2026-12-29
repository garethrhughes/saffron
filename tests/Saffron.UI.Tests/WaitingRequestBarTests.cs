using Saffron.Contracts.Fakes;
using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Tests.Support;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>Feature 0050, AC-6a: the button of the bar over the whole window, pressed by key.</summary>
[Collection(nameof(KeyboardStopTests))]
public sealed class WaitingRequestBarTests : IDisposable
{
    private readonly Harness _harness = new(Fixtures.Create(Fixtures.ThreadWithChanges)!);
    private readonly ThreadViewModel _thread;
    private readonly List<string> _said = [];

    static WaitingRequestBarTests() => PopoverHeightTests.Prepare();

    public WaitingRequestBarTests()
    {
        ManualDispatch.Begin();
        _thread = new ThreadViewModel(_harness.Services, Fixtures.MainThread);
    }

    public void Dispose()
    {
        KeyboardFocus.LeaveInPlatform = null;
        _thread.Dispose();
        _harness.Dispose();
    }

    private async Task<ContentButton> ShownAsync()
    {
        _harness.Ui.Post(() => _thread.Activate());
        await _harness.Ui.Until(() => _thread.Title.Length > 0);
        ApprovalCard card = new(5, 4, "run", ToolKind.Command, "npm install", null, "Every command asks first in this thread.", ApprovalOfferKind.Exact, null, 0);
        _harness.Ui.Post(() => _thread.Apply(new ThreadDeltaBatch([new ApprovalChanged(card)])));
        _harness.Ui.Post(() => _thread.ToggleWholeWindowCommand.Execute(null));
        return _harness.Ui.Run(() =>
        {
            _thread.Terminal.WaitingAsked += byKey => _said.Add("asked " + byKey);
            KeyboardFocus.LeaveInPlatform = () => _said.Add("left, whole " + _thread.IsWholeWindow);
            return (ContentButton)new WaitingRequestBar { BindingContext = _thread }.FindByName("ShowIt");
        });
    }

    private void Press(ContentButton button, bool held) => _harness.Ui.Run(() =>
    {
        _harness.Keyboard.IsRepeat = held;
        button.BeginKeyboardPress();
        button.ActivateFromKeyboard();
        return 0;
    });

    [Fact]
    public async Task Enter_held_since_something_else_had_it_is_no_press_on_show_it()
    {
        ContentButton button = await ShownAsync();

        Press(button, held: true);
        _harness.Ui.Run(() => _thread.IsWholeWindow).ShouldBeTrue();
        _said.ShouldBeEmpty();

        Press(button, held: false);
        _harness.Ui.Run(() => _thread.IsWholeWindow).ShouldBeFalse();
    }

    /// <summary>Hidden while it has the keyboard, a platform gives that to the next button in the window, and Enter still held pressed it: another thread came.</summary>
    [Fact]
    public async Task Show_it_lets_go_of_the_keyboard_before_it_goes_away()
    {
        ContentButton button = await ShownAsync();

        Press(button, held: false);

        _said.ShouldBe(["left, whole True", "asked True"]);
    }

    [Fact]
    public async Task Pressed_with_the_pointer_it_moves_no_keyboard()
    {
        ContentButton button = await ShownAsync();

        _harness.Ui.Run(() => { button.Activate(); return 0; });

        _said.ShouldBe(["asked False"]);
    }
}
