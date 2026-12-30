using System.Text.Json;

namespace BeszelAgentManager.Core;

public sealed record LegacyAgentSnapshot(bool ServiceExists, string Application, string Account, string[] Environment, bool WinGetRegistered, string Arguments = "", bool InvalidEnvironmentType = false);
public sealed record LegacyAgentImport(bool Supported, string Message, IReadOnlyDictionary<string, string> Values);

public static class LegacyAgentMigration
{
    public const string ServiceName = "beszel-agent";
    public const string PackageId = "henrygd.beszel-agent";

    public static bool IsAgentApplication(string application)
    {
        var path = application.Trim().Trim('"');
        return path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/'
            && string.Equals(path.Replace('\\', '/').Split('/')[^1], "beszel-agent.exe", StringComparison.OrdinalIgnoreCase)
            && !path.Contains('\r') && !path.Contains('\n') && !path.Contains('\0');
    }

    public static LegacyAgentImport Inspect(LegacyAgentSnapshot source)
    {
        var empty = new Dictionary<string, string>();
        if (!source.ServiceExists) return new(false, "No original agent service was found. Enter Connection settings to install a managed agent. The WinGet package is not removed automatically.", empty);
        if (!IsAgentApplication(source.Application)) return new(false, "The original service has an unrecognized application. Review it manually in Windows Services; nothing was changed.", empty);
        if (!string.IsNullOrWhiteSpace(source.Arguments) || source.InvalidEnvironmentType)
            return new(false, "The original service has custom command arguments or an unrecognized environment format. Preserve its identity and migrate manually; nothing was changed.", empty);
        if (!string.Equals(source.Account, "LocalSystem", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(source.Account, @"NT AUTHORITY\SYSTEM", StringComparison.OrdinalIgnoreCase))
            return new(false, "The original agent uses a custom service account. Preserve its fingerprint and credentials manually before migrating; nothing was changed.", empty);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in source.Environment)
        {
            if (entry.Length == 0) continue; // Registry multi-string terminator.
            var split = entry.IndexOf('=');
            if (split <= 0 || entry.IndexOfAny(['\r', '\n', '\0']) >= 0)
                return new(false, "The original service environment needs manual review. Nothing was changed.", empty);
            var name = entry[..split].ToUpperInvariant();
            var value = entry[(split + 1)..];
            if (name.Equals("DATA_DIR", StringComparison.OrdinalIgnoreCase) || name.Equals("TOKEN_FILE", StringComparison.OrdinalIgnoreCase) || name.Equals("KEY_FILE", StringComparison.OrdinalIgnoreCase))
                return new(false, "The original agent uses file-based credentials or a custom data directory. Back up and migrate those credentials and its fingerprint manually before removing the old service. Nothing was changed.", empty);
            if (name.Equals("PORT", StringComparison.OrdinalIgnoreCase)) name = "LISTEN";
            if (name is not ("KEY" or "TOKEN" or "HUB_URL" or "LISTEN") && !PrivilegedConfigurationValidator.IsSupportedOptionalVariable(name))
                return new(false, "The original service has unsupported environment settings. Review and migrate them manually before removing the old service.", empty);
            if (!values.TryAdd(name, value)) return new(false, "The original service has duplicate environment entries. Resolve them manually before migration.", empty);
        }
        var config = new Dictionary<string, object?>();
        foreach (var (name, value) in values) config[name.ToLowerInvariant()] = value;
        config["env_active_names"] = values.Keys.Where(PrivilegedConfigurationValidator.IsSupportedOptionalVariable).ToArray();
        var validation = PrivilegedConfigurationValidator.Validate(JsonSerializer.SerializeToElement(config));
        if (!validation.Success) return new(false, "The original service settings need review: " + validation.Message, empty);
        return new(true, "Inline settings can be imported. Existing manager values take priority. The old service registration can then be removed with confirmation; its package and files are kept. Default LocalSystem agent data is left untouched.", values);
    }

    public static bool AcceptsRemoval(BrokerRequest request) => request.Action == "migration.removeOriginalService"
        && request.Arguments is not { Count: > 0 };
}
