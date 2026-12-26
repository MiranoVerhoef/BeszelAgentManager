using BeszelAgentManager.Core;

namespace BeszelAgentManager.WinUI.Services;

// Friendly questions have positive semantics, including inverse SKIP_* flags.
// Only UI presentation/default suggestions change; stored values remain canonical.
internal static class PowerProfilePresentation
{
    public const string Normal = "Use normal";
    public const string Yes = "Yes";
    public const string No = "No";

    public static bool IsBoolean(string name) => name is "LHM" or "NVML" or "SKIP_GPU" or "SKIP_WIFI" or "DOCKER_IMAGE_CHECK";
    private static bool IsInverted(string name) => name is "SKIP_GPU" or "SKIP_WIFI";
    public static string Label(string name) => name switch
    {
        "LHM" => "Temperature monitoring", "NVML" => "NVIDIA NVML monitoring",
        "SKIP_GPU" => "GPU monitoring", "SKIP_WIFI" => "Wi-Fi signal monitoring",
        "DOCKER_IMAGE_CHECK" => "Container image checks", "SMART_INTERVAL" => "SMART check interval",
        "DISK_USAGE_CACHE" => "Disk usage cache", "DOCKER_TIMEOUT" => "Docker timeout",
        "SENSORS_TIMEOUT" => "Sensor timeout", "SMART_DEVICES" => "SMART devices",
        "SMART_DEVICES_SEPARATOR" => "SMART device separator", "NICS" => "Network interfaces",
        "SENSORS" => "Temperature sensors", "PRIMARY_SENSOR" => "Primary temperature sensor",
        "GPU_COLLECTOR" => "GPU collectors", "LOG_LEVEL" => "Agent logging",
        "EXCLUDE_SMART" => "Excluded SMART drives", "EXCLUDE_CONTAINERS" => "Excluded containers", _ => name,
    };

    public static string BooleanChoice(string name, string? value) => value is null ? Normal
        : (value == "true") != IsInverted(name) ? Yes : No;

    public static string? BooleanValue(string name, string choice) => choice == Normal ? null
        : ((choice == Yes) != IsInverted(name)) ? "true" : "false";

    public static void AddSuggestions(PowerProfileSettings settings, string name)
    {
        // Existing choices are never replaced. Suggestions are visible and editable
        // before Save; profiles do not become enabled by adding a row.
        var pair = name switch
        {
            "LHM" or "NVML" or "DOCKER_IMAGE_CHECK" => (Battery: "false", Plugged: "true"),
            "SKIP_GPU" or "SKIP_WIFI" => (Battery: "true", Plugged: "false"),
            "SMART_INTERVAL" => (Battery: "4h", Plugged: "1h"),
            "DISK_USAGE_CACHE" => (Battery: "10m", Plugged: "1m"),
            _ => (Battery: (string?)null, Plugged: (string?)null),
        };
        if (pair.Battery is not null && settings.Battery.Count < 12) settings.Battery.TryAdd(name, pair.Battery);
        if (pair.Plugged is not null && settings.PluggedIn.Count < 12) settings.PluggedIn.TryAdd(name, pair.Plugged);
    }

    public static IReadOnlyList<string> Available(IEnumerable<string> rows) => PowerProfilePolicy.Names
        .Except(rows, StringComparer.OrdinalIgnoreCase).OrderBy(Label).ToArray();
}
