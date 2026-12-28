using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Saffron.UI.Controls;
using Saffron.UI.Selecting;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests.Selecting;

/// <summary>
/// Feature 0048, AC-25: no label selects by itself. GTK writes what such a one has selected to the primary selection at once, also what Saffron never lets a selection hold, and no
/// rule of Saffron's sees it. A label that is in no place's rows is just not selectable.
/// </summary>
public sealed partial class OwnSelectionGuardTests
{
    // Where the desktop's own selection may be named, and why.
    private static readonly string[] Named =
    [
        // The handler that turns it off; what it does for a label that is no part is for its own tests.
        "src/Saffron.Platform.Linux/Corrections/LabelHasNoTextSelection.cs",
    ];

    [GeneratedRegex(@"SetSelectable\s*\((?!\s*false\b)|\bSelectable\s*=(?!=)\s*(?!false\b|new SelectablePlace\b|PlaceFor\b)\S|SelectRegion\s*\(|IsTextSelectionEnabled|new\s+(?:Gtk\.)?TextView\b|\bTextView\.New\w*\(")]
    private static partial Regex OwnSelection { get; }

    [Fact]
    public void A_selectable_label_is_always_part_of_its_places_selection()
    {
        new SelectableLabel().IsPartOfSelection.ShouldBeTrue();
        typeof(SelectableLabel).GetProperty(nameof(SelectableLabel.IsPartOfSelection), BindingFlags.Public | BindingFlags.Instance)!.CanWrite.ShouldBeFalse();
    }

    [Fact]
    public void Nothing_else_asks_the_desktop_for_a_selection_of_its_own()
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", ".."));
        string[] sources = [.. Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(static file => Path.GetExtension(file) is ".cs" or ".xaml")
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(static file => !file.Contains("/obj/", StringComparison.Ordinal) && !file.Contains("/bin/", StringComparison.Ordinal))];
        sources.Length.ShouldBeGreaterThan(500);

        string[] found = [.. sources.Where(file => OwnSelection.IsMatch(File.ReadAllText(Path.Combine(root, file))))];

        found.ShouldBe(Named, ignoreOrder: true);
    }

    [Theory]
    [InlineData("label.Selectable = isOn;", true)]
    [InlineData("label.Selectable=true;", true)]
    [InlineData("new Gtk.Label { Selectable = true }", true)]
    [InlineData("label.SetSelectable(isOn);", true)]
    [InlineData("label.SelectRegion (0, 1);", true)]
    [InlineData("var view = new Gtk.TextView();", true)]
    [InlineData("Gtk.TextView.New()", true)]
    [InlineData("label.Selectable = false;", false)]
    [InlineData("label.SetSelectable(false);", false)]
    [InlineData("if (label.Selectable == isOn)", false)]
    [InlineData("Selectable = new SelectablePlace(Selection);", false)]
    public void The_guard_sees_each_way_to_ask(string source, bool isAsking) => OwnSelection.IsMatch(source).ShouldBe(isAsking);

    /// <summary>
    /// AC-21: a value that Show shows stands on the page of an imported connection, and no page of Settings has a selection. One that gets one needs a test that such a value
    /// is in no part of it.
    /// </summary>
    [Fact]
    public void No_page_of_Settings_has_a_selection()
    {
        string settings = Path.Combine(Path.GetDirectoryName(Here())!, "..", "..", "..", "src", "Saffron.UI", "Settings");
        string[] sources = [.. Directory.EnumerateFiles(settings, "*.*", SearchOption.AllDirectories).Select(File.ReadAllText)];

        sources.ShouldContain(static source => source.Contains("ConnectionSentences.ShowIt", StringComparison.Ordinal));
        sources.ShouldAllBe(static source => !source.Contains("SelectableLabel", StringComparison.Ordinal) && !source.Contains("TextSurface", StringComparison.Ordinal)
            && !source.Contains("SelectablePlace", StringComparison.Ordinal));
    }

    /// <summary>AC-8a and AC-25: a record prints all it has, so one that has text says its own name instead.</summary>
    [Fact]
    public void No_record_of_a_selection_prints_text()
    {
        Type[] records = [.. typeof(ThreadSelection).Assembly.GetTypes().Where(static type => type.Namespace == typeof(ThreadSelection).Namespace && type.GetMethod("<Clone>$") is not null || IsRecordStruct(type))];
        records.Length.ShouldBeGreaterThan(5);

        string[] printing = [.. records.Where(HoldsText).Where(static type => type.GetMethod(nameof(ToString), Type.EmptyTypes)!.IsDefined(typeof(CompilerGeneratedAttribute))).Select(static type => type.Name)];

        printing.ShouldBeEmpty();
    }

    /// <summary>What a dialog and a file are given to say, by a canary in each.</summary>
    [Fact]
    public void No_record_of_a_dialogs_words_prints_them()
    {
        const string canary = "s3cret";
        FileLine line = new(canary);
        object[] all =
        [
            line, new FileLineRow(line), new DialogRun(canary), new DialogLink(canary, canary, canary), DialogText.Of(canary), DialogDetail.Fact(canary, canary), DialogDetail.Heading(canary),
            DialogDetail.Literal(canary, canary), DialogDetail.Warning(canary), new DialogDetails([DialogDetail.Warning(canary)], canary),
        ];

        all.ShouldAllBe(one => !one.ToString()!.Contains(canary, StringComparison.Ordinal));
    }

    private static bool IsRecordStruct(Type type) => type is { IsValueType: true, Namespace: "Saffron.UI.Selecting" }
        && type.GetMethod("PrintMembers", BindingFlags.NonPublic | BindingFlags.Instance) is not null;

    private static bool HoldsText(Type type) => type.GetFields(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance).Select(static field => field.FieldType)
        .Any(static held => held == typeof(string) || held.IsAssignableTo(typeof(System.Collections.IEnumerable)));

    private static string Here([CallerFilePath] string file = "") => file;
}
