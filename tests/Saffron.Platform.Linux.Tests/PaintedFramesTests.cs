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

    /// <summary>In a window where nothing moves the next frame comes only when it is asked for, and what was asked for during this one can have gone with it.</summary>
    [Fact]
    public void What_was_asked_for_during_a_frame_is_asked_for_again_after_it()
    {
        int requests = 0;
        _frames.Runs(() => requests++);
        _frames.Began();
        _frames.After(() => _told++);
        int during = requests;

        _frames.Painted();

        (_told, requests).ShouldBe((0, during + 1));
        _frames.Began();
        _frames.Painted();
        (_told, requests).ShouldBe((1, during + 1), "nothing waits any more");
    }

    [Fact]
    public void What_waited_for_a_frame_the_window_was_hidden_in_is_told_after_one_it_is_there_for()
    {
        int requests = 0;
        _frames.After(() => _told++);
        _frames.Began();
        _frames.Runs(null);

        _frames.Runs(() => requests++);
        (_told, requests).ShouldBe((0, 1));
        _frames.Began();
        _frames.Painted();

        _told.ShouldBe(1);
    }
}
