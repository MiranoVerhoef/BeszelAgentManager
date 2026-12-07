using System.Runtime.Versioning;
using Microsoft.Win32;

namespace BeszelAgentManager.Core;

public static class PawnIoPrerequisite
{
    public const string DownloadUrl = "https://pawnio.eu/";
    public const int MissingDriverExitCode = 61;

    // Match the agent's opt-in value; other sensor collectors do not require PawnIO.
    public static bool IsRequired(IEnumerable<string> environment) => environment.Any(value =>
        value.StartsWith("LHM=", StringComparison.OrdinalIgnoreCase) && value[4..].Trim() == "true");

    public static bool IsSupportedVersion(string? value) =>
        Version.TryParse(value, out var version) && version >= new Version(2, 0);

    [SupportedOSPlatform("windows")]
    public static bool IsInstalled() => IsInstalled(
        () => ReadVersion(RegistryView.Registry64),
        () => ReadVersion(RegistryView.Registry32));

    internal static bool IsInstalled(params Func<string?>[] readers)
    {
        // Same installation registration used by LibreHardwareMonitor. This is a
        // prerequisite check, not proof the kernel driver can access every sensor.
        foreach (var read in readers)
        {
            try
            {
                if (IsSupportedVersion(read())) return true;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                // Never assume a prerequisite is present when registration cannot be read.
            }
        }
        return false;
    }

    [SupportedOSPlatform("windows")]
    private static string? ReadVersion(RegistryView view)
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
        using var key = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO");
        return key?.GetValue("DisplayVersion") as string;
    }
}
