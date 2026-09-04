using System.Windows;
using System.Windows.Media;
using CodexUsageCompanion.Usage;

namespace CodexUsageCompanion;

public static class UsageProgressGeometryFactory
{
    public static Geometry CreateFillGeometry(
        UsageProgressGeometry geometry,
        double endpointX)
    {
        if (endpointX <= geometry.OutlineLeft)
        {
            return Geometry.Empty;
        }

        double left = Math.Min(
            geometry.OutlineLeft,
            endpointX - (geometry.CapRadius * 2));
        var fill = new RectangleGeometry(
            new Rect(
                left,
                geometry.OutlineTop,
                endpointX - left,
                geometry.OutlineBottom - geometry.OutlineTop),
            geometry.CapRadius,
            geometry.CapRadius);
        fill.Freeze();

        var clippedFill = new CombinedGeometry(
            GeometryCombineMode.Intersect,
            fill,
            CreateCapsuleInterior(geometry));
        clippedFill.Freeze();
        return clippedFill;
    }

    public static Geometry CreateProgressChromeGeometry(UsageProgressGeometry geometry)
    {
        var chrome = new StreamGeometry();
        using (StreamGeometryContext context = chrome.Open())
        {
            double leftCapCenter = geometry.OutlineLeft + geometry.CapRadius;
            double rightCapCenter = geometry.OutlineRight - geometry.CapRadius;
            Point outerTopLeft = new(leftCapCenter, geometry.OutlineTop);
            Point outerTopRight = new(rightCapCenter, geometry.OutlineTop);
            Point outerBottomRight = new(rightCapCenter, geometry.OutlineBottom);
            Point outerBottomLeft = new(leftCapCenter, geometry.OutlineBottom);
            Size capSize = new(geometry.CapRadius, geometry.CapRadius);

            context.BeginFigure(outerTopLeft, isFilled: false, isClosed: true);
            context.LineTo(outerTopRight, isStroked: true, isSmoothJoin: true);
            context.ArcTo(
                outerBottomRight,
                capSize,
                rotationAngle: 0,
                isLargeArc: false,
                sweepDirection: SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
            context.LineTo(outerBottomLeft, isStroked: true, isSmoothJoin: true);
            context.ArcTo(
                outerTopLeft,
                capSize,
                rotationAngle: 0,
                isLargeArc: false,
                sweepDirection: SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);

            if (geometry.IsFiveHourArcVisible)
            {
                Point boundaryTop = new(
                    geometry.FiveHourBoundaryCenterX,
                    geometry.OutlineTop);
                Point boundaryBottom = new(
                    geometry.FiveHourBoundaryCenterX,
                    geometry.OutlineBottom);
                context.BeginFigure(boundaryTop, isFilled: false, isClosed: false);
                context.ArcTo(
                    boundaryBottom,
                    capSize,
                    rotationAngle: 0,
                    isLargeArc: false,
                    sweepDirection: SweepDirection.Clockwise,
                    isStroked: true,
                    isSmoothJoin: true);
            }
        }

        chrome.Freeze();
        return chrome;
    }

    public static Geometry CreateChromeClipGeometry(UsageProgressGeometry geometry)
    {
        double strokeInset = geometry.StrokeThickness / 2;
        var footprint = new RectangleGeometry(
            new Rect(
                geometry.OutlineLeft - strokeInset,
                geometry.OutlineTop - strokeInset,
                (geometry.OutlineRight - geometry.OutlineLeft) + geometry.StrokeThickness,
                (geometry.OutlineBottom - geometry.OutlineTop) + geometry.StrokeThickness),
            geometry.CapRadius + strokeInset,
            geometry.CapRadius + strokeInset);
        footprint.Freeze();
        return footprint;
    }

    private static Geometry CreateCapsuleInterior(UsageProgressGeometry geometry)
    {
        var capsule = new RectangleGeometry(
            new Rect(
                geometry.OutlineLeft,
                geometry.OutlineTop,
                geometry.OutlineRight - geometry.OutlineLeft,
                geometry.OutlineBottom - geometry.OutlineTop),
            geometry.CapRadius,
            geometry.CapRadius);
        capsule.Freeze();
        return capsule;
    }
}
