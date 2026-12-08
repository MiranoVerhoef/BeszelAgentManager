using System.Text.Json;

namespace BeszelAgentManager.WinUI.Services;

internal static class FeatureConfiguration
{
    public static bool IsLhmEnabled(AgentConfig config) =>
        (config.EnvActiveNames.Any(IsLhm) && config.GetEnvironmentValue("lhm").Trim() == "true")
        || config.EnvCustom.Any(entry => IsLhm(entry.Name) && entry.Value?.Trim() == "true");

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
