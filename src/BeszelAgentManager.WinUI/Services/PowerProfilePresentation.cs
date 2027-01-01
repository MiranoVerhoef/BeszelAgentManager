using BeszelAgentManager.Core;

namespace BeszelAgentManager.WinUI.Services;

// Match Environment Tables: raw names and literal values, without inverting SKIP_*.
// Stored settings and editable paired suggestions are unchanged.
internal static class PowerProfilePresentation
{
    public const string Normal = "Use normal";
    public const string True = "true";
    public const string False = "false";

    public static bool IsBoolean(string name) => name is "LHM" or "NVML" or "SKIP_GPU" or "SKIP_WIFI" or "DOCKER_IMAGE_CHECK";
    public static string BooleanChoice(string? value) => value ?? Normal;

    public static string? BooleanValue(string choice) => choice switch
    {
        Normal => null,
        True => True,
        False => False,
        _ => throw new ArgumentException("Choose true, false or Use normal.", nameof(choice)),
    };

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
        .Except(rows, StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.Ordinal).ToArray();
}
