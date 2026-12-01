using System.Xml.Linq;
using Saffron.Testing;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>
/// The top bar's app mark as drawn in ShellPage.xaml, against section 8 of the top-bar delta: the petal path
/// three times (side, side, centre on top) and the threads last, in the 19 by 19 box.
/// </summary>
public sealed class ShellMarkTests
{
    private static readonly XNamespace Maui = "http://schemas.microsoft.com/dotnet/2021/maui";
    private static readonly XNamespace Controls = "clr-namespace:Saffron.UI.Controls";
    private static readonly XNamespace Design = "clr-namespace:Saffron.UI.Design";

    private static readonly XElement Mark = XDocument.Load(RepositoryRoot.Combine("src", "Saffron.UI", "Shell", "ShellPage.xaml"))
        .Descendants(Maui + "Grid")
        .Single(grid => (string?)grid.Attribute(Design + "DesignId.Id") == "svg:Saffron mark");

    private static string Static(string member) => "{x:Static " + member + "}";

    [Fact]
    public void The_mark_keeps_the_old_19_by_19_box_and_is_hidden_from_assistive_tech()
    {
        Mark.Attribute("WidthRequest")!.Value.ShouldBe(Static("d:Metrics+TopBar.MarkSize"));
        Mark.Attribute("HeightRequest")!.Value.ShouldBe(Static("d:Metrics+TopBar.MarkSize"));
        Mark.Attribute("SemanticProperties.Description").ShouldBeNull();
        Mark.Attribute("AutomationProperties.IsInAccessibleTree")!.Value.ShouldBe("False");
    }

    [Fact]
    public void The_petal_is_drawn_three_times_side_side_then_centre_on_top()
    {
        XElement[] paths = [.. Mark.Elements(Maui + "Path")];

        paths.Length.ShouldBe(4);
        paths.Take(3).Select(path => path.Attribute(Controls + "Icon.Data")!.Value)
            .ShouldAllBe(data => data == Static("c:IconPaths.CrocusPetal"));
        paths.Take(3).Select(path => path.Attribute(Controls + "Icon.Rotation")?.Value)
            .ShouldBe(["-30", Static("d:Metrics+TopBar.MarkSidePetalRotation"), null]);
        paths.Take(3).Select(path => path.Attribute("Fill")!.Value).ShouldBe(
        [
            "{DynamicResource Color.MarkPetalSide}",
            "{DynamicResource Color.MarkPetalSide}",
            "{DynamicResource Color.MarkPetalCentre}",
        ]);
    }

    [Fact]
    public void The_side_petals_turn_about_the_base_of_the_flower()
    {
        foreach (XElement petal in Mark.Elements(Maui + "Path").Take(2))
        {
            petal.Attribute(Controls + "Icon.PivotX")!.Value.ShouldBe(Static("d:Metrics+TopBar.MarkPivotX"));
            petal.Attribute(Controls + "Icon.PivotY")!.Value.ShouldBe(Static("d:Metrics+TopBar.MarkPivotY"));
            petal.Attribute(Controls + "Icon.Filled")!.Value.ShouldBe("True");
        }
    }

    [Fact]
    public void The_threads_are_three_lines_stroked_3_5_with_round_caps_in_the_shared_gold()
    {
        XElement threads = Mark.Elements(Maui + "Path").Last();

        threads.Attribute(Controls + "Icon.Data")!.Value.ShouldBe(Static("c:IconPaths.CrocusThreads"));
        threads.Attribute(Controls + "Icon.StrokeWidth")!.Value.ShouldBe(Static("d:Metrics+TopBar.MarkThreadStroke"));
        threads.Attribute("Stroke")!.Value.ShouldBe("{DynamicResource Color.SaffronGold}");
        threads.Attribute(Controls + "Icon.Filled").ShouldBeNull();
    }

    [Fact]
    public void Every_part_of_the_mark_uses_the_64_grid_at_19_px()
    {
        foreach (XElement path in Mark.Elements(Maui + "Path"))
        {
            path.Attribute(Controls + "Icon.ViewBox")!.Value.ShouldBe(Static("d:Metrics+TopBar.MarkViewBox"));
            path.Attribute(Controls + "Icon.Size")!.Value.ShouldBe(Static("d:Metrics+TopBar.MarkSize"));
        }
    }

    [Fact]
    public void The_pill_diamond_is_the_attention_role_not_the_brand_gold()
    {
        XDocument.Load(RepositoryRoot.Combine("src", "Saffron.UI", "Shell", "ShellPage.xaml"))
            .Descendants(Maui + "Rectangle").Single()
            .Attribute("Fill")!.Value.ShouldBe("{DynamicResource Color.AttentionBar}");
    }
}
