using System.Windows.Input;

namespace Saffron.UI.Agents;

/// <summary>A chip after "Agents that carry it": an agent that carries the skill, or the dashed Add chip (feature 0012, section 7).</summary>
/// <param name="Command">What the Add chip does; null for an agent's chip.</param>
public sealed record CarrierChip(string Name, ICommand? Command)
{
    public bool IsAdd => Command is not null;
}

/// <summary>Draws an agent's chip or the Add chip.</summary>
public sealed class CarrierChipTemplates : DataTemplateSelector
{
    public DataTemplate? Agent { get; set; }

    public DataTemplate? Add { get; set; }

    protected override DataTemplate OnSelectTemplate(object item, BindableObject container) =>
        (item is CarrierChip { IsAdd: true } ? Add : Agent) ?? throw new InvalidOperationException("Both chip templates are set in the view.");
}
