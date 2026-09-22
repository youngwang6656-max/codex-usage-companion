using System.Diagnostics;

namespace CodexUsageCompanion.Windows;

public sealed record ProcessSnapshot(
    uint ProcessId,
    string? ExecutablePath,
    long ProcessStartTimeUtcTicks = 0);

public sealed record CodexProcessInfo(
    string ExecutablePath,
    long ProcessStartTimeUtcTicks);

public interface IProcessSnapshotProvider
{
    IReadOnlyList<ProcessSnapshot> GetChatGptProcesses();

    ProcessSnapshot? GetChatGptProcess(uint processId) =>
        GetChatGptProcesses().FirstOrDefault(
            snapshot => snapshot.ProcessId == processId);

    long? GetProcessStartTimeUtcTicks(uint processId) =>
        GetChatGptProcess(processId)?.ProcessStartTimeUtcTicks;
}

public sealed class SystemProcessSnapshotProvider : IProcessSnapshotProvider
{
    public IReadOnlyList<ProcessSnapshot> GetChatGptProcesses()
    {
        var snapshots = new List<ProcessSnapshot>();
        foreach (Process process in Process.GetProcessesByName("ChatGPT"))
        {
            using (process)
            {
                snapshots.Add(CreateSnapshot(process));
            }
        }

        return snapshots;
    }

    public ProcessSnapshot? GetChatGptProcess(uint processId)
    {
        try
        {
            using Process process = Process.GetProcessById(checked((int)processId));
            if (!string.Equals(
                    process.ProcessName,
                    "ChatGPT",
                    StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return CreateSnapshot(process);
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidOperationException
                or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    public long? GetProcessStartTimeUtcTicks(uint processId)
    {
        try
        {
            using Process process = Process.GetProcessById(checked((int)processId));
            return process.StartTime.ToUniversalTime().Ticks;
        }
        catch (Exception exception) when (
            exception is ArgumentException
                or InvalidOperationException
                or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static ProcessSnapshot CreateSnapshot(Process process)
    {
        string? path;
        try
        {
            path = process.MainModule?.FileName;
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            path = null;
        }

        long processStartTimeUtcTicks;
        try
        {
            processStartTimeUtcTicks = process.StartTime.ToUniversalTime().Ticks;
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            processStartTimeUtcTicks = 0;
        }

        return new ProcessSnapshot(
            checked((uint)process.Id),
            path,
            processStartTimeUtcTicks);
    }
}

public sealed class CodexProcessCatalog
{
    private readonly IProcessSnapshotProvider _provider;
    private readonly object _gate = new();
    private IReadOnlyDictionary<uint, CodexProcessInfo>? _cached;

    public CodexProcessCatalog(IProcessSnapshotProvider provider)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
    }

    public IReadOnlyDictionary<uint, CodexProcessInfo> GetKnownProcesses()
    {
        lock (_gate)
        {
            if (_cached is not null)
            {
                return _cached;
            }

            _cached = _provider.GetChatGptProcesses()
                .Where(IsTrustedCodexSnapshot)
                .GroupBy(snapshot => snapshot.ProcessId)
                .ToDictionary(
                    group => group.Key,
                    group => new CodexProcessInfo(
                        group.First().ExecutablePath!,
                        group.First().ProcessStartTimeUtcTicks));
            return _cached;
        }
    }

    public bool TryRefreshKnownProcess(
        uint processId,
        out CodexProcessInfo processInfo)
    {
        IReadOnlyDictionary<uint, CodexProcessInfo> knownProcesses = GetKnownProcesses();
        _ = knownProcesses.TryGetValue(processId, out CodexProcessInfo? knownProcess);
        long? liveStartTime = _provider.GetProcessStartTimeUtcTicks(processId);
        if (liveStartTime > 0
            && knownProcess is not null
            && knownProcess.ProcessStartTimeUtcTicks == liveStartTime.Value)
        {
            processInfo = knownProcess;
            return true;
        }

        ProcessSnapshot? snapshot = liveStartTime > 0
            ? _provider.GetChatGptProcess(processId)
            : null;
        CodexProcessInfo? resolved = snapshot is not null && IsTrustedCodexSnapshot(snapshot)
            ? new CodexProcessInfo(
                snapshot.ExecutablePath!,
                snapshot.ProcessStartTimeUtcTicks)
            : null;

        lock (_gate)
        {
            var refreshed = _cached is null
                ? []
                : new Dictionary<uint, CodexProcessInfo>(_cached);
            if (resolved is null)
            {
                refreshed.Remove(processId);
            }
            else
            {
                refreshed[processId] = resolved;
            }

            _cached = refreshed;
        }

        processInfo = resolved!;
        return resolved is not null;
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _cached = null;
        }
    }

    private static bool IsTrustedCodexSnapshot(ProcessSnapshot snapshot) =>
        snapshot.ProcessStartTimeUtcTicks > 0
        && snapshot.ExecutablePath?.Contains(
            "OpenAI.Codex_",
            StringComparison.OrdinalIgnoreCase) == true
        && string.Equals(
            Path.GetFileName(snapshot.ExecutablePath),
            "ChatGPT.exe",
            StringComparison.OrdinalIgnoreCase);
}
