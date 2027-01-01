using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text.Json;
using BeszelAgentManager.Core;
using BeszelAgentManager.Core.Updates;
using BeszelAgentManager.Helper.Updates;
using Microsoft.Win32;

namespace BeszelAgentManager.Helper;

internal sealed class PowerProfileHost
{
    private readonly string _path;
    private readonly SemaphoreSlim _mutation;
    private readonly Func<string[], bool, CancellationToken, Task<bool>> _apply;
    private readonly Action<string, string> _log;
    private readonly PowerSourceDebouncer _debounce = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private PowerProfileState _state = new();
    private string? _fault;
    private string _snapshot = "";
    private string _message = "Power profiles are off.";
    private DateTimeOffset _retryAfter;
    private LaptopPowerSource _observed;
    private int _resetDebounce;

    internal PowerProfileHost(string serviceDataDirectory, SemaphoreSlim mutation,
        Func<string[], bool, CancellationToken, Task<bool>> apply, Action<string, string> log)
    {
        _path = Path.Combine(serviceDataDirectory, "power-profiles.json");
        _mutation = mutation; _apply = apply; _log = log;
        try
        {
            if (File.Exists(_path))
            {
                using var pin = PinnedLocalPath.File(_path); pin.RequireProtected();
                using var stream = new FileStream(pin.Handle, FileAccess.Read);
                if (stream.Length > 512 * 1024) throw new IOException("Power-profile state is too large.");
                using var buffer = new MemoryStream(); stream.CopyTo(buffer);
                var json = TufJson.Parse(buffer.ToArray());
                foreach (var name in new[] { "Version", "Settings", "Captured", "Normal", "LastWritten", "ActiveSource", "Revision" })
                    if (!json.TryGetProperty(name, out _)) throw new IOException("Incomplete power-profile state.");
                _state = JsonSerializer.Deserialize<PowerProfileState>(json.GetRawText()) ?? throw new IOException("Invalid profile state.");
                _state.Settings = PowerProfilePolicy.Normalize(_state.Settings);
                ValidateStored(_state.Normal); ValidateStored(_state.LastWritten);
                _state.Normal = new(_state.Normal, StringComparer.OrdinalIgnoreCase);
                _state.LastWritten = new(_state.LastWritten, StringComparer.OrdinalIgnoreCase);
                if (_state.Version != 1 || !Enum.IsDefined(_state.ActiveSource) || _state.Revision < 0) throw new IOException("Invalid profile state version.");
            }
        }
        catch (Exception ex)
        {
            _state = new();
            _fault = "Power-profile state could not be verified. Apply normal agent settings before using profiles.";
            _log("ERROR", $"Power-profile storage failed closed: {ex}");
        }
        Publish();
    }

    internal string StatusJson => Volatile.Read(ref _snapshot);
    internal void Signal() { try { _wake.Release(); } catch (SemaphoreFullException) { } }
    internal void SignalResume() { Interlocked.Exchange(ref _resetDebounce, 1); Signal(); }

    // Called only while the shared privileged mutation gate is held.
    internal void Configure(PowerProfileSettings settings, int expectedRevision)
    {
        if (_fault is not null) throw new InvalidOperationException(_fault);
        if (expectedRevision != _state.Revision) throw new InvalidOperationException("Power profiles changed. Reopen the editor before saving.");
        settings = PowerProfilePolicy.Normalize(settings);
        if (settings.Enabled && settings.Battery.Concat(settings.PluggedIn).Any(p => p.Key == "LHM" && p.Value == "true") && !PawnIoPrerequisite.IsInstalled())
            throw new InvalidOperationException("Install PawnIO 2.0 or newer before enabling an LHM power profile.");
        var installed = TryReadManagedEnvironment(out var actual, out _);
        var collection = PowerProfilePolicy.Collection(actual);
        if (installed && _state.Captured && !PowerProfilePolicy.Same(collection, _state.LastWritten))
            throw new InvalidOperationException("Collection settings changed outside power profiles. Apply normal agent settings first, then reopen this editor.");
        var next = Clone();
        next.Settings = settings;
        next.Revision = checked(next.Revision + 1);
        if (installed && !next.Captured) { next.Normal = collection; next.LastWritten = collection; next.Captured = true; }
        Save(next);
        _debounce.Reset(); _retryAfter = default;
        _message = settings.Enabled ? "Saved. Waiting for 30 seconds of stable power; only selected overrides will change." : "Saved. Normal collection settings will be restored without starting a stopped agent.";
        Publish(); Signal();
        _log("INFO", $"Power profiles saved: enabled={settings.Enabled}, battery overrides={settings.Battery.Count}, plugged-in overrides={settings.PluggedIn.Count}.");
    }

