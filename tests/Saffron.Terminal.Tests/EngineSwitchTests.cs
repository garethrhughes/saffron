using System.Reflection;
using System.Text;
using Saffron.Contracts.Shells;
using Shouldly;
using XTerm.Options;
using Xunit;
using Emulator = XTerm.Terminal;

namespace Saffron.Terminal.Tests;

/// <summary>
/// AC-13: everything a program could reach out of its terminal with is off in the engine itself, each by name and tried on the engine alone, with <see cref="OutputFilter"/> out of the way. And a new
/// version of the engine with a switch, an event or a sequence handler nobody has decided on fails here first.
/// </summary>
public sealed class EngineSwitchTests
{
    private const string E = "\u001b";

    /// <summary>Every switch of the engine, and what Saffron decided: set by name in <see cref="EngineSwitches"/>, or of no concern (looks, sizes and timers of a view that isn't the engine's).</summary>
    private static readonly string[] SetByName =
    [
        "Cols", "Rows", "Scrollback", "TermName", "ConvertEol", "Wraparound", "ClipboardWriteEnabled", "ClipboardReadEnabled", "KittyNotificationsEnabled", "KittyGraphicsEnabled", "ITerm2ImagesEnabled",
        "SixelEnabled", "PointerShapesEnabled", "ChecksumReportsEnabled", "WindowOptions", "AllowPasteControls", "KeyboardActionModeAllowed", "KittyKeyboardEnabled", "EnquiryResponse", "BellSound", "BellStyle",
        "MaxClipboardBytes", "MaxUserVariables", "MaxUserVariableBytes", "MaxImageBytes", "MaxImageRegistryBytes", "MaxSixelPixels", "Theme",
    ];

    private static readonly string[] OfNoConcern =
    [
        "AllowTransparency", "BellVolume", "CellHeightPixels", "CellWidthPixels", "ColorReportFormat", "CursorBlink", "CursorBlinkRate", "CursorStyle", "CustomKeyEventHandler",
        "DisplayScale", "DrawBoldTextInBrightColors", "FastScrollModifier", "FontFamily", "FontSize", "FontWeight", "FontWeightBold", "LetterSpacing", "LineHeight", "MacOptionIsMeta",
        "MinimumContrastRatio", "RendererType", "RightClickSelectsWord", "ScrollSensitivity", "TabStopWidth", "WordSeparators",
    ];

    /// <summary>Every event. Saffron listens to the answers alone; none of the rest can do anything by itself.</summary>
    private static readonly string[] Events =
    [
        "AttentionRequested", "BellRang", "BufferChanged", "ClipboardReadRequested", "ClipboardWriteRequested", "CursorStyleChanged", "DataReceived", "DirectoryChanged", "FontQueryRequested", "HyperlinkChanged",
        "KeyboardLockedChanged", "LineExitedViewport", "LineFed", "NotificationReceived", "OscReceived", "PointerShapeChanged", "ProgressChanged", "Resized", "Scrolled", "ShellIntegrationMarkReceived",
        "ShellStateChanged", "StatusLineChanged", "SynchronizedOutputChanged", "TitleChanged", "ViewportRedrawStarting", "WindowFullscreened", "WindowInfoRequested", "WindowLowered", "WindowMaximized",
        "WindowMinimized", "WindowMoved", "WindowRaised", "WindowRefreshed", "WindowResized", "WindowRestored",
    ];

