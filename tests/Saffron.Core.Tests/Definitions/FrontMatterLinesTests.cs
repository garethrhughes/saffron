using Saffron.Core.Definitions;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Definitions;

/// <summary>Feature 0012, sections 6 to 8: one line of a front matter rewritten, the rest of the file left as it was.</summary>
public sealed class FrontMatterLinesTests
{
    [Fact]
    public void A_key_is_replaced_in_place()
    {
        FrontMatterLines.Set("---\nname: caveman\ndescription: Talk less.\n---\n\nBody.\n", "name", "caveman-copy")
            .ShouldBe("---\nname: caveman-copy\ndescription: Talk less.\n---\n\nBody.\n");
    }

    [Fact]
    public void A_missing_key_is_added_before_the_closing_fence()
    {
        FrontMatterLines.Set("---\nname: caveman\n---\nBody.\n", "scripts", "run").ShouldBe("---\nname: caveman\nscripts: run\n---\nBody.\n");
    }

    [Fact]
    public void A_key_in_the_body_is_not_touched()
    {
        FrontMatterLines.Set("---\nname: a\n---\nname: not this\n", "name", "b").ShouldBe("---\nname: b\n---\nname: not this\n");
    }

    [Fact]
    public void A_file_without_front_matter_is_not_rewritten()
    {
        FrontMatterLines.Set("name: a\n", "name", "b").ShouldBeNull();
    }

    [Fact]
    public void A_key_whose_value_runs_on_to_more_lines_is_not_rewritten()
    {
        FrontMatterLines.Set("---\nname: a\ndescription: >\n  folded\n---\nB\n", "description", "x").ShouldBeNull();
    }

    [Fact]
    public void Windows_line_endings_are_kept()
    {
        FrontMatterLines.Set("---\r\nname: a\r\n---\r\nB\r\n", "name", "b").ShouldBe("---\r\nname: b\r\n---\r\nB\r\n");
    }

    [Fact]
    public void A_flow_list_gains_the_item()
    {
        FrontMatterLines.AddToList("---\nname: d\nskills: [ci-local]\n---\nB\n", "skills", "caveman").ShouldBe("---\nname: d\nskills: [ci-local, caveman]\n---\nB\n");
    }

    [Fact]
    public void An_empty_flow_list_gains_the_item()
    {
        FrontMatterLines.AddToList("---\nname: d\nskills: []\n---\nB\n", "skills", "caveman").ShouldBe("---\nname: d\nskills: [caveman]\n---\nB\n");
    }

    [Fact]
    public void A_block_list_gains_a_line_with_the_same_indent()
    {
        FrontMatterLines.AddToList("---\nname: d\nskills:\n  - ci-local\ntools: [Read]\n---\nB\n", "skills", "caveman")
            .ShouldBe("---\nname: d\nskills:\n  - ci-local\n  - caveman\ntools: [Read]\n---\nB\n");
    }

    [Fact]
    public void No_list_becomes_a_flow_list_of_one()
    {
        FrontMatterLines.AddToList("---\nname: d\n---\nB\n", "skills", "caveman").ShouldBe("---\nname: d\nskills: [caveman]\n---\nB\n");
    }

    [Fact]
    public void A_list_in_another_shape_is_not_rewritten()
    {
        FrontMatterLines.AddToList("---\nname: d\nskills: ci-local\n---\nB\n", "skills", "caveman").ShouldBeNull();
    }
}
