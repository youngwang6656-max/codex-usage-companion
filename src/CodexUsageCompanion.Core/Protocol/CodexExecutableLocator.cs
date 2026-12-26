using System.Diagnostics;
using CodexUsageCompanion.Installation;

namespace CodexUsageCompanion.Protocol;

public static class CodexExecutableLocator
{
    public static string? Find()
    {
        IEnumerable<string> runningCliPaths = Process.GetProcessesByName("codex")
            .Select(TryGetExecutablePath)
            .Where(path => path is not null)
            .Cast<string>().ToArray();

        return SelectExisting(
            Environment.GetEnvironmentVariable("CODEX_CLI_PATH"),
            runningCliPaths.Concat(FindInstalledUserCliPaths()),
            [],
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            File.Exists,
            Environment.GetEnvironmentVariable("PATH")?.Split(Path.PathSeparator));
    }

    public static string? SelectExisting(
        string? explicitOverride,
        IEnumerable<string> runningExecutablePaths,
        string userProfile,
        Func<string, bool> fileExists) =>
        SelectExisting(
            explicitOverride,
            [],
            runningExecutablePaths,
            userProfile,
            fileExists);

    public static string? SelectExisting(
        string? explicitOverride,
        IEnumerable<string> runningCodexExecutablePaths,
        IEnumerable<string> runningDesktopExecutablePaths,
        string userProfile,
        Func<string, bool> fileExists,
        IEnumerable<string>? searchDirectories = null)
    {
        ArgumentNullException.ThrowIfNull(runningCodexExecutablePaths);
        ArgumentNullException.ThrowIfNull(runningDesktopExecutablePaths);
        ArgumentException.ThrowIfNullOrWhiteSpace(userProfile);
        ArgumentNullException.ThrowIfNull(fileExists);

        explicitOverride = explicitOverride?.Trim().Trim('"');
        if (!string.IsNullOrWhiteSpace(explicitOverride) && Path.IsPathFullyQualified(explicitOverride)
            && explicitOverride.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && fileExists(explicitOverride))
        {
            return explicitOverride;
        }

        string? userCli = runningCodexExecutablePaths
            .Where(path => !path.Contains("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase))
            .Where(path => string.Equals(Path.GetFileName(path), "codex.exe", StringComparison.OrdinalIgnoreCase))
            .Where(fileExists)
            .OrderByDescending(path => path.Contains("\\OpenAI\\Codex\\bin\\", StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault();
        if (userCli is not null)
        {
            return userCli;
        }

        // Match native installations (including npm's vendor binary), never run a
        // shell shim or interpret an empty/relative PATH entry as the working directory.
        foreach (string entry in searchDirectories ?? [])
        {
            string directory = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
            if (!Path.IsPathFullyQualified(directory) ||
                directory.StartsWith(@"\\", StringComparison.Ordinal) ||
                directory.StartsWith("//", StringComparison.Ordinal) ||
                directory.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ||
                directory.TrimEnd('\\', '/').EndsWith(@"\WindowsApps", StringComparison.OrdinalIgnoreCase))
                continue;
            const string vendor = @"vendor\x86_64-pc-windows-msvc\codex\codex.exe";
            string npm = Path.Combine(directory, @"node_modules\@openai\codex");
            foreach (string candidate in new[] {
                Path.Combine(directory, "codex.exe"),
                Path.Combine(npm, @"node_modules\@openai\codex-win32-x64", vendor),
                Path.Combine(npm, vendor) })
                if (fileExists(candidate)) return candidate;
        }

        string sandboxCli = Path.Combine(userProfile, ".codex", ".sandbox-bin", "codex.exe");
        return fileExists(sandboxCli) ? sandboxCli : null;
    }

    private static IEnumerable<string> FindInstalledUserCliPaths()
    {
        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenAI",
            "Codex",
            "bin");
        if (!Directory.Exists(root))
        {
            return [];
        }

        try
        {
            return Directory.EnumerateFiles(root, "codex.exe", new EnumerationOptions
                {
                    RecurseSubdirectories = true, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                })
                .OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string? TryGetExecutablePath(Process process)
    {
        try
        {
            using (process)
            {
                return ProcessOwner.IsCurrentUserAndSession(process) ? process.MainModule?.FileName : null;
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception
            or UnauthorizedAccessException)
        {
            process.Dispose();
            return null;
        }
    }
}
