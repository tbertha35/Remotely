using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Remotely.Agent.Services;

/// <summary>
/// Creates temp folders that only administrators can access.  Files that will be
/// executed by the service must not be placed where a standard user could swap them.
/// </summary>
public static class PrivateDirectory
{
    public static string Create()
    {
        var path = Path.Combine(Path.GetTempPath(), $"Remotely-{Guid.NewGuid():N}");

        if (OperatingSystem.IsWindows())
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.IsSystem)
            {
                new DirectoryInfo(path).Create(CreateDirectorySecurity());
            }
            else
            {
                Directory.CreateDirectory(path);
            }
        }
        else
        {
            Directory.CreateDirectory(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    [SupportedOSPlatform("windows")]
    public static FileSecurity CreateFileSecurity()
    {
        var security = new FileSecurity();
        AddRules(security, InheritanceFlags.None);
        return security;
    }

    [SupportedOSPlatform("windows")]
    private static DirectorySecurity CreateDirectorySecurity()
    {
        var security = new DirectorySecurity();
        AddRules(security, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
        return security;
    }

    [SupportedOSPlatform("windows")]
    private static void AddRules(FileSystemSecurity security, InheritanceFlags inheritance)
    {
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
        {
            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(sid, null),
                FileSystemRights.FullControl,
                inheritance,
                PropagationFlags.None,
                AccessControlType.Allow));
        }
    }
}
