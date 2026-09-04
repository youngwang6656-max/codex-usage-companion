using System.Windows;
using System.Windows.Media;
using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class UsageProgressGeometryFactoryTests
{
    [Fact]
    public void CreateFillGeometry_ClipsSmallCapsToTheCapsuleInterior()
    {
        UsageProgressGeometry layout = UsageProgressGeometry.Create(50, 1);

        Geometry fill = UsageProgressGeometryFactory.CreateFillGeometry(
            layout,
            layout.FiveHourEndpointX);

        Assert.False(fill.FillContains(new Point(0.5, 2.5)));
        Assert.True(fill.FillContains(new Point(1.5, 5.5)));
    }
}
