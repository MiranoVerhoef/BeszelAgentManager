using System.Text.Json;

namespace BeszelAgentManager.Core;

public static class AgentEnvironmentValue
{
    public static bool IsSensitive(string name) => name.Equals("ALL_PROXY", StringComparison.OrdinalIgnoreCase)
        || name.Equals("PROXMOX_TOKEN", StringComparison.OrdinalIgnoreCase);

    // Unlike other optional values, an empty SMART_DEVICES explicitly disables
    // collection upstream and must not silently become automatic discovery.
    public static bool ShouldInclude(string name, string value, JsonValueKind kind = JsonValueKind.String) =>
        !string.IsNullOrWhiteSpace(value) || kind == JsonValueKind.String && string.Equals(name, "SMART_DEVICES", StringComparison.OrdinalIgnoreCase);

    // Beszel flags require lowercase true/false; false is an explicit override.
    public static bool TryFormat(JsonElement value, out string text)
    {
        text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty,
        };
        return value.ValueKind is JsonValueKind.String or JsonValueKind.Number
            or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null;
    }
}
