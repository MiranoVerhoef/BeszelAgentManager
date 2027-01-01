using System.Text.Json;

namespace BeszelAgentManager.WinUI.Services;

internal static partial class FeatureConfiguration
{
    public static bool IsSmartDisabled(AgentConfig config) => SmartDevicesValue(config) == "";

    public static bool HasManualSmartDevices(AgentConfig config) => SmartDevicesValue(config) is { Length: > 0 };

    private static string? SmartDevicesValue(AgentConfig config)
    {
        // Match helper precedence: a mapped active value wins over custom entries.
        if (config.EnvActiveNames.Any(IsSmartDevices) && config.ExtraFields.TryGetValue("smart_devices", out var value)
            && value.ValueKind != JsonValueKind.Null && BeszelAgentManager.Core.AgentEnvironmentValue.TryFormat(value, out var text)) return text.Trim();
        return config.EnvCustom.FirstOrDefault(entry => IsSmartDevices(entry.Name) && entry.Value is not null)?.Value.Trim();
    }

    public static void EnableSmartDiscovery(AgentConfig config)
    {
        // An explicitly empty SMART_DEVICES disables upstream discovery. Remove
        // only those empty entries, not manual targets, separators, exclusions,
        // polling intervals, or unrelated settings.
        if (string.IsNullOrWhiteSpace(config.GetEnvironmentValue("smart_devices")))
            config.EnvActiveNames.RemoveAll(IsSmartDevices);
        config.EnvCustom.RemoveAll(entry => IsSmartDevices(entry.Name) && string.IsNullOrWhiteSpace(entry.Value));
    }

    private static bool IsSmartDevices(string? name) => string.Equals(name?.Trim(), "SMART_DEVICES", StringComparison.OrdinalIgnoreCase);

    public static bool IsLhmEnabled(AgentConfig config)
    {
        // Match service precedence; an active false must not be hidden by a
        // duplicate custom true when displaying the compact configuration state.
        if (config.EnvActiveNames.Any(IsLhm) && config.ExtraFields.TryGetValue("lhm", out var raw)
            && BeszelAgentManager.Core.AgentEnvironmentValue.TryFormat(raw, out var value)
            && !string.IsNullOrWhiteSpace(value)) return value.Trim() == "true";
        return config.EnvCustom.FirstOrDefault(entry => IsLhm(entry.Name) && !string.IsNullOrWhiteSpace(entry.Value))?.Value.Trim() == "true";
    }

    public static void EnableLhm(AgentConfig config)
    {
        // Canonicalize only LHM. Keep other variables and applied fingerprints intact.
        config.EnvActiveNames.RemoveAll(IsLhm);
        config.EnvActiveNames.Add("LHM");
        config.EnvCustom.RemoveAll(entry => IsLhm(entry.Name));
        using var value = JsonDocument.Parse("\"true\"");
        config.ExtraFields["lhm"] = value.RootElement.Clone();
    }

    private static bool IsLhm(string? name) => string.Equals(name?.Trim(), "LHM", StringComparison.OrdinalIgnoreCase);
}
