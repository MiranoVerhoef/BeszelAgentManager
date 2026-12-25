using System.Text.Json;
using System.Text.Json.Serialization;
using BeszelAgentManager.Core;
using BeszelAgentManager.Core.Updates;

namespace BeszelAgentManager.WinUI.Services;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AgentConfig))]
[JsonSerializable(typeof(BrokerRequest))]
[JsonSerializable(typeof(BrokerResponse))]
[JsonSerializable(typeof(BrokerAgentStatus))]
[JsonSerializable(typeof(SmartDiagnosticReport))]
[JsonSerializable(typeof(PowerProfileSettings))]
[JsonSerializable(typeof(PowerProfileStatus))]
[JsonSerializable(typeof(ManagerUpdateStage))]
[JsonSerializable(typeof(string))]
internal partial class AppJsonContext : JsonSerializerContext;
