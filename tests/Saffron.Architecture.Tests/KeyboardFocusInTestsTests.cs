using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.Architecture.Tests;

/// <summary>
/// Which button has the keyboard is one value for the process (<c>ContentButton.KeyboardFocused</c>). A test that sets it runs in the collection that runs alone and clears it after
/// itself: one that didn't made tests of another class fail or pass by the order the classes ran in, which differs with the folder the tests are built in.
/// </summary>
public sealed class KeyboardFocusInTestsTests
{
    [Fact]
    public void Every_test_class_that_gives_a_button_the_keyboard_runs_alone_and_clears_it()
    {
        string[] setting = [.. Directory.EnumerateFiles(RepositoryRoot.Combine("tests", "Saffron.UI.Tests"), "*.cs", SearchOption.AllDirectories)
            .Where(static file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(static file => File.ReadAllText(file).Contains(".SetKeyboardFocus(", StringComparison.Ordinal) && Path.GetFileName(file) != "KeyboardState.cs")];

        setting.Length.ShouldBeGreaterThan(5);
        setting.Where(static file => File.ReadAllText(file) is var text
                && !(text.Contains("[Collection(nameof(KeyboardStopTests))]", StringComparison.Ordinal) && text.Contains("KeyboardState.Reset();", StringComparison.Ordinal)))
            .Select(Path.GetFileName).Order(StringComparer.Ordinal).ShouldBeEmpty();
    }
}
