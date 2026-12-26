using Saffron.Platform.Linux.Terminal;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests.Terminal;

public sealed class PaintedPictureTests
{
    private readonly PaintedPicture _picture = new();
    private readonly List<string> _failures = [];

    [Fact]
    public void The_view_is_told_once_that_a_picture_was_drawn()
    {
        _picture.Take().ShouldBe(AfterPaint.Nothing);

        _picture.Draw(() => true, _failures.Add);

        _picture.Take().ShouldBe(AfterPaint.Drawn);
        _picture.Take().ShouldBe(AfterPaint.Nothing);
        _failures.ShouldBeEmpty();
    }

    /// <summary>The view waits for it: without it the shell would stand still from then on.</summary>
    [Fact]
    public void The_view_is_told_also_when_drawing_threw()
    {
        _picture.Draw(() => throw new InvalidDataException("what the shell showed"), _failures.Add);

        _failures.ShouldBe([nameof(InvalidDataException)]);
        _picture.Take().ShouldBe(AfterPaint.Drawn);
    }

    [Fact]
    public void A_picture_made_in_part_is_drawn_again_before_the_view_is_told()
    {
        _picture.Draw(() => false, _failures.Add);
        _picture.Take().ShouldBe(AfterPaint.Again);

        _picture.Draw(() => true, _failures.Add);
        _picture.Take().ShouldBe(AfterPaint.Drawn);
    }

    [Fact]
    public void A_picture_that_was_left_tells_nobody()
    {
        _picture.Draw(() => true, _failures.Add);
        _picture.Forget();

        _picture.Take().ShouldBe(AfterPaint.Nothing);
    }
}
