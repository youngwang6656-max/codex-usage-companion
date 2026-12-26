namespace CodexUsageCompanion.Installation;

internal sealed class InstallFiles(InstallPaths paths)
{
    // Only files owned by our releases are moved or removed. Never sweep a parent
    // directory, recursive wildcard, unrelated user file or a linked destination.
    private static readonly string[] Owned =
    [
        InstallPaths.FileName, "CodexUsageCompanion.pdb", "CodexUsageCompanion.Core.pdb",
        "D3DCompiler_47_cor3.dll", "PenImc_cor3.dll", "PresentationNative_cor3.dll",
        "vcruntime140_cor3.dll", "wpfgfx_cor3.dll",
    ];

    private readonly string _work = paths.Directory + ".update-" + Guid.NewGuid().ToString("N");
    private readonly List<string> _moved = [];
    private string Staged => Path.Combine(_work, "new.exe");
    private string SettingsBackup => Path.Combine(_work, "settings.json");
    private bool _createdTarget, _newFile, _settingsSaved, _hadSettings, _uninstall, _createdWork;
    public bool Changed => _newFile || _moved.Count > 0;
    public bool OriginalFilesReady { get; private set; } = true;

    public void CheckTarget()
    {
        if (!Path.IsPathFullyQualified(paths.LocalData) || !Directory.Exists(paths.LocalData))
            throw new DirectoryNotFoundException();
        RejectLink(Path.GetDirectoryName(paths.Directory)!);
        RejectLink(paths.Directory);
        RejectLink(Path.GetDirectoryName(paths.Settings)!);
        RejectLink(paths.Settings);
        foreach (string name in Owned) RejectLink(Path.Combine(paths.Directory, name));
        Directory.CreateDirectory(_work);
        _createdWork = true;
        if (Directory.Exists(paths.Directory))
        {
            // Write access to the sibling staging directory does not imply write
            // access to an existing installation. Probe before stopping anything.
            string probe = Path.Combine(paths.Directory, Path.GetRandomFileName());
            using var file = new FileStream(probe, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 1, FileOptions.DeleteOnClose);
        }
    }

    public void Stage(string source)
    {
        File.Copy(source, Staged);
        File.SetAttributes(Staged, FileAttributes.Normal);
        PackageIntegrity.Verify(Staged);
    }

    public void Switch(bool install)
    {
        _uninstall = !install;
        if (!Directory.Exists(paths.Directory))
        {
            Directory.CreateDirectory(paths.Directory);
            _createdTarget = true;
        }
        _hadSettings = File.Exists(paths.Settings);
        if (_hadSettings)
        {
            File.Copy(paths.Settings, SettingsBackup);
            File.SetAttributes(SettingsBackup, FileAttributes.Normal);
        }
        _settingsSaved = true;

        OriginalFilesReady = false;
        foreach (string name in Owned)
        {
            string old = Path.Combine(paths.Directory, name);
            if (!File.Exists(old)) continue;
            Retry(() => File.Move(old, Path.Combine(_work, name)));
            _moved.Add(name);
        }
        if (!install) return;
        Retry(() => File.Move(Staged, paths.Executable));
        _newFile = true;
        PackageIntegrity.Verify(paths.Executable);
    }

    public void Rollback()
    {
        if (_newFile) Retry(() => File.Move(paths.Executable, Staged));
        foreach (string name in _moved.AsEnumerable().Reverse())
            Retry(() => File.Move(Path.Combine(_work, name), Path.Combine(paths.Directory, name)));
        OriginalFilesReady = true;
        if (_settingsSaved && _newFile)
        {
            RejectLink(Path.GetDirectoryName(paths.Settings)!);
            RejectLink(paths.Settings);
            if (_hadSettings)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(paths.Settings)!);
                // Avoid replacing an unchanged read-only settings file.
                if (!File.Exists(paths.Settings) || !SameContent(SettingsBackup, paths.Settings))
                    Retry(() => File.Copy(SettingsBackup, paths.Settings, overwrite: true));
            }
            else if (File.Exists(paths.Settings)) Retry(() => File.Delete(paths.Settings));
        }
        _uninstall = false;
    }

    private static bool SameContent(string backup, string current)
    {
        using var a = File.OpenRead(backup);
        using var b = File.OpenRead(current);
        return a.Length == b.Length && System.Security.Cryptography.SHA256.HashData(a)
            .AsSpan().SequenceEqual(System.Security.Cryptography.SHA256.HashData(b));
    }

    public bool Cleanup()
    {
        if (!_createdWork) return true;
        try
        {
            if ((_createdTarget || _uninstall) && Directory.Exists(paths.Directory) &&
                !Directory.EnumerateFileSystemEntries(paths.Directory).Any())
                Directory.Delete(paths.Directory);
            RejectLink(_work);
            foreach (string file in _moved) File.Delete(Path.Combine(_work, file));
            File.Delete(Staged);
            File.Delete(SettingsBackup);
            Directory.Delete(_work);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("Linked installation destination.");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { }
    }

    private static void Retry(Action action)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { action(); return; }
            catch (Exception e) when (attempt < 9 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200 + 50 * attempt);
            }
        }
    }
}
