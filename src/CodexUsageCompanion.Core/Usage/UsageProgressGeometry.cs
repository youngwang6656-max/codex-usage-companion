namespace CodexUsageCompanion.Usage;

public sealed record UsageProgressGeometry(
    double WeeklyFillWidth,
    double FiveHourShadeWidth,
    double FiveHourArcLeft,
    double FiveHourArcWidth,
    bool IsWeeklyKnown,
    bool IsFiveHourKnown,
    bool IsFiveHourArcVisible)
{
    private const double DefaultTotalWidth = 100;
    private const double DefaultArcWidth = 9;

    public static UsageProgressGeometry Create(
        int? weeklyRemainingPercent,
        int? fiveHourRemainingPercent,
        double totalWidth = DefaultTotalWidth,
        double arcWidth = DefaultArcWidth)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(totalWidth);
        ArgumentOutOfRangeException.ThrowIfNegative(arcWidth);

        bool isWeeklyKnown = weeklyRemainingPercent is not null;
        bool isFiveHourKnown = fiveHourRemainingPercent is not null;
        double weeklyWidth = Scale(weeklyRemainingPercent, totalWidth);
        double fiveHourWidth = Scale(fiveHourRemainingPercent, totalWidth);
        double effectiveArcWidth = Math.Min(arcWidth, fiveHourWidth);
        double arcLeft = Math.Max(0, fiveHourWidth - effectiveArcWidth);
        bool isArcVisible = isFiveHourKnown && fiveHourWidth > 0 && fiveHourWidth < totalWidth;

        return new UsageProgressGeometry(
            weeklyWidth,
            fiveHourWidth,
            arcLeft,
            effectiveArcWidth,
            isWeeklyKnown,
            isFiveHourKnown,
            isArcVisible);
    }

    private static double Scale(int? remainingPercent, double totalWidth)
    {
        if (remainingPercent is not int value)
        {
            return 0;
        }

        return totalWidth * Math.Clamp(value, 0, 100) / 100d;
    }
}
