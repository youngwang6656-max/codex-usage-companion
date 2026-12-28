namespace CodexUsageCompanion.Usage;

public interface IClock
{
    DateTimeOffset Now { get; }
    ITimer CreateTimer(TimerCallback callback);
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;

    public ITimer CreateTimer(TimerCallback callback) =>
        TimeProvider.System.CreateTimer(callback, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
}

public interface ICodexUsageClient : IAsyncDisposable
{
    event EventHandler<UsageSnapshot>? SnapshotChanged;

    UsageSnapshot CurrentSnapshot { get; }

    Task StartAsync(CancellationToken cancellationToken);

    Task RefreshAsync(CancellationToken cancellationToken);
}
