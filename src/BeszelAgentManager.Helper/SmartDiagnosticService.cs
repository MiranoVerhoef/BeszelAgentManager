using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using BeszelAgentManager.Core;
using BeszelAgentManager.Helper.Updates;

namespace BeszelAgentManager.Helper;

internal static class SmartDiagnosticService
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static SmartDiagnosticReport? _cached;
    private static long _lastCheck;

    internal static async Task<SmartDiagnosticReport> DiagnoseAsync(CancellationToken cancellationToken)
    {
        // A separate gate leaves agent actions/schedules responsive. Cache limits
        // repeated scans by the authorized account; nothing runs in an idle loop.
        if (!await Gate.WaitAsync(0, cancellationToken)) throw new InvalidOperationException("SMART diagnostics are already running.");
        try
        {
            if (_cached is not null && Stopwatch.GetElapsedTime(_lastCheck) < TimeSpan.FromMinutes(1)) return _cached;
            InstalledManagerIdentity.RequireInstalledHelper();
            var directory = Path.Combine(InstalledManagerIdentity.HelperDirectory, "smartmontools");
            var executable = Path.Combine(directory, "smartctl.exe");
            using var folder = PinnedLocalPath.Directory(directory);
            folder.RequireProtected();
            using var pinned = PinnedLocalPath.File(executable);
            pinned.RequireProtected();
            using var stream = new FileStream(pinned.Handle, FileAccess.Read);
            if (stream.Length != 1165312) throw new IOException("Bundled SMART diagnostic tool size is invalid.");
            var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
            if (hash != SmartDiagnostics.ExecutableSha256) throw new IOException("Bundled SMART diagnostic tool verification failed.");
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromMinutes(2));
            var scan = await RunAsync(executable, directory, ["--scan", "--json"], deadline.Token);
            var report = SmartDiagnostics.ParseScan(scan.Output, scan.ExitCode);
            foreach (var device in report.Devices.Where(SmartDiagnostics.CanRead))
            {
                try
                {
                    var result = await RunAsync(executable, directory, SmartDiagnostics.ReadArguments(device), deadline.Token);
                    SmartDiagnostics.ReadResult(device, result.Output, result.ExitCode);
                }
                catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or OperationCanceledException)
                {
                    if (cancellationToken.IsCancellationRequested) throw;
                    device.State = "Unavailable";
                    device.Message = "The read timed out or returned invalid data; no health assessment is available.";
                }
            }
            _cached = report;
            _lastCheck = Stopwatch.GetTimestamp();
            return report;
        }
        finally { Gate.Release(); }
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(string executable, string directory, string[] arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo
        {
            FileName = executable, WorkingDirectory = directory, UseShellExecute = false,
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        // No service credentials, PATH, custom DLL lookup directories, or user
        // configuration are inherited. smartctl uses its compiled-in drive database.
        start.Environment.Clear();
        start.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Could not start SMART diagnostics.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        // Terminate on deadline even if a native pipe read does not promptly honor
        // cancellation; waiting for all readers before killing could hang forever.
        using var termination = timeout.Token.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        try
        {
            var output = ReadBoundedAsync(process.StandardOutput, timeout.Token);
            var errors = ReadBoundedAsync(process.StandardError, timeout.Token);
            // A bound violation cancels the other reader and terminates the child,
            // rather than blocking on a full stdout/stderr pipe.
            await Task.WhenAll(output, errors, process.WaitForExitAsync(timeout.Token));
            return (process.ExitCode, await output);
        }
        catch
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(CancellationToken.None); }
            throw;
        }

        async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken token)
        {
            var result = new StringBuilder();
            var buffer = new char[4096];
            while (true)
            {
                var count = await reader.ReadAsync(buffer, token);
                if (count == 0) return result.ToString();
                if (result.Length + count > SmartDiagnostics.MaximumJsonCharacters)
                {
                    timeout.Cancel();
                    throw new IOException("SMART output exceeded its limit.");
                }
                result.Append(buffer, 0, count);
            }
        }
    }
}
