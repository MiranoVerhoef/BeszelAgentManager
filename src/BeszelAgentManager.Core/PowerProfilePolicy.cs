using System.Text.Json.Serialization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BeszelAgentManager.Core;

public enum LaptopPowerSource { Unknown, Battery, PluggedIn }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PowerProfileSettings
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("battery")] public Dictionary<string, string> Battery { get; set; } = [];
    [JsonPropertyName("plugged_in")] public Dictionary<string, string> PluggedIn { get; set; } = [];
}

public sealed class PowerProfileStatus
{
    public bool Available { get; set; } = true;
    public int Revision { get; set; }
    public PowerProfileSettings Settings { get; set; } = new();
    public string PowerSource { get; set; } = "Unknown";
    public string ActiveProfile { get; set; } = "Normal settings";
    public string Message { get; set; } = "Power profiles are off.";
}

public static class PowerProfilePolicy
{
    // Collection only. Credentials, connections, file locations, SSH and process
    // environment controls can never be selected by a power profile.
    public static IReadOnlyList<string> Names { get; } = Array.AsReadOnly(new[]
    {
        "DISK_USAGE_CACHE", "DOCKER_IMAGE_CHECK", "DOCKER_TIMEOUT", "EXCLUDE_CONTAINERS",
        "EXCLUDE_SMART", "GPU_COLLECTOR", "LHM", "LOG_LEVEL", "NICS", "NVML",
        "PRIMARY_SENSOR", "SENSORS", "SENSORS_TIMEOUT", "SKIP_GPU", "SKIP_WIFI",
        "SMART_DEVICES", "SMART_DEVICES_SEPARATOR", "SMART_INTERVAL",
    });
    private static readonly HashSet<string> Allowed = new(Names, StringComparer.OrdinalIgnoreCase);
    public static bool IsAllowed(string name) => Allowed.Contains(name);

    public static void ValidateAppliedEnvironment(IEnumerable<string> environment)
    {
        _ = NormalizeAppliedEnvironment(environment);
    }

    public static string[] NormalizeAppliedEnvironment(IEnumerable<string> environment)
    {
        var entries = environment.ToArray();
        var count = entries.Length;
        // Only trailing REG_MULTI_SZ terminators are harmless. An empty element
        // inside a block would end the native environment; never activate later entries.
        while (count > 0 && entries[count - 1] == string.Empty) count--;
        var result = entries[..count];
        foreach (var entry in result)
        {
            if (entry is null) throw new InvalidDataException("Invalid applied service entry.");
            var split = entry.IndexOf('=');
            if (split <= 0 || split > 128 || PrivilegedConfigurationValidator.IsUnsafeAppliedVariable(entry[..split])
                || entry.Length > 16 * 1024 + 129 || entry.Any(c => c is '\0' or '\r' or '\n'))
                throw new InvalidDataException("Applied agent environment is unsafe. Apply normal agent settings before using profiles.");
        }
        return result;
    }

    public static PowerProfileSettings Normalize(PowerProfileSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var result = new PowerProfileSettings { Enabled = settings.Enabled, Battery = Validate(settings.Battery), PluggedIn = Validate(settings.PluggedIn) };
        // Settings are nested as an escaped string inside the bounded pipe request.
        if (JsonSerializer.SerializeToUtf8Bytes(result, PowerProfileJsonContext.Default.PowerProfileSettings).Length > 7 * 1024) throw new InvalidDataException("Power profiles are too large. Shorten the values or remove some overrides.");
        return result;
    }

