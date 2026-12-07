using Saffron.Contracts.Threads;
using Saffron.UI.Controls;
using Saffron.UI.Threads;
using Shouldly;
using Xunit;

namespace Saffron.UI.Tests;

/// <summary>The import cuts a description at the Agent Skills standard's 1,024 characters (500 until 2026-12-07; ADR 0049).</summary>
public sealed class ImportDescriptionLimitTests
{
    [Fact]
    public void A_cut_description_is_said_with_the_limit_of_1024_characters()
    {
        ImportPreview preview = new(
            "p1", "saffron", ImportTarget.Project, "app", ["developer"], [],
            [new ImportNotice(ImportNoticeKind.DescriptionShortened, "developer", "1024")],
            ConflictLines: 0,
            SharedSkill: null);

        ImportSentences.Findings(preview).Single(finding => finding.Mark == DialogFindingMark.Info).Names
            .ShouldBe(["1 description cut to 1,024 characters: developer"]);
    }
}
