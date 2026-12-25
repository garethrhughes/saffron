using Saffron.Platform.Linux.Input;
using Shouldly;
using Xunit;

namespace Saffron.Platform.Linux.Tests;

/// <summary>Infosec M-1 over the links: what waits for its paint is told after a whole frame, once.</summary>
public sealed class PaintedFramesTests
{
    private readonly PaintedFrames _frames = new();
    private int _told;

    [Fact]
    public void It_is_told_once_after_a_frame()
    {
        _frames.After(() => _told++);
        _frames.Began();
        _told.ShouldBe(0);
        _frames.Painted();
        _told.ShouldBe(1);

        _frames.Began();
        _frames.Painted();
        _told.ShouldBe(1);
    }

    /// <summary>That frame can have been laid out already, without it.</summary>
    [Fact]
    public void A_frame_under_way_is_not_its_frame()
    {
        _frames.Began();
        _frames.After(() => _told++);
        _frames.Painted();
        _told.ShouldBe(0);

        _frames.Began();
        _frames.Painted();
        _told.ShouldBe(1);
    }

    [Fact]
    public void One_asked_for_as_another_is_told_waits_for_the_next()
    {
        _frames.After(() => _frames.After(() => _told++));
        _frames.Began();
        _frames.Painted();
        _told.ShouldBe(0);

        _frames.Began();
        _frames.Painted();
        _told.ShouldBe(1);
    }
}