    internal string[] ComposeNormalApply(string[] normal)
    {
        if (_fault is not null) return normal;
        var result = PowerProfilePolicy.Compose(normal, PowerProfilePolicy.Collection(normal), _state.Settings, _state.ActiveSource);
        if (PawnIoPrerequisite.IsRequired(result) && !PawnIoPrerequisite.IsInstalled()) throw new InvalidOperationException("The active LHM power profile requires PawnIO 2.0 or newer.");
        return result;
    }

    // Normal Apply/agent installation owns the new baseline, never the editable
    // config file observed by a timer. Only collection values are persisted.
    internal void RecordNormalApply(string[] normal, string[] written)
    {
        // An unused, default-off feature must not add persistence/failure modes
        // to ordinary agent setup. First profile setup captures applied values.
        if (_fault is null && !_state.Captured && !_state.Settings.Enabled && _state.Revision == 0) return;
        var next = _fault is null ? Clone() : new PowerProfileState();
        next.Normal = PowerProfilePolicy.Collection(normal);
        next.LastWritten = PowerProfilePolicy.Collection(written);
        next.Captured = true;
        next.Revision = checked(next.Revision + 1);
        Save(next); _fault = null; _retryAfter = default;
        _message = "Normal collection settings updated. Power profiles preserve other pending edits.";
        Publish(); Signal();
    }

    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await _mutation.WaitAsync(cancellationToken);
            try { await TickAsync(cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                _message = "Power profile could not be applied. Check the log; retrying in five minutes.";
                _retryAfter = DateTimeOffset.UtcNow.AddMinutes(5);
                _log("ERROR", $"Power-profile transition failed: {ex}");
                Publish();
            }
            finally { _mutation.Release(); }
            await _wake.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
    }

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        if (BrokerRuntime.Stopping || NativePowerSource.IsShuttingDown()) return;
        if (Interlocked.Exchange(ref _resetDebounce, 0) != 0) _debounce.Reset();
        if (BrokerRuntime.PowerSuspended) { _debounce.Reset(); return; }
        _observed = NativePowerSource.Read();
        if (_fault is not null || DateTimeOffset.UtcNow < _retryAfter) { Publish(); return; }
        if (_state.Settings.Enabled && !_debounce.IsStable(_observed, DateTimeOffset.UtcNow))
        {
            _message = _observed == LaptopPowerSource.Unknown ? "Power source or battery is unavailable; keeping current settings." : "Waiting for 30 seconds of stable power.";
            Publish(); return;
        }
        var target = _state.Settings.Enabled ? _observed : LaptopPowerSource.Unknown;
        if (!_state.Settings.Enabled && _state.ActiveSource == LaptopPowerSource.Unknown)
        {
            _message = "Power profiles are off."; Publish(); return;
        }
        if (!_state.Captured)
        {
            _message = _state.Settings.Enabled ? "Install the agent or apply normal settings to establish its baseline." : "Power profiles are off.";
            Publish(); return;
        }
        if (!TryReadManagedEnvironment(out var actual, out var serviceState))
        {
            _message = "Agent not installed. Saved power profiles will be used after normal agent setup.";
            Publish(); return;
        }
        if (serviceState is not (ServiceControllerStatus.Running or ServiceControllerStatus.Stopped))
        {
            _message = "Waiting for the agent service to finish changing state."; Publish(); return;
        }
        var plan = PowerProfilePolicy.Plan(actual, _state.Normal, _state.LastWritten, _state.Settings, target, serviceState == ServiceControllerStatus.Running);
        if (plan.ExternalChange)
        {
            _message = "Collection settings changed externally. Apply normal agent settings to resume profiles.";
            Publish(); return;
        }
        var desired = plan.Environment;
        var desiredCollection = PowerProfilePolicy.Collection(desired);
        if (!plan.NeedsApply)
        {
            if (_state.ActiveSource != target)
            {
                var same = Clone(); same.ActiveSource = target; Save(same);
                _log("INFO", $"Power profile selected: {Label(target)}; effective collection settings unchanged; no restart needed.");
            }
            _message = _state.Settings.Enabled ? "Active; no environment change or restart needed." : "Power profiles are off; normal settings are restored.";
            Publish(); return;
        }
        if (PawnIoPrerequisite.IsRequired(desired) && !PawnIoPrerequisite.IsInstalled())
            throw new InvalidOperationException("PawnIO 2.0 or newer is required for the selected LHM override.");
        cancellationToken.ThrowIfCancellationRequested();
        _message = $"Applying {Label(target)}; {(plan.Restart ? "restarting the running agent" : "keeping the agent stopped")}.";
        Publish();
        _log("INFO", $"Applying power profile: {Label(target)}; restarting running agent={serviceState == ServiceControllerStatus.Running}.");
        if (!await _apply(desired, plan.Restart, cancellationToken)) throw new IOException("Service environment verification or restart failed; rollback was attempted.");
        var next = Clone(); next.LastWritten = desiredCollection; next.ActiveSource = target;
        Save(next);
        TryReadManagedEnvironment(out _, out var finalState);
        _message = finalState == ServiceControllerStatus.Running ? "Profile applied; agent is running." : "Profile applied; agent remains stopped.";
        _log("INFO", $"Power profile completed: {Label(target)}; agent {(finalState == ServiceControllerStatus.Running ? "running" : "stopped")}.");
        Publish();
    }

    private static bool TryReadManagedEnvironment(out string[] environment, out ServiceControllerStatus state)
    {
        environment = []; state = ServiceControllerStatus.Stopped;
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var service = root.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Beszel Agent");
        if (service is null) return false;
        var account = service.GetValue("ObjectName") as string;
        using var parameters = service.OpenSubKey("Parameters") ?? throw new IOException("Managed agent service parameters are missing.");
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Beszel-Agent", "beszel-agent.exe");
        if ((!string.Equals(account, "LocalSystem", StringComparison.OrdinalIgnoreCase) && !string.Equals(account, @"NT AUTHORITY\SYSTEM", StringComparison.OrdinalIgnoreCase))
            || !string.Equals(parameters.GetValue("Application") as string, expected, StringComparison.OrdinalIgnoreCase)
            || parameters.GetValue("AppEnvironment") is string[] replacement && replacement.Any(entry => entry.Length != 0))
            throw new IOException("Apply normal managed agent settings before using power profiles.");
        environment = PowerProfilePolicy.NormalizeAppliedEnvironment(parameters.GetValue("AppEnvironmentExtra") as string[] ?? []);
        using var controller = new ServiceController("Beszel Agent"); state = controller.Status;
        return true;
    }

    private void Publish() => Volatile.Write(ref _snapshot, JsonSerializer.Serialize(new PowerProfileStatus
    {
        Available = _fault is null, Revision = _state.Revision, Settings = _state.Settings,
        PowerSource = _observed == LaptopPowerSource.Unknown ? "Unknown / no battery" : Label(_observed), ActiveProfile = Label(_state.ActiveSource), Message = _fault ?? _message,
    }));
    private static string Label(LaptopPowerSource source) => source switch { LaptopPowerSource.Battery => "Battery", LaptopPowerSource.PluggedIn => "Plugged in", _ => "Normal settings" };
    private PowerProfileState Clone() => JsonSerializer.Deserialize<PowerProfileState>(JsonSerializer.Serialize(_state))!;
    private static void ValidateStored(Dictionary<string, string> values)
    {
        if (values is null || values.Any(p => !PowerProfilePolicy.IsAllowed(p.Key) || p.Value is null || p.Value.Length > 16 * 1024 || p.Value.Any(c => c is '\0' or '\r' or '\n')))
            throw new IOException("Invalid saved collection baseline.");
    }
    private void Save(PowerProfileState next)
    {
        using var parent = PinnedLocalPath.Directory(Path.GetDirectoryName(_path)!); parent.RequireProtected();
        if (File.Exists(_path)) { using var existing = PinnedLocalPath.File(_path); existing.RequireProtected(); }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(next);
        if (bytes.Length > 512 * 1024) throw new IOException("Power-profile state is too large.");
        var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(bytes); stream.Flush(flushToDisk: true); }
            File.Move(temporary, _path, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        _state = next;
    }
}

internal sealed class PowerProfileState
{
    public int Version { get; set; } = 1;
    public int Revision { get; set; }
    public PowerProfileSettings Settings { get; set; } = new();
    public bool Captured { get; set; }
    public Dictionary<string, string> Normal { get; set; } = [];
    public Dictionary<string, string> LastWritten { get; set; } = [];
    public LaptopPowerSource ActiveSource { get; set; }
}

internal static class NativePowerSource
{
    internal static bool IsShuttingDown() => GetSystemMetrics(0x2000) != 0;
    internal static LaptopPowerSource Read()
    {
        if (!GetSystemPowerStatus(out var status) || status.BatteryFlag == 255 || (status.BatteryFlag & 128) != 0) return LaptopPowerSource.Unknown;
        return status.AcLineStatus switch { 0 => LaptopPowerSource.Battery, 1 => LaptopPowerSource.PluggedIn, _ => LaptopPowerSource.Unknown };
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus { public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag; public uint BatteryLifeTime, BatteryFullLifeTime; }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
