using System.Text.Json;
using System.Text.RegularExpressions;

namespace BeszelAgentManager.Core;

public sealed class SmartDiagnosticReport
{
    public string Message { get; set; } = string.Empty;
    public List<SmartDeviceDiagnostic> Devices { get; set; } = [];
    public bool Truncated { get; set; }
}

public sealed class SmartDeviceDiagnostic
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string State { get; set; } = "Unavailable";
    public string Message { get; set; } = string.Empty;
}

// Device names are obtained only from our own scan. This is deliberately not a
// general smartctl command builder: unsupported controllers are displayed, not probed.
public static partial class SmartDiagnostics
{
    public const int MaximumDevices = 16;
    public const int MaximumJsonCharacters = 512 * 1024;
    public const string ExecutableSha256 = "b5db94e5082c042be44994b7a4fa8f7b5c8e713b2ab1c9a560d8f7a7995ea27d";

    public static bool AcceptsRequest(BrokerRequest request) =>
        request.Action == "smart.diagnose" && request.Arguments is not { Count: > 0 };

    public static bool CanRead(SmartDeviceDiagnostic device) =>
        DeviceName().IsMatch(device.Name) && device.Type is "ata" or "scsi" or "sat" or "nvme";

    public static string[] ReadArguments(SmartDeviceDiagnostic device)
    {
        if (!CanRead(device)) throw new ArgumentException("Unsupported SMART diagnostic target.");
        return ["--all", "--json", "--nocheck=standby,3", "--device", device.Type, device.Name];
    }

    public static SmartDiagnosticReport ParseScan(string json, int exitCode)
    {
        using var document = Parse(json);
        var root = document.RootElement;
        if ((exitCode & 7) != 0)
            throw new InvalidDataException("SMART device discovery did not complete. No drive health is being claimed.");
        if (!root.TryGetProperty("devices", out var devices))
        {
            // smartctl 7.5 does not emit an empty devices array. Its scan may also
            // return zero after an OS discovery error, so do not call this healthy
            // or assert that the machine has no physical drives.
            if (root.TryGetProperty("smartctl", out var tool) && tool.ValueKind == JsonValueKind.Object
                && tool.TryGetProperty("exit_status", out var status) && status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out var code) && code == 0)
                return new SmartDiagnosticReport { Message = "No device list was returned. Disks may be virtual, hidden by a controller, or discovery may be unavailable. No drive health is available." };
            throw new InvalidDataException("Invalid SMART discovery response.");
        }
        if (devices.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid SMART device list.");
        var report = new SmartDiagnosticReport();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in devices.EnumerateArray())
        {
            var device = new SmartDeviceDiagnostic { Name = Identity(item, "name"), Type = Identity(item, "type") };
            if (device.Name.Length == 0 || !seen.Add(device.Name + ":" + device.Type)) continue;
            if (report.Devices.Count == MaximumDevices) { report.Truncated = true; break; }
            if (!CanRead(device))
            {
                device.State = "Unverified";
                device.Message = "Controller or device path needs hardware-specific verification; no forced probe was attempted.";
            }
            report.Devices.Add(device);
        }
        report.Message = report.Devices.Count == 0
            ? "No SMART devices were discovered. Virtual disks and some controllers do not expose physical drive health."
            : "Read-only snapshot. Results are not a guarantee of drive or RAID-array health.";
        return report;
    }

    public static void ReadResult(SmartDeviceDiagnostic device, string json, int exitCode)
    {
        using var document = Parse(json);
        var root = document.RootElement;
        device.Model = Text(root, "model_name");
        if (device.Model.Length == 0) device.Model = (Text(root, "vendor") + " " + Text(root, "product")).Trim();
        if (new[] { "QEMU", "VIRTUAL", "VBOX", "VMWARE", "MSFT", "IET" }.Any(prefix => device.Model.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
        {
            device.State = "Virtual disk";
            device.Message = "Virtual-device data does not establish physical drive health. The agent may exclude this device.";
            return;
        }
        var mode = Text(root, "power_mode");
        if (mode.Length == 0 && root.TryGetProperty("power_mode", out var powerMode)) mode = Text(powerMode, "name");
        if (mode.Contains("standby", StringComparison.OrdinalIgnoreCase) || mode.Contains("sleep", StringComparison.OrdinalIgnoreCase)
            || exitCode == 3 && root.TryGetProperty("smartctl", out var ctl) && ctl.ValueKind == JsonValueKind.Object && ctl.TryGetProperty("messages", out var messages)
                && messages.ValueKind == JsonValueKind.Array && messages.EnumerateArray().Any(m =>
                    Text(m, "string").Contains("STANDBY", StringComparison.OrdinalIgnoreCase)
                    || Text(m, "string").Contains("SLEEP", StringComparison.OrdinalIgnoreCase)))
        {
            device.State = "Sleeping";
            device.Message = "Drive is in standby; health was not read and the drive was not deliberately woken.";
            return;
        }
        if ((exitCode & 7) != 0)
        {
            device.State = "Unavailable";
            device.Message = "SMART data could not be read. The driver or controller may not expose it.";
            return;
        }
        if (root.TryGetProperty("smart_status", out var status) && status.ValueKind == JsonValueKind.Object
            && status.TryGetProperty("passed", out var passed) && passed.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            device.State = !passed.GetBoolean() ? "Health warning" : (exitCode & 248) != 0 ? "Recorded errors" : "Passed";
            device.Message = device.State == "Passed" ? "SMART overall-health check passed. Check Beszel Hub for collected metrics."
                : "SMART reported a health warning or recorded errors. Review the drive and backups; no repair was attempted.";
        }
        else
        {
            device.State = "Unavailable";
            device.Message = "No overall-health assessment was returned. This is not a healthy result.";
        }
    }

    private static JsonDocument Parse(string json)
    {
        if (json.Length > MaximumJsonCharacters) throw new InvalidDataException("SMART diagnostic output is too large.");
        var result = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
        if (result.RootElement.ValueKind == JsonValueKind.Object) return result;
        result.Dispose();
        throw new InvalidDataException("Invalid SMART diagnostic response.");
    }

    private static string Text(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return "";
        // Never send raw tool output, serial numbers or control characters to the UI/log.
        return new string((value.GetString() ?? "").Where(c => !char.IsControl(c)).Take(160).ToArray());
    }

    private static string Identity(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return "";
        var text = value.GetString() ?? "";
        return text.Length > 160 || text.Any(char.IsControl) ? "Invalid scan entry" : text;
    }

    [GeneratedRegex(@"\A/dev/(?:sd[a-z]{1,2}|pd[0-9]{1,3}|nvme[0-9]{1,3})\z", RegexOptions.CultureInvariant)]
    private static partial Regex DeviceName();
}
