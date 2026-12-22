using Saffron.Contracts.Threads;
using Saffron.Core.Notifications;
using Shouldly;
using Xunit;

namespace Saffron.Core.Tests.Notifications;

/// <summary>Feature 0037, AC-14: a thread has one place on the desktop, and one of its notifications that comes late never takes a later one's.</summary>
public sealed class NotificationSlotsTests
{
    private static readonly ThreadId Thread = new("thread-7");

    private readonly NotificationSlots _slots = new();

    [Fact]
    public void Ids_sort_in_the_order_they_were_given_out_after_an_earlier_runs()
    {
        string[] ids = [NotificationSlots.EarlierRun, NotificationSlots.IdOf(1), NotificationSlots.IdOf(2), NotificationSlots.IdOf(10), NotificationSlots.IdOf(long.MaxValue)];

        ids.Order(StringComparer.Ordinal).ShouldBe(ids);
        ids.Distinct().Count().ShouldBe(ids.Length);
    }

    [Fact]
    public void One_that_comes_after_a_later_one_is_refused_and_the_later_one_stays()
    {
        _slots.TryPut(Thread, NotificationSlots.IdOf(2), NotificationKind.Finished).ShouldBeTrue();

        _slots.TryPut(Thread, NotificationSlots.IdOf(1), NotificationKind.NeedsYou).ShouldBeFalse();

        _slots.TakeAll().ShouldBe([(Thread, NotificationKind.Finished)]);
    }

    [Fact]
    public void One_that_comes_after_its_own_withdrawal_is_refused_and_the_next_one_is_not()
    {
        _slots.Take(Thread, NotificationSlots.IdOf(1)).ShouldBeNull();

        _slots.TryPut(Thread, NotificationSlots.IdOf(1), NotificationKind.NeedsYou).ShouldBeFalse();
        _slots.TryPut(Thread, NotificationSlots.IdOf(2), NotificationKind.NeedsYou).ShouldBeTrue();
    }

    [Fact]
    public void One_that_comes_after_a_later_one_was_skipped_is_refused()
    {
        _slots.Skip(Thread, NotificationSlots.IdOf(2));

        _slots.TryPut(Thread, NotificationSlots.IdOf(1), NotificationKind.NeedsYou).ShouldBeFalse();
    }

    [Fact]
    public void One_withdrawn_late_leaves_the_later_one_up()
    {
        _slots.TryPut(Thread, NotificationSlots.IdOf(1), NotificationKind.NeedsYou);
        _slots.TryPut(Thread, NotificationSlots.IdOf(2), NotificationKind.Finished);

        _slots.Take(Thread, NotificationSlots.IdOf(1)).ShouldBeNull();
        _slots.IsUp(Thread).ShouldBeTrue();
        _slots.Take(Thread, NotificationSlots.IdOf(2)).ShouldBe(NotificationKind.Finished);
        _slots.IsUp(Thread).ShouldBeFalse();
    }

    [Fact]
    public void Withdrawing_a_later_one_takes_an_earlier_one_that_is_still_up()
    {
        _slots.TryPut(Thread, NotificationSlots.IdOf(1), NotificationKind.NeedsYou);

        _slots.Take(Thread, NotificationSlots.IdOf(2)).ShouldBe(NotificationKind.NeedsYou);
    }

    [Fact]
    public void Taking_all_takes_each_threads_once()
    {
        ThreadId other = new("thread-8");
        _slots.TryPut(Thread, NotificationSlots.IdOf(1), NotificationKind.NeedsYou);
        _slots.TryPut(other, NotificationSlots.IdOf(2), NotificationKind.Failed);

        _slots.TakeAll().ShouldBe([(Thread, NotificationKind.NeedsYou), (other, NotificationKind.Failed)], ignoreOrder: true);
        _slots.TakeAll().ShouldBeEmpty();
    }
}
