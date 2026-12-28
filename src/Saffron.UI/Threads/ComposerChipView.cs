using Saffron.Contracts.Threads;

namespace Saffron.UI.Threads;

/// <summary>
/// A composer chip as drawn (DQ-20; States.dc.html, Chips): a chip with a choice is a bordered button with a chevron;
/// a chip with one choice is static, with no border and no chevron, in <c>text-secondary</c>, and is not a button.
/// </summary>
public sealed record ComposerChipView(string Id, string Label, bool IsLiteral, bool HasMenu) : Controls.IKeyboardRow
{
    object? Controls.IKeyboardRow.Place => Id;

    public bool IsStatic => !HasMenu;

    /// <summary>What pressing the chip does: opens its list. Null for a chip whose list is not built yet.</summary>
    public System.Windows.Input.ICommand? Command { get; init; }

    /// <summary>Icon path data drawn 12 px before the words: a chosen workflow's (DQ-124); null for none.</summary>
    public string? Icon { get; init; }

    public bool HasIcon => Icon is not null;

    /// <summary>A static chip drawn with its border showing: a chosen workflow's "per step" (DQ-124, WorkflowRows).</summary>
    public bool IsFramed { get; init; }

    /// <summary>The chip's tooltip; empty for none.</summary>
    public string Tooltip { get; init; } = string.Empty;

    /// <summary>The chip's accessible hint, for a static chip whose tooltip says what it means ("per step"); empty for none.</summary>
    public string AccessibleHint { get; init; } = string.Empty;

    /// <summary>The chip's accessible name: what it chooses, then the choice ("Agent, reviewer").</summary>
    public string AccessibleName => Id switch
    {
        ComposerChipIds.Agent => $"Agent, {Label}",
        ComposerChipIds.Model => $"Model, {Label}",
        _ => Label,
    };

    /// <summary>The frames' element id for a chip that is a button; a static chip is a span and has none.</summary>
    public string DesignId => HasMenu ? $"button:{Label}" : $"span:{Label}";

    /// <summary>The chip as the engine sent it, in words (DQ-20): no workflow reads "Single agent"; the permission mode is named.</summary>
    public static ComposerChipView Of(ComposerChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return new(chip.Id, ChipWords.LabelOf(chip), chip.IsLiteral, chip.HasMenu);
    }
}

/// <summary>Picks a chip's template: a button for a choice, static text for one choice (DQ-20).</summary>
public sealed class ComposerChipTemplates : Microsoft.Maui.Controls.DataTemplateSelector
{
    public Microsoft.Maui.Controls.DataTemplate? Choice { get; set; }

    public Microsoft.Maui.Controls.DataTemplate? Static { get; set; }

    protected override Microsoft.Maui.Controls.DataTemplate OnSelectTemplate(object item, Microsoft.Maui.Controls.BindableObject container) =>
        item is ComposerChipView { IsStatic: true } ? Static! : Choice!;
}

/// <summary>The words of the chips the engine sends as codes (DQ-20).</summary>
public static class ChipWords
{
    public const string SingleAgent = "Single agent";
    public const string AskBeforeCommands = "Ask before commands";

    public static string LabelOf(ComposerChip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        return chip switch
        {
            { Id: ComposerChipIds.Agent, HasMenu: false, Label: BuiltInAgent.Name } => SingleAgent,
            { Id: ComposerChipIds.Permissions, Label: PermissionModes.AskBeforeCommands } => AskBeforeCommands,
            _ => chip.Label,
        };
    }
}
