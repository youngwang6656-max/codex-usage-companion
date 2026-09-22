using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class UsageProgressGeometryTests
{
    [Theory]
    [InlineData(72, 38, 94.71, 50.34, 45.59)]
    [InlineData(43, 82, 56.865, 107.76, 103.01)]
    public void Create_MapsBothLimitsInsideTheCapsuleOutline(
        int weekly,
        int fiveHour,
        double expectedWeeklyEndpoint,
        double expectedFiveHourEndpoint,
        double expectedFiveHourBoundaryCenter)
    {
        UsageProgressGeometry geometry = UsageProgressGeometry.Create(weekly, fiveHour);

        Assert.Equal(expectedWeeklyEndpoint, geometry.WeeklyEndpointX, 6);
        Assert.Equal(expectedFiveHourEndpoint, geometry.FiveHourEndpointX, 6);
        Assert.Equal(expectedFiveHourBoundaryCenter, geometry.FiveHourBoundaryCenterX, 6);
        Assert.True(geometry.IsWeeklyKnown);
        Assert.True(geometry.IsFiveHourKnown);
        Assert.True(geometry.IsFiveHourArcVisible);
    }

    [Fact]
    public void Create_UsesTheApprovedCapsuleAndSharedCapMetrics()
    {
        UsageProgressGeometry geometry = UsageProgressGeometry.Create(50, 50);

        Assert.Equal(132, geometry.TotalWidth);
        Assert.Equal(11, geometry.TotalHeight);
        Assert.Equal(1.5, geometry.StrokeThickness);
        Assert.Equal(4.75, geometry.CapRadius);
        Assert.Equal(0.75, geometry.OutlineLeft);
        Assert.Equal(131.25, geometry.OutlineRight);
        Assert.Equal(0.75, geometry.OutlineTop);
        Assert.Equal(10.25, geometry.OutlineBottom);
        Assert.Equal(66, geometry.WeeklyEndpointX);
        Assert.Equal(66, geometry.FiveHourEndpointX);
        Assert.Equal(61.25, geometry.FiveHourBoundaryCenterX);
    }

    [Fact]
    public void Create_UsesUnknownStateWithoutInventingProgress()
    {
        UsageProgressGeometry geometry = UsageProgressGeometry.Create(null, null);

        Assert.Equal(0.75, geometry.WeeklyEndpointX);
        Assert.Equal(0.75, geometry.FiveHourEndpointX);
        Assert.False(geometry.IsWeeklyKnown);
        Assert.False(geometry.IsFiveHourKnown);
        Assert.False(geometry.IsFiveHourArcVisible);
    }

    [Theory]
    [InlineData(0, 0.75, false)]
    [InlineData(1, 2.055, true)]
    [InlineData(100, 131.25, false)]
    public void Create_HidesOnlyZeroAndFullFiveHourBoundaries(
        int fiveHour,
        double expectedEndpoint,
        bool expectedArcVisible)
    {
        UsageProgressGeometry geometry = UsageProgressGeometry.Create(50, fiveHour);

        Assert.Equal(expectedEndpoint, geometry.FiveHourEndpointX, 6);
        Assert.Equal(expectedArcVisible, geometry.IsFiveHourArcVisible);
    }
}
