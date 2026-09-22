namespace CodexUsageCompanion.Usage;

public enum ResetTimeDisplayMode
{
    Date,
    Time,
}

public readonly record struct ResetTimeHoverDecision(
    ResetTimeDisplayMode Target,
    TimeSpan? Deadline);

public sealed class ResetTimeHoverStateMachine
{
    private static readonly TimeSpan Dwell = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ReturnDelay = TimeSpan.FromMilliseconds(2000);
    private bool _eligible;
    private bool _pointerInside;
    private ResetTimeDisplayMode _target = ResetTimeDisplayMode.Date;
    private TimeSpan? _deadline;

    public ResetTimeHoverDecision Current => new(_target, _deadline);

    public ResetTimeHoverDecision UpdateContext(
        bool hasResetTime,
        bool interactionEnabled,
        bool pointerInside,
        TimeSpan now)
    {
        if (!hasResetTime || !interactionEnabled)
        {
            return Reset();
        }

        _ = Advance(now);
        if (_eligible && pointerInside == _pointerInside)
        {
            return Current;
        }

        _eligible = true;
        _pointerInside = pointerInside;
        _deadline = pointerInside
            ? (_target == ResetTimeDisplayMode.Date ? now + Dwell : null)
            : (_target == ResetTimeDisplayMode.Time ? now + ReturnDelay : null);
        return Current;
    }

    public ResetTimeHoverDecision Advance(TimeSpan now)
    {
        if (_eligible && _deadline is TimeSpan deadline && now >= deadline)
        {
            _target = _pointerInside ? ResetTimeDisplayMode.Time : ResetTimeDisplayMode.Date;
            _deadline = null;
        }

        return Current;
    }

    public ResetTimeHoverDecision Reset()
    {
        _eligible = false;
        _pointerInside = false;
        _target = ResetTimeDisplayMode.Date;
        _deadline = null;
        return Current;
    }
}
