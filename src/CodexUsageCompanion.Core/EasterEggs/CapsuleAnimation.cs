namespace CodexUsageCompanion.EasterEggs;

public readonly record struct CapsuleFrame(double Open, double Fill, double Liquid, bool Completed);

public sealed class CapsuleAnimation(double initialFill)
{
    public CapsuleFrame Sample(double seconds, double? latestFill = null)
    {
        double initial = Math.Clamp(initialFill, 0, 1);
        double opening = Smooth(Math.Clamp(seconds / .25, 0, 1));
        double draining = Math.Clamp((seconds - .25) / .7, 0, 1);
        double closing = Smooth(Math.Clamp((seconds - 3.95) / .25, 0, 1));
        double fill = seconds < 3.95 ? initial * (1 - draining)
            : Math.Clamp(latestFill ?? initial, 0, 1) * closing;
        return new CapsuleFrame(opening * (1 - closing), fill,
            seconds >= .25 && seconds < .95 ? initial : 0, seconds >= 4.2);
    }

    private static double Smooth(double t) => t * t * (3 - 2 * t);
}
