using BeszelAgentManager.Core;
using Microsoft.Win32;
using System.Text.Json;

namespace BeszelAgentManager.WinUI.Services;

internal static class LegacyAgentMigrationService
{
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static LegacyAgentSnapshot Detect()
    {
        using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + LegacyAgentMigration.ServiceName);
        using var parameters = service?.OpenSubKey("Parameters");
        var environment = parameters?.GetValue("AppEnvironment");
        var extra = parameters?.GetValue("AppEnvironmentExtra");
        var winget = false;
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            winget |= uninstall?.GetSubKeyNames().Any(name => name.Equals(LegacyAgentMigration.PackageId, StringComparison.OrdinalIgnoreCase)
                || name.StartsWith(LegacyAgentMigration.PackageId + "_", StringComparison.OrdinalIgnoreCase)) == true;
        }
        return new(service is not null, parameters?.GetValue("Application", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "",
            service?.GetValue("ObjectName") as string ?? "",
            [.. environment as string[] ?? [], .. extra as string[] ?? []], winget,
            parameters?.GetValue("AppParameters") as string ?? "",
            environment is not null and not string[] || extra is not null and not string[]);
    }

    public static void ImportMissing(AgentConfig config, LegacyAgentImport import)
    {
        if (!import.Supported) throw new InvalidOperationException(import.Message);
        foreach (var (name, value) in import.Values)
        {
            switch (name.ToUpperInvariant())
            {
                case "KEY": if (string.IsNullOrWhiteSpace(config.Key)) config.Key = value; break;
                case "TOKEN": if (string.IsNullOrWhiteSpace(config.Token)) config.Token = value; break;
                case "HUB_URL": if (string.IsNullOrWhiteSpace(config.HubUrl)) config.HubUrl = value; break;
                case "LISTEN": if (config.Listen is null && int.TryParse(value, out var port)) config.Listen = port; break;
                default:
                    if (config.ExtraFields.ContainsKey(name.ToLowerInvariant())
                        || config.EnvCustom.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                        || config.EnvActiveNames.Contains(name, StringComparer.OrdinalIgnoreCase)) break;
                    config.ExtraFields[name.ToLowerInvariant()] = JsonSerializer.SerializeToElement(value);
                    config.EnvActiveNames.Add(name);
                    break;
            }
        }
    }
}
