using Corvus.Agent.Models;

namespace Corvus.Agent.Services;

public partial class AgentDockerClient
{
    private static bool DockerReadOnly => Environment.GetEnvironmentVariable("CORVUS_DOCKER_READ_ONLY")?.ToLowerInvariant() is "1" or "true";

    private async Task<DockerRpcResponse> ChangeAssetAsync(DockerRpcRequest request, CancellationToken ct)
    {
        if (!request.HasAdminSession || DockerReadOnly) return new(false, "403");
        if (request.AssetCommand is not { } command || !command.Valid()) return new(false, "400");
        try
        {
            using var client = NewDockerClient();
            int code = await command.RunAsync(client, ct);
            return new(code == 204, code.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (OperationCanceledException) { return new(false, "504"); }
        catch (Exception) { return new(false, "502"); }
    }
}
