using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;

namespace CodexUsageCompanion.Installation;

public sealed class WindowsStartup
{
    private readonly InstallPaths paths;
    private readonly string _name;
    public WindowsStartup(InstallPaths paths) : this(paths, InstallPaths.Product) { }
    internal WindowsStartup(InstallPaths paths, string name)
    {
        this.paths = paths;
        _name = name;
        using var current = WindowsIdentity.GetCurrent();
        _sid = current.User!.Value;
    }
    private const int CreateOrUpdate = 6;
    private const int InteractiveToken = 3;
    private const int NotFound = unchecked((int)0x80070002);
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    private readonly string _sid;
    private object? _folder;
    private dynamic Folder => _folder ??= Connect();

    private static object Connect()
    {
        dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        service.Connect();
        return service.GetFolder(@"\");
    }

    public static string Definition(InstallPaths target, string user)
    {
        using Stream stream = typeof(WindowsStartup).Assembly.GetManifestResourceStream("StartupTask.xml")!;
        var xml = XDocument.Load(stream);
        foreach (var id in xml.Descendants(Ns + "UserId")) id.Value = user;
        xml.Descendants(Ns + "Command").Single().Value = target.Executable;
        xml.Descendants(Ns + "WorkingDirectory").Single().Value = target.Directory;
        return xml.ToString(SaveOptions.DisableFormatting);
    }

    public static bool Matches(string xml, string expectedExe, string sid, string account)
    {
        var task = XDocument.Parse(xml);
        XElement[] principals = task.Descendants(Ns + "Principal").ToArray();
        XElement[] actions = task.Descendants(Ns + "Actions").Elements().ToArray();
        if (principals.Length != 1 || actions.Length != 1 || actions[0].Name != Ns + "Exec") return false;
        string? user = (string?)principals[0].Element(Ns + "UserId");
        string? command = (string?)actions[0].Element(Ns + "Command");
        return (sid.Equals(user, StringComparison.OrdinalIgnoreCase)
                || account.Equals(user, StringComparison.OrdinalIgnoreCase))
            && string.Equals(command?.Trim('"'), expectedExe, StringComparison.OrdinalIgnoreCase)
            && (string?)actions[0].Element(Ns + "Arguments") == "--background";
    }

    private dynamic? OwnedTask()
    {
        dynamic task;
        try { task = Folder.GetTask(_name); }
        catch (COMException e) when (e.HResult == NotFound) { return null; }
        catch (FileNotFoundException) { return null; }

        using var identity = WindowsIdentity.GetCurrent();
        if (!Matches((string)task.Xml, paths.Executable, _sid, identity.Name))
            throw new UnauthorizedAccessException("This task belongs to another installation.");
        return task;
    }

    public StartupBackup? Capture()
    {
        dynamic? task = OwnedTask();
        return task is null ? null : new StartupBackup((string)task.Xml, (bool)task.Enabled);
    }

    public void Disable()
    {
        dynamic? task = OwnedTask();
        if (task is not null) task.Enabled = false;
    }

    public void Remove()
    {
        if (OwnedTask() is not null) Folder.DeleteTask(_name, 0);
    }

    public void Register()
    {
        _ = OwnedTask();
        RegisterXml(Definition(paths, _sid), true);
    }

    public void Restore(StartupBackup? original)
    {
        if (original is null) Remove();
        else if (Capture() != original) RegisterXml(original.Xml, original.Enabled);
    }

    private void RegisterXml(string xml, bool enabled)
    {
        dynamic task = Folder.RegisterTask(_name, xml, CreateOrUpdate, _sid,
            null, InteractiveToken, null);
        if ((bool)task.Enabled != enabled) task.Enabled = enabled;
        if (Capture()?.Enabled != enabled) throw new InvalidOperationException("Task readback failed.");
    }

    public void Run()
    {
        dynamic task = OwnedTask() ?? throw new FileNotFoundException();
        _ = task.Run(null);
    }
}
