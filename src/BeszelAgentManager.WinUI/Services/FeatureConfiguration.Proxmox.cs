using System.Text.Json;
using BeszelAgentManager.Core;

namespace BeszelAgentManager.WinUI.Services;

internal sealed record ProxmoxSetupValues(string Token, string Url, string Node, string? InsecureTls)
{
    public override string ToString() => "Proxmox setup (credentials hidden)";
}

internal static partial class FeatureConfiguration
{
    private static readonly string[] ProxmoxNames = ["PROXMOX_TOKEN", "PROXMOX_URL", "PROXMOX_NODE", "PROXMOX_INSECURE_TLS"];

    public static bool ProxmoxNeedsTlsConsent(string token, string url, string? insecureTls) => !string.IsNullOrWhiteSpace(token)
        && (insecureTls != "false" || url.Trim().StartsWith("http://", StringComparison.OrdinalIgnoreCase));

    public static string ProxmoxCertificateCheckSummary(string url, string? insecureTls) =>
        url.Trim().StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "Certificate checks: Off (HTTP)"
        : insecureTls == "false" ? "Certificate checks: On"
        : insecureTls == "true" ? "Certificate checks: Off" : "Certificate checks: Off (agent default)";

    // Read the same active/custom settings as the service builder, not a second store.
    public static ProxmoxSetupValues GetProxmoxSetup(AgentConfig config) => new(
        ReadProxmoxValue(config, "PROXMOX_TOKEN"), ReadProxmoxValue(config, "PROXMOX_URL"),
        ReadProxmoxValue(config, "PROXMOX_NODE"), ReadProxmoxValue(config, "PROXMOX_INSECURE_TLS"));

    private static string ReadProxmoxValue(AgentConfig config, string name)
    {
        if (config.EnvActiveNames.Any(n => n.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            && config.ExtraFields.TryGetValue(name.ToLowerInvariant(), out var raw)
            && AgentEnvironmentValue.TryFormat(raw, out var value) && AgentEnvironmentValue.ShouldInclude(name, value.Trim(), raw.ValueKind)) return value.Trim();
        return config.EnvCustom.FirstOrDefault(v => v.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(v.Value))?.Value.Trim() ?? "";
    }

    public static void ConfigureProxmox(AgentConfig config, ProxmoxSetupValues setup)
    {
        var values = new Dictionary<string, string>
        {
            ["PROXMOX_TOKEN"] = setup.Token.Trim(), ["PROXMOX_URL"] = setup.Url.Trim(),
            ["PROXMOX_NODE"] = setup.Node.Trim(), ["PROXMOX_INSECURE_TLS"] = setup.InsecureTls?.Trim() ?? "",
        };
        if (values["PROXMOX_TOKEN"].Length > 0)
            foreach (var (name, value) in values)
            {
                var validation = PrivilegedConfigurationValidator.ValidateOptionalValue(name, value);
                if (!validation.Success) throw new AgentConfigurationException(validation.Message);
            }
        // Validate first, then replace only these four settings. Never mark them applied.
        bool IsProxmox(string name) => ProxmoxNames.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);
        config.EnvActiveNames.RemoveAll(IsProxmox);
        config.EnvCustom.RemoveAll(v => IsProxmox(v.Name));
        foreach (var key in config.ExtraFields.Keys.Where(IsProxmox).ToArray()) config.ExtraFields.Remove(key);
        if (values["PROXMOX_TOKEN"].Length == 0) return; // Clearing the token removes this setup.
        foreach (var (name, value) in values.Where(p => p.Value.Length > 0))
        {
            config.EnvActiveNames.Add(name);
            config.ExtraFields[name.ToLowerInvariant()] = JsonSerializer.SerializeToElement(value);
        }
    }
}
