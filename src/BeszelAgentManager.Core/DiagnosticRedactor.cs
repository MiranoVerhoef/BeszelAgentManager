using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BeszelAgentManager.Core;

/// <summary>Best-effort export minimization, not a guarantee of anonymity.</summary>
public static class DiagnosticRedactor
{
    private const string Hidden = "[redacted]";

    public static string Configuration(JsonElement root) => RedactNode(root, null)?.ToJsonString(
        new JsonSerializerOptions { WriteIndented = true }) ?? "null";

    private static JsonNode? RedactNode(JsonElement value, string? property) =>
        property is not null && (property.Equals("value", StringComparison.OrdinalIgnoreCase)
            || Regex.IsMatch(property, "key|token|password|passphrase|secret|credential|proxy", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
        ? JsonValue.Create(Hidden) : value.ValueKind switch
    {
        JsonValueKind.Object => new JsonObject(value.EnumerateObject().Select(p =>
            KeyValuePair.Create<string, JsonNode?>(p.Name, RedactNode(p.Value, p.Name)))),
        JsonValueKind.Array => new JsonArray(value.EnumerateArray().Select(v => RedactNode(v, property)).ToArray()),
        JsonValueKind.String => JsonValue.Create(
            (property == "env_active_names" || property == "name") && PrivilegedConfigurationValidator.IsSupportedOptionalVariable(value.GetString() ?? "")
                ? value.GetString() : Hidden),
        _ => JsonNode.Parse(value.GetRawText()),
    };

    public static IEnumerable<string> ConfiguredStrings(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.String)
        {
            var value = root.GetString();
            if (value is { Length: >= 4 }) yield return value;
        }
        else if (root.ValueKind == JsonValueKind.Object)
            foreach (var property in root.EnumerateObject())
                foreach (var text in ConfiguredStrings(property.Value)) yield return text;
        else if (root.ValueKind == JsonValueKind.Array)
            foreach (var item in root.EnumerateArray())
                foreach (var text in ConfiguredStrings(item)) yield return text;
    }

    public static string Text(string text, IEnumerable<string>? configuredValues = null)
    {
        if (configuredValues is not null)
            foreach (var value in configuredValues.Where(v => v.Length >= 4).Distinct().OrderByDescending(v => v.Length))
                text = text.Replace(value, Hidden, StringComparison.Ordinal);
        text = Replace(text, @"-----BEGIN [^-\r\n]*PRIVATE KEY-----[\s\S]*?(?:-----END [^-\r\n]*PRIVATE KEY-----|\z)", Hidden);
        // Drop the remainder of credential-bearing lines, including quoted CLI arguments.
        text = Replace(text, @"(?im)^.*(?:\b(?:KEY|TOKEN|PROXMOX_TOKEN|PVEAPIToken|PASSWORD|PASSPHRASE|ALL_PROXY|AUTHORIZATION|GITHUB_TOKEN(?:_ENC)?)\b\s*[:=]|--(?:key|token|password)\b)[^\r\n]*", "[credential-bearing line redacted]");
        text = Replace(text, @"(?i)\b(?:https?|wss?|socks5h?)://[^\s<>""']+", "[URL redacted]");
        text = Replace(text, @"(?i)ssh-(?:rsa|ed25519)\s+[A-Za-z0-9+/=]+", "[public key redacted]");
        text = Replace(text, @"\b(?:gh[pousr]_[A-Za-z0-9_]+|github_pat_[A-Za-z0-9_]+)\b", Hidden);
        text = Replace(text, @"\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\b", Hidden);
        return Replace(text, @"(?i)\b[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}\b", Hidden);
    }

    private static string Replace(string text, string pattern, string replacement) =>
        Regex.Replace(text, pattern, replacement, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
}