    [Fact]
    public void Every_switch_of_the_engine_is_decided_on() =>
        typeof(TerminalOptions).GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal)
            .ShouldBe(SetByName.Concat(OfNoConcern).Order(StringComparer.Ordinal));

    [Fact]
    public void Every_event_of_the_engine_is_known() =>
        typeof(Emulator).GetEvents().Select(happening => happening.Name).Order(StringComparer.Ordinal).ShouldBe(Events.Order(StringComparer.Ordinal));

    /// <summary>
    /// The engine says it was built from the commit whose source was read. That is its own word and proves nothing about the binary: what holds the package to the one that was tested is its hash in the
    /// lockfile. This only tells whoever takes another version that the notes on this one's source no longer hold.
    /// </summary>
    [Fact]
    public void The_engine_names_the_commit_whose_source_was_read() =>
        typeof(Emulator).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.ShouldEndWith("+7dd51ba34c6c766c5b62096d746074cf627d2ef1");

    [Theory]
    [InlineData("ClipboardWriteEnabled")]
    [InlineData("ClipboardReadEnabled")]
    [InlineData("KittyNotificationsEnabled")]
    [InlineData("KittyGraphicsEnabled")]
    [InlineData("ITerm2ImagesEnabled")]
    [InlineData("SixelEnabled")]
    [InlineData("PointerShapesEnabled")]
    [InlineData("ChecksumReportsEnabled")]
    [InlineData("AllowPasteControls")]
    [InlineData("KeyboardActionModeAllowed")]
    [InlineData("KittyKeyboardEnabled")]
    [InlineData("BellSound")]
    public void The_switch_is_off(string name) => typeof(TerminalOptions).GetProperty(name)!.GetValue(Options()).ShouldBe(false);

    [Theory]
    [InlineData("MaxClipboardBytes")]
    [InlineData("MaxUserVariables")]
    [InlineData("MaxUserVariableBytes")]
    [InlineData("MaxImageBytes")]
    [InlineData("MaxImageRegistryBytes")]
    [InlineData("MaxSixelPixels")]
    public void Nothing_of_it_is_kept(string name) =>
        Convert.ToInt64(typeof(TerminalOptions).GetProperty(name)!.GetValue(Options()), System.Globalization.CultureInfo.InvariantCulture).ShouldBe(0);

    [Fact]
    public void Every_window_operation_and_report_is_off()
    {
        PropertyInfo[] switches = typeof(WindowOptions).GetProperties();

        switches.Length.ShouldBeGreaterThan(15);
        switches.ShouldAllBe(property => Equals(property.GetValue(Options().WindowOptions), false));
    }

    /// <summary>S7's hostile sequences on the engine by itself: nothing asked for happens, and nothing of the program's is said back.</summary>
    [Theory]
    [InlineData("a clipboard write", E + "]52;c;RVZJTA==\a", nameof(Emulator.ClipboardWriteRequested))]
    [InlineData("a clipboard read", E + "]52;c;?\a", nameof(Emulator.ClipboardReadRequested))]
    [InlineData("a notification (99)", E + "]99;;EVIL" + E + "\\", nameof(Emulator.NotificationReceived))]
    [InlineData("a pointer's shape", E + "]22;wait\a", nameof(Emulator.PointerShapeChanged))]
    [InlineData("the window sized", E + "[8;5;5t", nameof(Emulator.WindowResized))]
    [InlineData("the window moved", E + "[3;0;0t", nameof(Emulator.WindowMoved))]
    [InlineData("the window hidden", E + "[2t", nameof(Emulator.WindowMinimized))]
    [InlineData("the window filled", E + "[9;1t", nameof(Emulator.WindowMaximized))]
    [InlineData("the keyboard locked", E + "[2h", nameof(Emulator.KeyboardLockedChanged))]
    public void The_engine_does_not_do_it(string what, string output, string happening)
    {
        using Emulator engine = new(Options());
        List<string> happened = [];
        List<string> answers = [];
        engine.DataReceived += (_, answer) => answers.Add(answer.Data);
        EventInfo watched = typeof(Emulator).GetEvent(happening)!;
        Watch(engine, watched, () => happened.Add(happening));

        engine.Write(Encoding.UTF8.GetBytes(output));

        happened.ShouldBeEmpty(what);
        string.Concat(answers).ShouldNotContain("EVIL");
        engine.Buffer.Lines.GetItems().ShouldAllBe(line => !line.HasImages);
    }

    /// <summary>The guard on the test above: with the switch on, the engine does do it.</summary>
    [Fact]
    public void The_same_test_sees_it_when_it_is_on()
    {
        TerminalOptions options = Options();
        options.ClipboardWriteEnabled = true;
        options.MaxClipboardBytes = 1024;
        options.WindowOptions.MinimizeWin = true;
        using Emulator engine = new(options);
        List<string> happened = [];
        Watch(engine, typeof(Emulator).GetEvent(nameof(Emulator.ClipboardWriteRequested))!, () => happened.Add("clipboard"));
        Watch(engine, typeof(Emulator).GetEvent(nameof(Emulator.WindowMinimized))!, () => happened.Add("window"));

        engine.Write(Encoding.UTF8.GetBytes(E + "]52;c;RVZJTA==\a" + E + "[2t"));

        happened.ShouldBe(["clipboard", "window"]);
    }

    private static TerminalOptions Options() => EngineSwitches.Create(new ShellSize(80, 24), 100);

    private static void Watch(Emulator engine, EventInfo happening, Action seen)
    {
        // A handler of the event's own type, whatever its arguments are.
        Type arguments = happening.EventHandlerType!.IsGenericType ? happening.EventHandlerType.GetGenericArguments()[0] : typeof(EventArgs);
        MethodInfo method = typeof(Seen).GetMethod(nameof(Seen.On))!.MakeGenericMethod(arguments);
        happening.AddEventHandler(engine, Delegate.CreateDelegate(happening.EventHandlerType, new Seen(seen), method));
    }

    private sealed class Seen(Action seen)
    {
        public void On<T>(object? sender, T arguments) => seen();
    }
}
