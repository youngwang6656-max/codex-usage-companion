namespace CodexUsageCompanion.Usage;

public sealed record UsageProgressGeometry(
    double TotalWidth,
    double TotalHeight,
    double StrokeThickness,
    double CapRadius,
    double OutlineLeft,
    double OutlineRight,
    double OutlineTop,
    double OutlineBottom,
    double WeeklyEndpointX,
    double FiveHourEndpointX,
    double FiveHourBoundaryCenterX,
    bool IsWeeklyKnown,
    bool IsFiveHourKnown,
    bool IsFiveHourArcVisible)
{
    private const double DefaultTotalWidth = 132;
    private const double DefaultTotalHeight = 11;
    private const double DefaultStrokeThickness = 1.5;
    private const double DefaultCapRadius = 4.75;

    public static UsageProgressGeometry Create(
        int? weeklyRemainingPercent,
        int? fiveHourRemainingPercent)
    {
        bool isWeeklyKnown = weeklyRemainingPercent is not null;
        bool isFiveHourKnown = fiveHourRemainingPercent is not null;
        double outlineInset = DefaultStrokeThickness / 2;
        double outlineRight = DefaultTotalWidth - outlineInset;
        double outlineBottom = DefaultTotalHeight - outlineInset;
        double weeklyEndpoint = Scale(weeklyRemainingPercent, outlineInset, outlineRight);
        double fiveHourEndpoint = Scale(fiveHourRemainingPercent, outlineInset, outlineRight);
        bool isArcVisible = isFiveHourKnown
            && fiveHourRemainingPercent is > 0 and < 100;

        return new UsageProgressGeometry(
            DefaultTotalWidth,
            DefaultTotalHeight,
            DefaultStrokeThickness,
            DefaultCapRadius,
            outlineInset,
            outlineRight,
            outlineInset,
            outlineBottom,
            weeklyEndpoint,
            fiveHourEndpoint,
            fiveHourEndpoint - DefaultCapRadius,
            isWeeklyKnown,
            isFiveHourKnown,
            isArcVisible);
    }

    private static double Scale(int? remainingPercent, double start, double end)
    {
        if (remainingPercent is not int value)
        {
            return start;
        }

        return start + ((end - start) * Math.Clamp(value, 0, 100) / 100d);
    }
}
