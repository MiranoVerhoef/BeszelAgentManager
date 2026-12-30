using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using BeszelAgentManager.Core;
using BeszelAgentManager.Core.Updates;

namespace BeszelAgentManager.WinUI.Services;

internal sealed class BackgroundBrokerClient
{
    private const string PipeName = "BeszelAgentManager.Background.v1";
    private const string BackgroundServiceName = "BeszelAgentManager Background";
    private const int ProtocolVersion = 1;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Task<int> RunServiceActionAsync(string action)
    {
        if (action is not ("start" or "stop" or "restart"))
        {
            throw new ArgumentOutOfRangeException(nameof(action));
        }

        return SendAsync($"service.{action}");
    }

    public async Task<int> OpenServiceEditorAsync()
    {
        var helperPath = GetHelperPath();
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = helperPath,
            Arguments = "--edit-service",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        }) ?? throw new InvalidOperationException("Could not start the elevated service editor.");
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    public Task<int> ApplyConfigurationAsync() => SendAsync("config.apply");

    public Task<int> ApplyManagerTasksAsync() => SendAsync("schedules.apply");

    public Task<int> InstallAgentAsync() => SendAsync("agent.install");

    public Task<int> UpdateAgentAsync() => SendAsync("agent.update");

    public Task<int> InstallAgentVersionAsync(string version) =>
        SendAsync("agent.installVersion", new Dictionary<string, string> { ["version"] = version });

    public Task<int> UninstallAgentAsync(bool keepAgentLogs) =>
        SendAsync("agent.uninstall", new Dictionary<string, string> { ["keepLogs"] = keepAgentLogs.ToString() });

    public Task<int> RotateAgentLogsAsync() => SendAsync("agent.logs.rotate");

    public async Task<PowerProfileStatus> GetPowerProfileStatusAsync()
    {
        var response = await SendResponseAsync("power.status");
        if (!response.Success) throw new InvalidOperationException(response.Message);
        return JsonSerializer.Deserialize(response.Message, AppJsonContext.Default.PowerProfileStatus)
            ?? throw new InvalidOperationException("Invalid power-profile response.");
    }

    public async Task<PowerProfileStatus> ConfigurePowerProfilesAsync(PowerProfileSettings settings, int revision)
    {
        var response = await SendResponseAsync("power.configure", new()
        {
            ["settings"] = JsonSerializer.Serialize(settings, AppJsonContext.Default.PowerProfileSettings),
            ["revision"] = revision.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        if (!response.Success) throw new InvalidOperationException(response.Message);
        return JsonSerializer.Deserialize(response.Message, AppJsonContext.Default.PowerProfileStatus)
            ?? throw new InvalidOperationException("Invalid power-profile response.");
    }

    public async Task<SmartDiagnosticReport> DiagnoseSmartAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendResponseAsync("smart.diagnose", cancellationToken: cancellationToken);
        if (!response.Success) throw new InvalidOperationException(response.Message);
        return JsonSerializer.Deserialize(response.Message, AppJsonContext.Default.SmartDiagnosticReport)
            ?? throw new InvalidOperationException("Invalid SMART diagnostic response.");
    }

    public Task<int> ResetAgentFingerprintAsync() => SendAsync("agent.fingerprint.reset");

    public Task<int> RemoveOriginalAgentServiceAsync() => SendAsync("migration.removeOriginalService");

    public Task<int> ImportAgentFingerprintAsync(string fingerprint) =>
        SendAsync("agent.fingerprint.import", new Dictionary<string, string> { ["fingerprint"] = fingerprint });

    public async Task<(bool Success, string Output)> ViewAgentFingerprintAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendResponseAsync("agent.fingerprint.view", cancellationToken: cancellationToken);
        return (response.Success, response.Message);
    }

    public Task<int> SetDefenderExclusionAsync(bool enabled) =>
        SendAsync("defender.set", new Dictionary<string, string> { ["enabled"] = enabled.ToString() });

    public async Task<ManagerUpdateStage> PrepareManagerUpdateAsync()
    {
        var response = await SendResponseAsync("manager.update.prepare");
        if (!response.Success) throw new InvalidOperationException(response.Message);
        return JsonSerializer.Deserialize(response.Message, AppJsonContext.Default.ManagerUpdateStage)
            ?? throw new InvalidOperationException("Invalid signed update response.");
    }

    public async Task CommitManagerUpdateAsync(string operationId)
    {
        var response = await SendResponseAsync("manager.update.commit", new Dictionary<string, string> { ["operationId"] = operationId });
        if (!response.Success || response.State != "accepted" || response.Message != "accepted") throw new InvalidOperationException(response.Message);
    }

    public async Task<string> GetManagerUpdateResultAsync()
    {
        var response = await SendResponseAsync("manager.update.result");
        if (!response.Success) throw new InvalidOperationException(response.Message);
        return response.Message;
    }

    public async Task<string?> GetAgentVersionAsync()
    {
        var response = await SendResponseAsync("agent.version");
        return response.Success && IsAgentVersion(response.Message)
            ? response.Message
            : null;
    }

    public async Task<BrokerAgentStatus> GetAgentStatusAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendResponseAsync("agent.status", cancellationToken: cancellationToken);
        if (!response.Success)
        {
            throw new InvalidOperationException(response.Message);
        }

        return JsonSerializer.Deserialize(response.Message, AppJsonContext.Default.BrokerAgentStatus)
            ?? throw new InvalidOperationException("The background service returned an invalid agent status.");
    }

    private async Task<int> SendAsync(string action, Dictionary<string, string>? arguments = null)
    {
        var response = await SendResponseAsync(action, arguments);
        if (!response.Success && response.ErrorCode == 57)
            throw new AgentConfigurationException(response.Message == "The privileged action failed."
                ? "Check the background-service log or export diagnostics from Logging for the rejected field."
                : response.Message);
        return response.Success ? 0 : response.ErrorCode == 0 ? 1 : response.ErrorCode;
    }

    private async Task<BrokerResponse> SendResponseAsync(
        string action,
        Dictionary<string, string>? arguments = null,
        CancellationToken cancellationToken = default)
    {
        using var operationTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        operationTimeout.CancelAfter(IsStatusRequest(action)
            ? TimeSpan.FromSeconds(15)
            : TimeSpan.FromMinutes(15));
        var operationToken = operationTimeout.Token;

        await _gate.WaitAsync(operationToken);
        try
        {
            var request = new BrokerRequest
            {
                ProtocolVersion = ProtocolVersion,
                RequestId = Guid.NewGuid().ToString("N"),
                Action = action,
                Arguments = arguments,
            };

            await using var pipe = new NamedPipeClientStream(
                ".",
                PipeName,
                PipeDirection.InOut,
                PipeOptions.Asynchronous,
                TokenImpersonationLevel.Identification);
            using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(operationToken);
            connectTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                await pipe.ConnectAsync(connectTimeout.Token);
                if (!IsLocalSystemBroker(pipe))
                {
                    throw new UnauthorizedAccessException("The background broker identity could not be verified.");
                }
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException or IOException)
            {
                throw new InvalidOperationException(
                    "The BeszelAgentManager background service is not available. Reinstall or restart the background service.",
                    ex);
            }

            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            await using var writer = new StreamWriter(pipe, utf8, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(pipe, utf8, leaveOpen: true);
            await writer.WriteLineAsync(JsonSerializer.Serialize(request, AppJsonContext.Default.BrokerRequest));
            string payload;
            try
            {
                payload = await reader.ReadLineAsync(operationToken)
                    ?? throw new InvalidOperationException("The background service closed the broker connection without a response.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException("The background service did not respond in time.");
            }
            var response = JsonSerializer.Deserialize(payload, AppJsonContext.Default.BrokerResponse)
                ?? throw new InvalidOperationException("The background service returned an invalid broker response.");
            if (!string.Equals(response.RequestId, request.RequestId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The background service returned a mismatched broker response.");
            }

            return response;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static bool IsStatusRequest(string action) =>
        action is "agent.status" or "agent.version" or "power.status";

    private static bool IsAgentVersion(string value)
    {
        var parts = value.Split('.', 4, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3
            && int.TryParse(parts[0], out _)
            && int.TryParse(parts[1], out _)
            && int.TryParse(parts[2].Split('-', '+')[0], out _);
    }

    private static bool IsLocalSystemBroker(NamedPipeClientStream pipe)
    {
        if (!NativeMethods.GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var processId))
        {
            return false;
        }

        using var serviceKey = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{BackgroundServiceName}");
        var account = serviceKey?.GetValue("ObjectName")?.ToString();
        var imagePath = Environment.ExpandEnvironmentVariables(serviceKey?.GetValue("ImagePath")?.ToString() ?? string.Empty).Trim();
        var expectedImagePath = $"\"{Path.GetFullPath(GetHelperPath())}\" --background-service";
        if ((!string.Equals(account, "LocalSystem", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(account, @"NT AUTHORITY\SYSTEM", StringComparison.OrdinalIgnoreCase))
            || !string.Equals(imagePath, expectedImagePath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var serviceProcessId = NativeMethods.GetServiceProcessId(BackgroundServiceName);
        return serviceProcessId != 0
            && serviceProcessId == processId
            && NativeMethods.GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out var confirmedProcessId)
            && confirmedProcessId == processId;
    }

    private static string GetHelperPath()
    {
        var helperPath = Path.Combine(AppContext.BaseDirectory, "helper", "BeszelAgentManager.Helper.exe");
        return File.Exists(helperPath)
            ? helperPath
            : throw new FileNotFoundException("The privileged helper is not present in the application folder.", helperPath);
    }
}

file static class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        internal uint ServiceType;
        internal uint CurrentState;
        internal uint ControlsAccepted;
        internal uint Win32ExitCode;
        internal uint ServiceSpecificExitCode;
        internal uint CheckPoint;
        internal uint WaitHint;
        internal uint ProcessId;
        internal uint ServiceFlags;
    }

    internal static uint GetServiceProcessId(string serviceName)
    {
        const uint scManagerConnect = 0x0001;
        const uint serviceQueryStatus = 0x0004;
        var manager = OpenSCManager(null, null, scManagerConnect);
        if (manager == IntPtr.Zero)
        {
            return 0;
        }
        try
        {
            var service = OpenService(manager, serviceName, serviceQueryStatus);
            if (service == IntPtr.Zero)
            {
                return 0;
            }
            try
            {
                var size = (uint)Marshal.SizeOf<ServiceStatusProcess>();
                return QueryServiceStatusEx(service, 0, out var status, size, out _)
                    ? status.ProcessId
                    : 0;
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint serverProcessId);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenService(IntPtr manager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatusEx(
        IntPtr service,
        int infoLevel,
        out ServiceStatusProcess buffer,
        uint bufferSize,
        out uint bytesNeeded);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr serviceHandle);
}
