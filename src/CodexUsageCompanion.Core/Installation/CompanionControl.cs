using System.IO.Pipes;
using CodexUsageCompanion.Usage;

namespace CodexUsageCompanion.Installation;

public enum HostStatus : byte { Waiting, NotRecognized, Minimized, Collapsed, Deferred, Visible }
public enum AccountStatus : byte { NotChecked, Syncing, Synced, MissingCli, CannotStart, SignIn, Unavailable }
public enum ControlRequest : byte { Status, Expand, Refresh, Stop, Login }
public sealed record HostReport(HostStatus Window, AccountStatus Account)
{
    public static AccountStatus AccountFor(UsageSnapshot snapshot) => (snapshot.Problem, snapshot.State) switch
    {
        (SyncProblem.CliMissing, _) => AccountStatus.MissingCli,
        (SyncProblem.CliStart, _) => AccountStatus.CannotStart,
        (SyncProblem.Service or SyncProblem.Timeout or SyncProblem.Connection, _) => AccountStatus.Unavailable,
        (_, SyncState.AuthenticationRequired) => AccountStatus.SignIn,
        (_, SyncState.Synced) => AccountStatus.Synced,
        (_, SyncState.Syncing) => AccountStatus.Syncing,
        _ => AccountStatus.Unavailable,
    };
}

// Per-process, current-user-only IPC. The wire format cannot carry access tokens,
// account names, CLI responses, arbitrary commands or filesystem paths.
public static class CompanionControl
{
    private const byte Version = 1;
    private static string Name(int processId) => $"CodexUsageCompanion.Control.{processId}";

    public static async Task ListenAsync(Func<ControlRequest, Task<HostReport>> handler,
        CancellationToken lifetime)
    {
        while (!lifetime.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(Name(Environment.ProcessId), PipeDirection.InOut,
                    1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(lifetime).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                byte[] data = new byte[2];
                await pipe.ReadExactlyAsync(data, timeout.Token).ConfigureAwait(false);
                var request = (ControlRequest)data[1];
                if (data[0] != Version || !Enum.IsDefined(request)) continue;
                HostReport report = await handler(request).WaitAsync(timeout.Token).ConfigureAwait(false);
                await pipe.WriteAsync(new byte[] { Version, (byte)report.Window, (byte)report.Account },
                    timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException
                or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Do not let a disconnected client stop the listener or cause a tight loop.
                await Task.Delay(e is UnauthorizedAccessException ? 3000 : 100).ConfigureAwait(false);
            }
        }
    }

    public static async Task<HostReport?> QueryAsync(int processId, ControlRequest command, int timeoutMs = 1500)
    {
        using var timeout = new CancellationTokenSource(timeoutMs);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", Name(processId), PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(new byte[] { Version, (byte)command }, timeout.Token).ConfigureAwait(false);
            byte[] data = new byte[3];
            await pipe.ReadExactlyAsync(data, timeout.Token).ConfigureAwait(false);
            if (data[0] != Version || !Enum.IsDefined((HostStatus)data[1]) ||
                !Enum.IsDefined((AccountStatus)data[2])) return null;
            return new((HostStatus)data[1], (AccountStatus)data[2]);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException
            or UnauthorizedAccessException) { return null; }
    }
}
