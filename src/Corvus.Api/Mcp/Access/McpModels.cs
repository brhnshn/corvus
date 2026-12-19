using System.Text.Json;
using System.Text.Json.Serialization;

namespace Corvus.Api.Mcp;

public sealed record McpPermission(string Operation, string SystemId, string ResourceId, bool Approval);
public sealed record McpGrant(string Name, DateTimeOffset ExpiresAt, bool FullAccess,
    bool IncludeFutureOperations, bool IncludeFutureSystems, bool Hub, string[] SystemIds,
    McpPermission[] Permissions, int Revision = 0);
public sealed record McpConnection(string Id, string Name, string Owner, DateTimeOffset ExpiresAt,
    bool Revoked, int Revision, bool FullAccess, bool IncludeFutureOperations, bool IncludeFutureSystems,
    bool Hub, string[] SystemIds, McpPermission[] Permissions);
internal sealed record McpPolicy(McpConnection Connection, string[] KnownSystems, string[] KnownOperations);
internal sealed record McpCreated(McpConnection Connection, string Token);
internal sealed record McpApproval(string Id, string ConnectionId, string Operation, string SystemId,
    string ResourceId, DateTimeOffset ExpiresAt, string Digest, string Preview);
internal sealed record McpAudit(DateTimeOffset Timestamp, string ConnectionId, string Owner,
    string Operation, string SystemId, string Result);
internal sealed record McpDescriptor(string Id, string Method, string Route, string Description,
    bool Targeted, bool HighRisk, bool ReadOnly, bool LongRunning, bool Terminal, bool ResourceScoped, bool MandatoryApproval, bool LocalOnly, bool RequiresAllSystems, bool RemoteOnly);
public sealed record McpDecision(bool Allowed, string Result, string? ApprovalId = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(McpPolicy))]
[JsonSerializable(typeof(McpGrant))]
[JsonSerializable(typeof(McpCreated))]
[JsonSerializable(typeof(McpConnection[]))]
[JsonSerializable(typeof(McpApproval[]))]
[JsonSerializable(typeof(McpAudit[]))]
[JsonSerializable(typeof(McpDescriptor[]))]
internal partial class McpAccessJson : JsonSerializerContext;
