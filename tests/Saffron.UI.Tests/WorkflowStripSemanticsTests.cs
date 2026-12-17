using System.Xml.Linq;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// Feature 0018, AC-4 (StagesDetails: the strip's <c>aria-label="Workflow"</c>), as WorkflowStripView.xaml draws it. On the
/// GTK 4 backend a layout (Grid, stack) has the <c>generic</c> role, which cannot be named; only a content view or a border
/// the UI puts in the accessible tree becomes a named group (gap 28, <c>GenericContainersHaveNoAccessibleName</c>). The live
/// run of 2026-12-17 found no group "Workflow" while the strip's name sat on its row's Grid.
/// </summary>
public sealed class WorkflowStripSemanticsTests
{
    private static readonly XElement Strip = XDocument.Load(RepositoryRoot.Combine("src", "Saffron.UI", "Threads", "WorkflowStripView.xaml")).Root!;

    // The pills' names are inside the template; the strip's own is outside it.
    [Fact]
    public void The_strips_name_Workflow_sits_on_a_container_the_linux_backend_can_name()
    {
        XElement named = Strip.DescendantsAndSelf()
            .Where(element => !element.Ancestors().Any(ancestor => ancestor.Name.LocalName == "DataTemplate"))
            .Single(element => (string?)element.Attribute("SemanticProperties.Description") == "{Binding AccessibleName}");

        named.ShouldSatisfyAllConditions(
            () => named.Name.LocalName.ShouldBeOneOf("ContentView", "Border"),
            () => ((string?)named.Attribute("AutomationProperties.IsInAccessibleTree")).ShouldBe("True"));
    }
}
