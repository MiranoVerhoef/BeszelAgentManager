using System.Text.Json;

namespace BeszelAgentManager.Core;

public static class AgentEnvironmentBuilder
{
    public static string[] Build(JsonElement config)
    {
        var validation = PrivilegedConfigurationValidator.Validate(config);
        if (!validation.Success) throw new AgentConfigurationException(validation.Message);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Add("KEY", "key"); Add("TOKEN", "token"); Add("HUB_URL", "hub_url"); Add("LISTEN", "listen");
        if (config.TryGetProperty("env_active_names", out var active))
            foreach (var item in active.EnumerateArray())
            {
                var name = item.GetString()!.Trim();
                // The policy is the mapping authority. No arbitrary process variable
                // can enter via a new picker entry or an unrecognized config property.
                if (PrivilegedConfigurationValidator.IsSupportedOptionalVariable(name)) Add(name, name.ToLowerInvariant());
            }
        if (config.TryGetProperty("env_custom", out var custom))
            foreach (var item in custom.EnumerateArray())
            {
                var name = item.GetProperty("name").GetString()!.Trim();
                var raw = item.GetProperty("value");
                if (PrivilegedConfigurationValidator.IsDeniedCustomVariable(name) || values.ContainsKey(name)
                    || !AgentEnvironmentValue.TryFormat(raw, out var text)) continue;
                var value = text.Trim();
                if (AgentEnvironmentValue.ShouldInclude(name, value, raw.ValueKind)) values[name] = value;
            }
        return values.Select(pair => $"{pair.Key}={pair.Value}").ToArray();

        void Add(string name, string key)
        {
            if (!config.TryGetProperty(key, out var raw) || !AgentEnvironmentValue.TryFormat(raw, out var text)) return;
            var value = text.Trim();
            if (AgentEnvironmentValue.ShouldInclude(name, value, raw.ValueKind)) values[name] = value;
        }
    }
}
