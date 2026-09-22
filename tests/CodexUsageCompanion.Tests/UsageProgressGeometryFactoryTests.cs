using System.Windows;
using System.Windows.Media;
using CodexUsageCompanion.Usage;
using Xunit;

namespace CodexUsageCompanion.Tests;

public sealed class UsageProgressGeometryFactoryTests
{
    [Fact]
    public void CreateChromeClipGeometry_ContainsOnlyTheCapsuleFootprint()
    {
        UsageProgressGeometry layout = UsageProgressGeometry.Create(50, 1);
        Geometry chrome = UsageProgressGeometryFactory.CreateProgressChromeGeometry(layout);
        var pen = new Pen(Brushes.White, layout.StrokeThickness)
        {
            StartLineCap = PenLineCap.Flat,
            EndLineCap = PenLineCap.Flat,
        };
        Geometry paintedChrome = new CombinedGeometry(
            GeometryCombineMode.Intersect,
            chrome.GetWidenedPathGeometry(pen),
            UsageProgressGeometryFactory.CreateChromeClipGeometry(layout));

        Assert.False(paintedChrome.FillContains(new Point(0.5, 2)));
        Assert.True(paintedChrome.FillContains(new Point(66, 0.5)));
        Assert.True(paintedChrome.FillContains(new Point(131.5, 5.5)));
        Assert.True(paintedChrome.FillContains(new Point(2, 5.5)));
    }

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
