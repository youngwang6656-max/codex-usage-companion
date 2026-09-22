using System.Numerics;

namespace CodexUsageCompanion.EasterEggs;

public sealed class LongPressGesture
{
    private double? _started;
    private Vector2 _origin;

    public void Begin(double seconds, Vector2 position)
    {
        _started = seconds;
        _origin = position;
    }

    public bool Update(double seconds, Vector2 position)
    {
        if (_started is not { } start) return false;
        if (Vector2.Distance(position, _origin) > 4)
        {
            Cancel();
            return false;
        }

        if (seconds - start < 2) return false;
        Cancel();
        return true;
    }

    public bool IsPending => _started.HasValue;
    public void Cancel() => _started = null;
}
