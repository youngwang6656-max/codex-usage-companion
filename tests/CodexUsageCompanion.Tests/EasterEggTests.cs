using System.Numerics;
using CodexUsageCompanion.EasterEggs;
using CodexUsageCompanion.Windows;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class EasterEggTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void OffCenterGripKeepsWholeDotOnNegativeCoordinateMonitor(double scale)
    {
        var bounds = new PixelRect(-1920, -1080, 0, 0);
        Vector2 center = DragGeometry.Position(new Vector2(-1920, -1080), new Vector2(9, 12), scale, bounds);
        Assert.Equal(-1920 + 4 * scale, center.X);
        Assert.Equal(-1080 + 4 * scale, center.Y);
        center = DragGeometry.Position(Vector2.Zero, new Vector2(-9, -12), scale, bounds);
        Assert.Equal(-4 * scale, center.X);
        Assert.Equal(-4 * scale, center.Y);
    }

    [Fact]
    public void LongPressNeedsTwoSecondsAndAllowsSmallMotion()
    {
        var press = new LongPressGesture();
        press.Begin(10, Vector2.Zero);
        Assert.False(press.Update(11.999, new Vector2(3, 0)));
        Assert.True(press.Update(12, new Vector2(4, 0)));
    }

    [Fact]
    public void LeavingToleranceOrReleasingCancelsLongPress()
    {
        var press = new LongPressGesture();
        press.Begin(0, Vector2.Zero);
        Assert.False(press.Update(1, new Vector2(4.1f, 0)));
        Assert.False(press.Update(3, Vector2.Zero));
        press.Begin(4, Vector2.Zero);
        press.Cancel();
        Assert.False(press.Update(6, Vector2.Zero));
    }

    [Theory]
    [InlineData(0, 0, 5)]
    [InlineData(0.749, 0.999, 15)]
    [InlineData(0.75, 0, 16)]
    [InlineData(0.999, 0.999, 30)]
    public void RandomThresholdUsesWeightedRanges(double bucket, double sample, int expected)
    {
        Assert.Equal(expected, ClickBurst.ChooseThreshold(bucket, sample));
    }

    [Fact]
    public void BurstResetsAfterGapAndCannotRetriggerWhileRunning()
    {
        var burst = new ClickBurst(() => 5);
        for (int i = 0; i < 4; i++) Assert.False(burst.Click(i * .1));
        Assert.False(burst.Click(2));
        for (int i = 1; i < 4; i++) Assert.False(burst.Click(2 + i * .1));
        Assert.True(burst.Click(2.4));
        Assert.False(burst.Click(2.5));
        burst.Reset();
        Assert.False(burst.Click(2.6));
    }

    [Fact]
    public void FartherPullProducesLargerInitialAcceleration()
    {
        var near = new SpringMotion(new Vector2(100, 0), Vector2.Zero);
        var far = new SpringMotion(new Vector2(1000, 0), Vector2.Zero);
        near.Step(1d / 240, Vector2.Zero);
        far.Step(1d / 240, Vector2.Zero);
        Assert.True(far.Velocity.X < near.Velocity.X * 9);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(144)]
    public void SpringOvershootsThenSettlesWithoutDiverging(int fps)
    {
        var spring = new SpringMotion(new Vector2(16000, -4000), new Vector2(100000, 0));
        bool crossed = false;
        for (int i = 0; i < fps * 4; i++)
        {
            spring.Step(1d / fps, Vector2.Zero);
            crossed |= spring.Position.X < 0;
            Assert.True(float.IsFinite(spring.Position.X));
        }
        Assert.True(crossed);
        Assert.True(spring.IsSettled(Vector2.Zero));
    }

    [Fact]
    public void SpringIsIndependentOfRenderFrameRate()
    {
        var slow = new SpringMotion(new Vector2(500, 20), Vector2.Zero);
        var fast = new SpringMotion(new Vector2(500, 20), Vector2.Zero);
        for (int i = 0; i < 15; i++) slow.Step(1d / 30, Vector2.Zero);
        for (int i = 0; i < 30; i++) fast.Step(1d / 60, Vector2.Zero);
        Assert.InRange(Vector2.Distance(slow.Position, fast.Position), 0, .01f);
    }

    [Fact]
    public void CapsuleDrainsThenWaitsThreeSecondsAndRestoresLatestValue()
    {
        var capsule = new CapsuleAnimation(.46);
        Assert.Equal(.46, capsule.Sample(0).Fill, 6);
        Assert.Equal(0, capsule.Sample(.95).Fill);
        Assert.Equal(1, capsule.Sample(3.94).Open);
        Assert.False(capsule.Sample(4.199).Completed);
        Assert.True(capsule.Sample(4.2).Completed);
        Assert.Equal(.81, capsule.Sample(4.2, .81).Fill, 6);
    }

    [Fact]
    public void EmptyCapsuleNeverEmitsLiquid()
    {
        var capsule = new CapsuleAnimation(0);
        Assert.Equal(0, capsule.Sample(.5).Liquid);
    }
}
