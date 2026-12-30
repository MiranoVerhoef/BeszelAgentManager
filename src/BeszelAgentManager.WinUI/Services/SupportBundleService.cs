using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using BeszelAgentManager.Core;
using BeszelAgentManager.Core.Updates;

namespace BeszelAgentManager.WinUI.Services;

internal sealed class SupportBundleService
{
    private string[] _configuredValues = [];

    public async Task<string> CreateAsync(CancellationToken cancellationToken = default)
    {
        _configuredValues = [];
        var outputDir = Path.Combine(ManagerPaths.DataDir, "support_bundles");
        Directory.CreateDirectory(outputDir);
        var outputPath = Path.Combine(outputDir, $"support-bundle-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        var tempDir = Path.Combine(Path.GetTempPath(), $"BeszelAgentManager-support-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            await WriteRedactedConfigAsync(Path.Combine(tempDir, "config-redacted.json"), cancellationToken);
            await CopyRedactedAsync(ManagerPaths.ManagerLogPath, Path.Combine(tempDir, "manager.log"), cancellationToken);
            await CopyRedactedAsync(ManagerPaths.BackgroundServiceLogPath, Path.Combine(tempDir, "background-service.log"), cancellationToken);
            await CopyRedactedAsync(ManagerPaths.AgentLogPath, Path.Combine(tempDir, "beszel-agent.log"), cancellationToken);
            await WriteCommandAsync(Path.Combine(tempDir, "service-diagnostics.txt"), "sc.exe", ["queryex", "Beszel Agent"], cancellationToken);
            await WriteCommandAsync(Path.Combine(tempDir, "service-config.txt"), "sc.exe", ["qc", "Beszel Agent"], cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "scheduled-tasks.txt"),
                "Schedules are owned by the background service. Unrelated Windows tasks are not collected.", cancellationToken);
            await WriteSystemDetailsAsync(Path.Combine(tempDir, "system-details.txt"), cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(tempDir, "REVIEW-BEFORE-SHARING.txt"),
                "Credentials and configuration strings are redacted on a best-effort basis. Review every file before sharing: logs can still contain personal paths, hostnames or hardware information. Never attach the original config.json or signing keys.", cancellationToken);
            ZipFile.CreateFromDirectory(tempDir, outputPath, CompressionLevel.Optimal, false);
            return outputPath;
        }
        finally
        {
            try
            {
                Directory.Delete(tempDir, true);
            }
            catch
            {
            }
        }
    }

    private async Task WriteRedactedConfigAsync(string destination, CancellationToken cancellationToken)
    {
        if (!File.Exists(ManagerPaths.ConfigPath))
        {
            return;
        }

        try
        {
            using var stream = new FileStream(ManagerPaths.ConfigPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 256 * 1024) throw new UpdateMetadataException("Configuration too large.");
            var bytes = new byte[256 * 1024 + 1];
            var size = 0;
            while (size < bytes.Length)
            {
                var read = await stream.ReadAsync(bytes.AsMemory(size), cancellationToken);
                if (read == 0) break;
                size += read;
            }
            var root = TufJson.Parse(bytes.AsSpan(0, size).ToArray());
            _configuredValues = DiagnosticRedactor.ConfiguredStrings(root).ToArray();
            await File.WriteAllTextAsync(destination, DiagnosticRedactor.Configuration(root), cancellationToken);
            var validation = PrivilegedConfigurationValidator.Validate(root);
            await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(destination)!, "configuration-validation.txt"),
                validation.Success ? "Configuration validation passed." : validation.Message, cancellationToken);
        }
        catch (UpdateMetadataException)
        {
            await File.WriteAllTextAsync(destination, "{}", cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(destination)!, "configuration-validation.txt"),
                "Configuration is invalid, ambiguous, empty or oversized. Original content was omitted for privacy.", cancellationToken);
        }
    }

    private async Task CopyRedactedAsync(string source, string destination, CancellationToken cancellationToken)
    {
        if (!File.Exists(source))
        {
            return;
        }

        var text = await ReadSharedTextAsync(source, 5_000_000, cancellationToken);
        text = DiagnosticRedactor.Text(text, _configuredValues);
        await File.WriteAllTextAsync(destination, text, cancellationToken);
    }

    private static async Task<string> ReadSharedTextAsync(string path, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var start = Math.Max(0, stream.Length - maxBytes);
        stream.Seek(start, SeekOrigin.Begin);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private async Task WriteCommandAsync(
        string destination,
        string fileName,
        string[] arguments,
        CancellationToken cancellationToken)
    {
        fileName = fileName.ToLowerInvariant() switch
        {
            "sc.exe" or "schtasks.exe" => Path.Combine(Environment.SystemDirectory, fileName),
            _ => throw new InvalidOperationException($"Diagnostic executable is not allowlisted: {fileName}"),
        };
        var startInfo = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = Process.Start(startInfo);
        if (process is null)
        {
            return;
        }

        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        output += await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        await File.WriteAllTextAsync(destination, DiagnosticRedactor.Text(output, _configuredValues), cancellationToken);
    }

    private static async Task WriteSystemDetailsAsync(string destination, CancellationToken cancellationToken)
    {
        var lines = new[]
        {
            $"Timestamp={DateTime.Now:O}",
            $"OS={Environment.OSVersion}",
            $"ProcessArchitecture={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}",
            $"ProgramFiles={ManagerPaths.ProgramFiles}",
            $"ProgramData={ManagerPaths.ProgramData}",
            $"ManagerVersion={AppInfo.ReleaseTag}",
        };
        await File.WriteAllLinesAsync(destination, lines, cancellationToken);
    }

}
