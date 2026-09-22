namespace CodexUsageCompanion.Windows;

public sealed class WindowStateDispatchBarrier
{
    private long _requiredSequence;
    private long _completedSequence;

    public long RequiredSequence => Volatile.Read(ref _requiredSequence);

    public long CompletedSequence => Volatile.Read(ref _completedSequence);

    public bool IsCaughtUp => CompletedSequence >= RequiredSequence;

    public void Require(long sequence)
    {
        if (sequence <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence));
        }

        UpdateMaximum(ref _requiredSequence, sequence);
    }

    public void Complete(long sequence)
    {
        if (sequence <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sequence));
        }

        UpdateMaximum(ref _completedSequence, sequence);
    }

    private static void UpdateMaximum(ref long location, long value)
    {
        long observed = Volatile.Read(ref location);
        while (observed < value)
        {
            long exchanged = Interlocked.CompareExchange(ref location, value, observed);
            if (exchanged == observed)
            {
                return;
            }

            observed = exchanged;
        }
    }
}
