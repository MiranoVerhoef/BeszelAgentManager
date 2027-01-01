using System.Text.Json;
using System.Text.RegularExpressions;

namespace BeszelAgentManager.Core;

public static class PrivilegedConfigurationValidator
{
    private static readonly HashSet<string> ReservedAgentVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "KEY",
        "TOKEN",
        "HUB_URL",
        "LISTEN",
    };

    private static readonly HashSet<string> SupportedOptionalVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "ALL_PROXY",
        "CA_CERT_FILE",
        "DISABLE_SSH",
        "DISK_USAGE_CACHE",
        "DOCKER_HOST",
        "DOCKER_IMAGE_CHECK",
        "DOCKER_STOPPED_CONTAINERS",
        "DOCKER_TIMEOUT",
        "EXCLUDE_CONTAINERS",
        "EXCLUDE_SMART",
        "EXIT_ON_DNS_ERROR",
        "EXTRA_FILESYSTEMS",
        "FILESYSTEM",
        "GPU_COLLECTOR",
        "INTEL_GPU_DEVICE",
        "LHM",
        "LOG_LEVEL",
        "MEM_CALC",
        "NETWORK",
        "NICS",
        "NVML",
        "PACKAGE_UPDATES_INTERVAL",
        "PRIMARY_SENSOR",
        "PROXMOX_INSECURE_TLS",
        "PROXMOX_NODE",
        "PROXMOX_TOKEN",
        "PROXMOX_URL",
        "SENSORS",
        "SENSORS_TIMEOUT",
        "SERVICE_PATTERNS",
        "SKIP_GPU",
        "SKIP_SYSTEMD",
        "SKIP_SYSTEMD_LOGS",
        "SKIP_WIFI",
        "SMART_DEVICES",
        "SMART_DEVICES_SEPARATOR",
        "SMART_INTERVAL",
        "SYS_SENSORS",
        "SYSTEM_NAME",
        "ZFS_INTERVAL",
    };

    public static ConfigurationValidationResult Validate(JsonElement config)
    {
        if (config.ValueKind != JsonValueKind.Object)
        {
            return ConfigurationValidationResult.Failed("Configuration must be a JSON object.");
        }

        foreach (var propertyName in new[] { "key", "token", "hub_url", "hub_url_ip_fallback" })
        {
            if (config.TryGetProperty(propertyName, out var value)
                && value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            {
                return ConfigurationValidationResult.Failed($"{propertyName} must be text.");
            }

            if (value.ValueKind == JsonValueKind.String
                && !IsSafeValue(value.GetString(), 16 * 1024))
            {
                return ConfigurationValidationResult.Failed($"{propertyName} contains unsupported characters or is too long.");
            }
        }

        foreach (var propertyName in new[] { "hub_url", "hub_url_ip_fallback" })
        {
            // A disabled, cached fallback is not used by the agent. Still reject
            // control characters/types above, and validate its URL before enabling.
            if (propertyName == "hub_url_ip_fallback" && (!config.TryGetProperty("hub_url_ip_fallback_enabled", out var enabled) || enabled.ValueKind != JsonValueKind.True)) continue;
            var value = config.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
                ? property.GetString()?.Trim()
                : null;
            if (!string.IsNullOrEmpty(value) && !IsSupportedHubUrl(value))
            {
                return ConfigurationValidationResult.Failed($"{propertyName} must be a complete http://, https://, ws:// or wss:// URL without embedded credentials.");
            }
        }

        if (config.TryGetProperty("listen", out var listen)
            && listen.ValueKind != JsonValueKind.Null)
        {
            var validPort = listen.ValueKind switch
            {
                JsonValueKind.Number => listen.TryGetInt32(out var numericPort)
                    && numericPort is >= 1 and <= 65535,
                JsonValueKind.String => IsSafeValue(listen.GetString(), 16 * 1024)
                    && int.TryParse(listen.GetString(), out var textPort)
                    && textPort is >= 1 and <= 65535,
                _ => false,
            };
            if (!validPort)
            {
                return ConfigurationValidationResult.Failed("listen must be a port number from 1 through 65535 without control characters.");
            }
        }

        if (config.TryGetProperty("env_active_names", out var activeNames))
        {
            if (activeNames.ValueKind != JsonValueKind.Array || activeNames.GetArrayLength() > 64)
            {
                return ConfigurationValidationResult.Failed("env_active_names must contain at most 64 entries.");
            }

            var activeIndex = -1;
            foreach (var item in activeNames.EnumerateArray())
            {
                activeIndex++;
                var name = item.ValueKind == JsonValueKind.String ? item.GetString()?.Trim() : null;
                if (string.IsNullOrWhiteSpace(name) || name.Length > 128)
                {
                    return ConfigurationValidationResult.Failed($"env_active_names[{activeIndex}] contains an invalid name.");
                }
                if (!IsSupportedOptionalVariable(name))
                {
                    var knownLegacy = name is "TOKEN_FILE" or "KEY_FILE" or "DATA_DIR" ? $" ({name})" : "";
                    return ConfigurationValidationResult.Failed($"env_active_names[{activeIndex}]{knownLegacy} is unsupported. Remove that entry from Environment Tables; use the Connection fields for the public key, token, Hub URL and port.");
                }

                var configName = name.ToLowerInvariant();
                if (config.TryGetProperty(configName, out var activeValue))
                {
                    if (!AgentEnvironmentValue.TryFormat(activeValue, out var mappedValue)
                        || !IsSafeValue(mappedValue, 16 * 1024))
                    {
                        return ConfigurationValidationResult.Failed($"{configName} contains unsupported characters or is too long.");
                    }
                    if (string.Equals(name, "CA_CERT_FILE", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(mappedValue)
                        && !IsAbsoluteLocalPath(mappedValue))
                    {
                        return ConfigurationValidationResult.Failed("ca_cert_file must be an absolute path on a local drive.");
                    }
                    var optional = ValidateOptionalValue(name, mappedValue, activeValue.ValueKind);
                    if (!optional.Success) return optional;
                }
            }
        }

        if (config.TryGetProperty("env_custom", out var customVariables))
        {
            if (customVariables.ValueKind != JsonValueKind.Array || customVariables.GetArrayLength() > 64)
            {
                return ConfigurationValidationResult.Failed("env_custom must contain at most 64 entries.");
            }

            var customIndex = -1;
            foreach (var item in customVariables.EnumerateArray())
            {
                customIndex++;
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("name", out var nameProperty)
                    || !item.TryGetProperty("value", out var valueProperty)
                    || nameProperty.ValueKind != JsonValueKind.String)
                {
                    return ConfigurationValidationResult.Failed($"env_custom[{customIndex}] must contain a name and a value.");
                }

                var name = nameProperty.GetString()?.Trim() ?? string.Empty;
                if (!AgentEnvironmentValue.TryFormat(valueProperty, out var value)
                    || !Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]{0,127}\z", RegexOptions.CultureInvariant)
                    || !IsSafeValue(value, 16 * 1024))
                {
                    return ConfigurationValidationResult.Failed($"env_custom[{customIndex}] has an invalid name/value, control characters, or an oversized value.");
                }
                if (IsDeniedCustomVariable(name))
                {
                    return ConfigurationValidationResult.Failed($"env_custom[{customIndex}].name is reserved or unsupported. Remove that entry from Environment Tables; use Connection for the public key, token, Hub URL and port.");
                }
                if (string.Equals(name, "CA_CERT_FILE", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(value)
                    && !IsAbsoluteLocalPath(value))
                {
                    return ConfigurationValidationResult.Failed("CA_CERT_FILE must be an absolute path on a local drive.");
                }
                var optional = ValidateOptionalValue(name, value, valueProperty.ValueKind);
                if (!optional.Success) return optional;
            }
        }

        return ConfigurationValidationResult.Successful;
    }

    public static bool IsSupportedOptionalVariable(string name) =>
        SupportedOptionalVariables.Contains(name);

    public static ConfigurationValidationResult ValidateOptionalValue(string name, string value, JsonValueKind kind = JsonValueKind.String)
    {
        if (!IsSupportedOptionalVariable(name)) return ConfigurationValidationResult.Failed("Unsupported environment variable.");
        if (!IsSafeValue(value, 16 * 1024)) return ConfigurationValidationResult.Failed("Environment value contains control characters or is too long.");
        value = value.Trim();
        if (value.Length == 0) return ConfigurationValidationResult.Successful; // Unset: keep upstream defaults.
        name = name.ToUpperInvariant();
        if (name is "DOCKER_STOPPED_CONTAINERS" or "PROXMOX_INSECURE_TLS" && value is not ("true" or "false"))
            return ConfigurationValidationResult.Failed($"{name} must be true or false (or empty for the agent default).");
        if (name is "PROXMOX_TOKEN" or "PROXMOX_URL" or "PROXMOX_NODE" && kind is not (JsonValueKind.String or JsonValueKind.Null))
            return ConfigurationValidationResult.Failed($"{name} must be text.");
        if (name == "PROXMOX_TOKEN")
        {
            var token = value.StartsWith("PVEAPIToken=", StringComparison.Ordinal) ? value[12..] : value;
            if (!Regex.IsMatch(token, @"\A[^\s@!=]+@[^\s@!=]+![A-Za-z][A-Za-z0-9._-]*=\S+\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
                return ConfigurationValidationResult.Failed("PROXMOX_TOKEN must use USER@REALM!TOKENID=SECRET format. The value is not logged.");
        }
        if (name == "PROXMOX_URL")
        {
            // Upstream also accepts a bare host:port and defaults its scheme to HTTPS.
            var url = value.Contains("://", StringComparison.Ordinal) ? value : "https://" + value;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
                || string.IsNullOrWhiteSpace(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)
                || uri.Query.Length != 0 || uri.Fragment.Length != 0)
                return ConfigurationValidationResult.Failed("PROXMOX_URL must be an HTTP/HTTPS API address without embedded credentials, query or fragment.");
        }
        if (name == "PROXMOX_NODE" && !Regex.IsMatch(value, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,252}\z", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)))
            return ConfigurationValidationResult.Failed("PROXMOX_NODE must be a node name using letters, numbers, dots, underscores or hyphens; leave empty for auto-detection.");
        return ConfigurationValidationResult.Successful;
    }

    public static bool IsUnsafeAppliedVariable(string name) =>
        !ReservedAgentVariables.Contains(name) && !SupportedOptionalVariables.Contains(name);

    public static bool IsDeniedCustomVariable(string name) =>
        ReservedAgentVariables.Contains(name) || !SupportedOptionalVariables.Contains(name);

    private static bool IsSafeValue(string? value, int maximumLength) =>
        value is not null
        && value.Length <= maximumLength
        && value.IndexOfAny(['\0', '\r', '\n']) < 0;

    private static bool IsAbsoluteLocalPath(string value) =>
        Regex.IsMatch(value, @"\A[A-Za-z]:\\", RegexOptions.CultureInvariant)
        && !value.StartsWith(@"\\", StringComparison.Ordinal)
        && !value.StartsWith(@"\\?\", StringComparison.Ordinal)
        && !value.StartsWith(@"\\.\", StringComparison.Ordinal);

    public static bool IsSupportedHubUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && !string.IsNullOrWhiteSpace(uri.Host)
        && uri.Scheme is "http" or "https" or "ws" or "wss"
        && string.IsNullOrEmpty(uri.UserInfo);
}

public readonly record struct ConfigurationValidationResult(bool Success, string Message)
{
    public static ConfigurationValidationResult Successful => new(true, string.Empty);
    public static ConfigurationValidationResult Failed(string message) => new(false, message);
}
