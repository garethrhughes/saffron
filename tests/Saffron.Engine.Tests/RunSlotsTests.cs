using Saffron.Contracts.Threads;
using Saffron.Core.Threads;
using Shouldly;
using Xunit;

namespace Saffron.Engine.Tests;

/// <summary>Feature 0037, AC-1 (ADR 0077 points 1, 2, 3 and 5): the slots alone, with no engine around them.</summary>
public sealed class RunSlotsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private readonly RunSlots _slots;
    private int _cap = 2;
    private int _freed;
    private int _changed;

    public RunSlotsTests()
    {
        _slots = new RunSlots(() => _cap);
        _slots.Freed += () => _freed++;
        _slots.Changed += () => _changed++;
    }

    [Fact]
    public void Threads_take_the_slots_there_are_and_the_next_queues()
    {
        _slots.WouldQueue.ShouldBeFalse();
        Claim("a", 0).Took.ShouldBeTrue();
        _slots.WouldQueue.ShouldBeFalse();
        Claim("b", 1).Took.ShouldBeTrue();
        _slots.WouldQueue.ShouldBeTrue();

        Claim("c", 2).Took.ShouldBeFalse();

        _slots.Next().ShouldBeNull();
    }

    [Fact]
    public void A_new_thread_queues_behind_an_older_one_though_a_slot_is_free()
    {
        ThreadEntry working = Claim("a", 0).Thread;
        Claim("b", 1);
        ThreadEntry waiting = Claim("c", 2).Thread;
        working.State = ThreadState.Done;

        Claim("d", 3).Took.ShouldBeFalse();

        _slots.Next().ShouldBeSameAs(waiting);
        _slots.WouldQueue.ShouldBeTrue();
        _slots.Claim(waiting).ShouldBeTrue();
        _slots.Next().ShouldBeNull();
    }

    [Fact]
    public void The_queue_is_by_when_a_thread_was_made_then_by_its_id()
    {
        _cap = 0;
        ThreadEntry[] made = [Claim("d", 5).Thread, Claim("b", 3).Thread, Claim("a", 3).Thread, Claim("c", 1).Thread];
        _cap = 9;

        List<string> order = [];
        while (_slots.Next() is ThreadEntry next)
        {
            order.Add(next.Id);
            next.State = ThreadState.Working;
        }

        order.ShouldBe(["c", "a", "b", "d"]);
        made.Length.ShouldBe(4);
    }

    [Theory]
    [InlineData(ThreadState.NeedsYou)]
    [InlineData(ThreadState.Done)]
    [InlineData(ThreadState.Failed)]
    [InlineData(ThreadState.Stopped)]
    public void A_state_that_is_not_working_gives_the_slot_back(ThreadState state)
    {
        ThreadEntry thread = Claim("a", 0).Thread;
        Claim("b", 1);
        thread.State = ThreadState.Working;
        ThreadEntry waiting = Claim("c", 2).Thread;
        _freed.ShouldBe(0);

        thread.State = state;

        _freed.ShouldBe(1);
        _slots.Next().ShouldBeSameAs(waiting);
    }

    [Fact]
    public void A_state_set_to_working_takes_a_slot_over_the_cap_and_only_the_count_at_the_cap_frees_one()
    {
        // Point 3: a message or an answer runs at once; with three working and a cap of two, one ending starts nothing.
        ThreadEntry first = Claim("a", 0).Thread;
        ThreadEntry second = Claim("b", 1).Thread;
        ThreadEntry waiting = Claim("c", 2).Thread;
        ThreadEntry answered = Entry("z", 9);
        answered.State = ThreadState.Working;

        first.State = ThreadState.Done;
        _slots.Next().ShouldBeNull();

        second.State = ThreadState.Done;
        _slots.Next().ShouldBeSameAs(waiting);
    }

    [Fact]
    public void Raising_the_cap_makes_room_and_lowering_it_takes_no_slot_away()
    {
        ThreadEntry first = Claim("a", 0).Thread;
        ThreadEntry second = Claim("b", 1).Thread;
        ThreadEntry waiting = Claim("c", 2).Thread;

        _cap = 3;
        _slots.Next().ShouldBeSameAs(waiting);

        _cap = 1;
        _slots.Next().ShouldBeNull();
        _slots.Claim(first).ShouldBeTrue();
        _slots.Claim(second).ShouldBeTrue();
    }

    [Fact]
    public void A_removed_thread_leaves_its_slot_or_its_place()
    {
        ThreadEntry working = Claim("a", 0).Thread;
        Claim("b", 1);
        ThreadEntry oldest = Claim("c", 2).Thread;
        ThreadEntry next = Claim("d", 3).Thread;

        _slots.Remove(oldest);
        _slots.Remove(working);

        _slots.Next().ShouldBeSameAs(next);
        _freed.ShouldBe(2);
        _slots.Remove(oldest);
        _freed.ShouldBe(2);
    }

    [Fact]
    public void A_begin_put_back_returns_to_its_place_and_frees_nothing()
    {
        // Point 7: a begin the store refused is tried at the next wake, so putting it back must not be one.
        Claim("a", 0);
        ThreadEntry thread = Claim("b", 1).Thread;
        ThreadEntry younger = Claim("c", 2).Thread;
        thread.State = ThreadState.Working;
        int before = _changed;

        thread.State = ThreadState.Queued;

        _freed.ShouldBe(0);
        _changed.ShouldBe(before + 1);
        _slots.Next().ShouldBeSameAs(thread);
        younger.State.ShouldBe(ThreadState.Draft);
    }

    [Fact]
    public void A_failure_put_back_wakes_nobody_and_a_refused_deletion_does()
    {
        Claim("a", 0);
        Claim("b", 1);
        ThreadEntry thread = Claim("c", 2).Thread;
        thread.State = ThreadState.Queued;
        thread.State = ThreadState.Failed;
        thread.State = ThreadState.Queued;
        _freed.ShouldBe(0);

        thread.Deleted = true;
        _slots.Remove(thread);
        _freed.ShouldBe(1);
        thread.Deleted = false;
        thread.TakePlaceAgain();

        _freed.ShouldBe(2);
        _cap = 3;
        _slots.Next().ShouldBeSameAs(thread);
    }

    [Fact]
    public void Nobody_waits_behind_a_thread_passed_over_which_keeps_its_place()
    {
        Claim("a", 0);
        ThreadEntry working = Claim("b", 1).Thread;
        ThreadEntry aside = Claim("c", 2).Thread;
        ThreadEntry behind = Claim("d", 3).Thread;
        _slots.PassOver(aside);
        _slots.NextPassedOver().ShouldBeNull();
        _slots.Remove(working);

        _slots.Next().ShouldBeSameAs(behind);
        _slots.Claim(behind).ShouldBeTrue();
        _cap = 3;
        _slots.WouldQueue.ShouldBeFalse();
        (_slots.Next(), _slots.NextPassedOver(), _slots.IsPassedOver(aside)).ShouldBe((null, aside, true));
        Claim("e", 4).Took.ShouldBeTrue();
        ThreadEntry last = Claim("f", 5).Thread;

        _cap = 4;
        _slots.LookAgain();

        _slots.Next().ShouldBeSameAs(aside);
        _slots.Claim(last).ShouldBeFalse();
    }

    [Fact]
    public void A_thread_passed_over_can_take_a_slot_and_is_then_like_any_other()
    {
        _cap = 0;
        ThreadEntry aside = Claim("a", 0).Thread;
        Claim("b", 1);
        _slots.PassOver(aside);
        _cap = 1;

        _slots.Claim(aside).ShouldBeTrue();

        _slots.IsPassedOver(aside).ShouldBeFalse();
        aside.State = ThreadState.Queued;
        _slots.Next().ShouldBeSameAs(aside);
    }

    [Fact]
    public void A_thread_being_deleted_takes_no_place_again()
    {
        ThreadEntry thread = Entry("a", 0);
        thread.State = ThreadState.Working;
        thread.Deleted = true;

        thread.State = ThreadState.Queued;

        _slots.Next().ShouldBeNull();
        _slots.WouldQueue.ShouldBeFalse();
        _freed.ShouldBe(1);
    }

    [Fact]
    public async Task Many_claims_at_once_never_pass_the_cap()
    {
        for (int round = 0; round < 200; round++)
        {
            RunSlots slots = new(() => 3);
            ThreadEntry[] threads = [.. Enumerable.Range(0, 16).Select(index => new ThreadEntry($"t{index:00}", "T", Start, slots))];
            using Barrier together = new(threads.Length);

            // A thread of its own each: a blocked pool thread would hold the others up.
            bool[] took = await Task.WhenAll(threads.Select(thread => Task.Factory.StartNew(
                () =>
                {
                    together.SignalAndWait();
                    return slots.Claim(thread);
                },
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)));

            took.Count(slot => slot).ShouldBe(3);
            slots.WouldQueue.ShouldBeTrue();
        }
    }

    private (ThreadEntry Thread, bool Took) Claim(string id, int second)
    {
        ThreadEntry thread = Entry(id, second);
        return (thread, _slots.Claim(thread));
    }

    private ThreadEntry Entry(string id, int second) => new(id, "T", Start.AddSeconds(second), _slots);
}
