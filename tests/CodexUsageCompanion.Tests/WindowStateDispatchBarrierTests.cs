using CodexUsageCompanion.Windows;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class WindowStateDispatchBarrierTests
{
    [Fact]
    public void Require_BlocksNativeOnlyUntilNewestRequiredSequenceCompletes()
    {
        var barrier = new WindowStateDispatchBarrier();
        Assert.True(barrier.IsCaughtUp);

        barrier.Require(sequence: 10);
        barrier.Require(sequence: 12);
        barrier.Complete(sequence: 10);

        Assert.False(barrier.IsCaughtUp);

        barrier.Complete(sequence: 12);

        Assert.True(barrier.IsCaughtUp);
    }

    [Fact]
    public void Complete_OlderSequenceCannotRegressCompletedState()
    {
        var barrier = new WindowStateDispatchBarrier();
        barrier.Require(sequence: 12);
        barrier.Complete(sequence: 12);
        barrier.Complete(sequence: 8);

        Assert.True(barrier.IsCaughtUp);
        Assert.Equal(12, barrier.CompletedSequence);
    }

    [Fact]
    public void CoalescedQueue_CompletingNewestFrameReleasesAllRequiredWork()
    {
        var barrier = new WindowStateDispatchBarrier();
        var queue = new LatestValueDispatchQueue<long>();
        barrier.Require(sequence: 10);
        Assert.True(queue.Offer(10, coalesce: true));
        barrier.Require(sequence: 12);
        Assert.False(queue.Offer(12, coalesce: true));

        Assert.True(queue.TryTake(out long sequence));
        Assert.Equal(12, sequence);
        barrier.Complete(sequence);

        Assert.True(barrier.IsCaughtUp);
        Assert.False(queue.TryTake(out _));
    }
}
