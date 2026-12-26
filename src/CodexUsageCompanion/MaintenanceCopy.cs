using System.Diagnostics;
using System.IO;
using CodexUsageCompanion.Installation;

namespace CodexUsageCompanion;

// A running executable cannot replace or uninstall itself. Keep the management
// window outside the installation, just like a freshly downloaded installer.
internal static class MaintenanceCopy
{
    public static string Open(string installed, bool uninstall)
    {
        PackageIntegrity.Verify(installed);
        // Keep a stable filename so .NET can reuse its native extraction cache.
        var directory = Directory.CreateTempSubdirectory("CodexUsageCompanion-");
        string file = Path.Combine(directory.FullName, "CompanionMaintenance.exe");
        try
        {
            File.Copy(installed, file);
            PackageIntegrity.Verify(file);
            using var child = Process.Start(new ProcessStartInfo(file)
            {
                UseShellExecute = false,
                Arguments = uninstall ? "--uninstall" : "--manage",
                WorkingDirectory = Path.GetDirectoryName(file)!,
            }) ?? throw new IOException("Unable to start maintenance window.");
            CleanupAfterExit(directory.Name, child.Id);
            return directory.FullName;
        }
        catch
        {
            File.Delete(file);
            directory.Delete();
            throw;
        }
    }

    private static void CleanupAfterExit(string name, int processId)
    {
        // Pass a generated basename, never an arbitrary path or a command-line fragment.
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,
            @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-NonInteractive");
        info.ArgumentList.Add("-Command");
        info.ArgumentList.Add("""
            $name = $env:CUC_MAINTENANCE_DIRECTORY
            if ($name -cnotmatch '^CodexUsageCompanion-[a-zA-Z0-9._-]+$') { exit 1 }
            $directory = Join-Path ([IO.Path]::GetTempPath()) $name
            $file = Join-Path $directory 'CompanionMaintenance.exe'
            $child = Get-Process -Id ([int]$env:CUC_MAINTENANCE_PID) -ErrorAction SilentlyContinue
            if ($child -and $child.Path -eq $file) { $child.WaitForExit() }
            if ((Get-Item -LiteralPath $directory -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { exit 1 }
            Remove-Item -LiteralPath $file -ErrorAction SilentlyContinue
            [IO.Directory]::Delete($directory, $false)
            """);
        info.Environment["CUC_MAINTENANCE_DIRECTORY"] = name;
        info.Environment["CUC_MAINTENANCE_PID"] = processId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        try { Process.Start(info)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { /* Windows can also clean the temporary copy. */ }
    }
}
