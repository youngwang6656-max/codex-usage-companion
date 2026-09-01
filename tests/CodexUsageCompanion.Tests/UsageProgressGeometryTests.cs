using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class UsageProgressGeometryTests
{
    [Theory]
    [InlineData(72, 38, 72, 38, 29)]
    [InlineData(43, 82, 43, 82, 73)]
    public void Create_KeepsBothLimitsReadableRegardlessOfWhichIsLarger(
        int weekly,
        int fiveHour,
        double expectedWeeklyWidth,
        double expectedFiveHourWidth,
        double expectedArcLeft)
    {
        UsageProgressGeometry geometry = UsageProgressGeometry.Create(weekly, fiveHour);

        Assert.Equal(expectedWeeklyWidth, geometry.WeeklyFillWidth);
        Assert.Equal(expectedFiveHourWidth, geometry.FiveHourShadeWidth);
        Assert.Equal(expectedArcLeft, geometry.FiveHourArcLeft);
        Assert.Equal(9, geometry.FiveHourArcWidth);
        Assert.True(geometry.IsWeeklyKnown);
        Assert.True(geometry.IsFiveHourKnown);
        Assert.True(geometry.IsFiveHourArcVisible);
    }

    [Fact]
    public void Create_UsesUnknownStateWithoutInventingProgress()
    {
        UsageProgressGeometry geometry = UsageProgressGeometry.Create(null, null);

        Assert.Equal(0, geometry.WeeklyFillWidth);
        Assert.Equal(0, geometry.FiveHourShadeWidth);
        Assert.False(geometry.IsWeeklyKnown);
        Assert.False(geometry.IsFiveHourKnown);
        Assert.False(geometry.IsFiveHourArcVisible);
    }

    [Theory]
    [InlineData(0, 0, 0, false)]
    [InlineData(5, 5, 5, true)]
    [InlineData(100, 100, 9, false)]
    public void Create_HandlesCapsuleEdgesWithoutClipping(
        int fiveHour,
        double expectedWidth,
        double expectedArcWidth,
        bool expectedArcVisible)
    {
        UsageProgressGeometry geometry = UsageProgressGeometry.Create(50, fiveHour);

        Assert.Equal(expectedWidth, geometry.FiveHourShadeWidth);
        Assert.Equal(expectedArcWidth, geometry.FiveHourArcWidth);
        Assert.Equal(expectedArcVisible, geometry.IsFiveHourArcVisible);
    }
}
