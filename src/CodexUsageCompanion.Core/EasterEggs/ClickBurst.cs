namespace CodexUsageCompanion.EasterEggs;

public sealed class ClickBurst
{
    private readonly Func<int> _choose;
    private double? _lastClick;
    private int _count;
    private int _threshold;
    private bool _triggered;

    public ClickBurst(Func<int>? choose = null)
    {
        _choose = choose ?? (() => ChooseThreshold(Random.Shared.NextDouble(), Random.Shared.NextDouble()));
    }

    public static int ChooseThreshold(double bucket, double sample) => bucket < .75
        ? 5 + Math.Min(10, (int)(Math.Clamp(sample, 0, 1) * 11))
        : 16 + Math.Min(14, (int)(Math.Clamp(sample, 0, 1) * 15));

    public bool Click(double seconds)
    {
        if (_triggered) return false;
        if (_lastClick is null || seconds - _lastClick > 1)
        {
            _count = 0;
            _threshold = Math.Clamp(_choose(), 5, 30);
        }

        _lastClick = seconds;
        _triggered = ++_count >= _threshold;
        return _triggered;
    }

    public void Reset()
    {
        _count = 0;
        _lastClick = null;
        _triggered = false;
    }
}