    private static Dictionary<string, string> Validate(Dictionary<string, string>? values)
    {
        if (values is null || values.Count > 12) throw new InvalidDataException("Each power profile supports at most 12 overrides.");
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in values)
        {
            if (!Allowed.Contains(name) || !PrivilegedConfigurationValidator.IsSupportedOptionalVariable(name)
                || value is null || value.Length > 256 || value.Any(c => c is '\0' or '\r' or '\n')
                || !result.TryAdd(name.ToUpperInvariant(), value))
                throw new InvalidDataException("A power-profile name or value is unsupported, duplicated or too long.");
            if (string.IsNullOrWhiteSpace(value) && name.ToUpperInvariant() is not ("SMART_DEVICES" or "NICS"))
                throw new InvalidDataException($"{name} needs a value. Remove the override to use normal settings.");
            if (name.ToUpperInvariant() is "LHM" or "NVML" or "SKIP_GPU" or "SKIP_WIFI" or "DOCKER_IMAGE_CHECK"
                && value is not ("true" or "false"))
                throw new InvalidDataException($"{name} must be true or false.");
            if (name.Equals("LOG_LEVEL", StringComparison.OrdinalIgnoreCase) && value is not ("debug" or "info" or "warn" or "error"))
                throw new InvalidDataException("LOG_LEVEL must be debug, info, warn or error.");
            if (name.ToUpperInvariant() is "SMART_INTERVAL" or "SENSORS_TIMEOUT" or "DOCKER_TIMEOUT" or "DISK_USAGE_CACHE")
            {
                var seconds = DurationSeconds(value);
                var minimum = name.Equals("SMART_INTERVAL", StringComparison.OrdinalIgnoreCase) ? 60m : 0m;
                if (seconds < minimum || seconds > 30m * 24m * 60m * 60m)
                    throw new InvalidDataException($"{name} needs a valid duration up to 720h (SMART_INTERVAL minimum: 1m).");
            }
            if (name.Equals("GPU_COLLECTOR", StringComparison.OrdinalIgnoreCase)
                && value.Split(',').Any(part => part is not ("nvtop" or "nvml" or "intel_sysfs" or "intel_gpu_top" or "amd_sysfs" or "rocm-smi")))
                throw new InvalidDataException("GPU_COLLECTOR must list supported collector names, separated by commas without spaces.");
        }
        return result;
    }

    private static decimal DurationSeconds(string value)
    {
        if (value == "0") return 0;
        var matches = Regex.Matches(value, @"([0-9]+(?:\.[0-9]+)?)(ns|us|µs|ms|s|m|h)", RegexOptions.CultureInvariant);
        if (matches.Count == 0 || string.Concat(matches.Select(m => m.Value)) != value) return -1;
        decimal total = 0;
        foreach (Match match in matches)
        {
            if (!decimal.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var number)) return -1;
            var multiplier = match.Groups[2].Value switch { "h" => 3600m, "m" => 60m, "s" => 1m, "ms" => .001m, "us" or "µs" => .000001m, _ => .000000001m };
            try { total = checked(total + number * multiplier); } catch (OverflowException) { return -1; }
        }
        return total;
    }

    public static Dictionary<string, string> Collection(IEnumerable<string> environment)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in environment)
        {
            var split = entry.IndexOf('=');
            if (split <= 0 || !IsAllowed(entry[..split])) continue;
            var value = entry[(split + 1)..];
            if (value.Length > 16 * 1024 || value.Any(c => c is '\0' or '\r' or '\n')) throw new InvalidDataException("Invalid applied collection value.");
            result[entry[..split].ToUpperInvariant()] = value;
        }
        return result;
    }

    public static string[] Compose(IEnumerable<string> current, IReadOnlyDictionary<string, string> normal,
        PowerProfileSettings settings, LaptopPowerSource source)
    {
        var values = new Dictionary<string, string>(normal, StringComparer.OrdinalIgnoreCase);
        if (settings.Enabled && source != LaptopPowerSource.Unknown)
            foreach (var pair in source == LaptopPowerSource.Battery ? settings.Battery : settings.PluggedIn) values[pair.Key] = pair.Value;
        return NormalizeAppliedEnvironment(current).Where(entry => { var split = entry.IndexOf('='); return split <= 0 || !IsAllowed(entry[..split]); })
            .Concat(values.Select(pair => $"{pair.Key}={pair.Value}"))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static bool Same(IReadOnlyDictionary<string, string> first, IReadOnlyDictionary<string, string> second) =>
        first.Count == second.Count && first.All(pair => second.TryGetValue(pair.Key, out var value) && value == pair.Value);

    public static PowerProfilePlan Plan(string[] actual, IReadOnlyDictionary<string, string> normal,
        IReadOnlyDictionary<string, string> lastWritten, PowerProfileSettings settings, LaptopPowerSource source, bool running)
    {
        actual = NormalizeAppliedEnvironment(actual);
        var current = Collection(actual);
        if (!Same(current, lastWritten)) return new(actual, false, false, true);
        if (settings.Enabled && source == LaptopPowerSource.Unknown) return new(actual, false, false, false);
        var desired = Compose(actual, normal, settings, source);
        var changed = !Same(current, Collection(desired));
        return new(desired, changed, changed && running, false);
    }
}

public sealed record PowerProfilePlan(string[] Environment, bool NeedsApply, bool Restart, bool ExternalChange);

[JsonSerializable(typeof(PowerProfileSettings))]
internal partial class PowerProfileJsonContext : JsonSerializerContext;

// Pure, testable 30-second stability window. Unknown readings invalidate pending
// transitions but never select a different profile or cause a restart.
public sealed class PowerSourceDebouncer
{
    private LaptopPowerSource _candidate;
    private DateTimeOffset _since;
    public void Reset() { _candidate = LaptopPowerSource.Unknown; _since = default; }
    public bool IsStable(LaptopPowerSource source, DateTimeOffset now)
    {
        if (source == LaptopPowerSource.Unknown) { Reset(); return false; }
        if (source != _candidate || now < _since) { _candidate = source; _since = now; return false; }
        return now - _since >= TimeSpan.FromSeconds(30);
    }
}
