namespace Corvus.Api.Mcp.Catalog;

public static partial class McpCatalog
{
    private static IEnumerable<McpOperation> Docker()
    {
        const string containers = "/api/containers";
        const string item = containers + "/{id}";
        yield return new("containers_list", "GET", containers, Scope.System);
        yield return new("containers_summary", "GET", containers + "/stats-summary", Scope.System);
        yield return new("containers_cached", "GET", SystemRoute + "/containers", Scope.System);
        yield return new("container_stats", "GET", item + "/stats", Scope.System, resource: "id");
        yield return new("container_logs", "GET", item + "/logs", Scope.System, "tail:integer?", resource: "id", sensitive: true);
        yield return new("container_logs_stream", "GET", item + "/logs/stream", Scope.Local, "tail:integer?", resource: "id", sensitive: true, stream: true);
        yield return new("container_terminal_open", "GET", item + "/terminal", Scope.System, "shell?", resource: "id", terminal: true);
        foreach (var action in new[] { "start", "stop", "restart", "pause", "unpause" })
            yield return new("container_" + action, "POST", item + "/" + action, Scope.System, resource: "id");
        yield return new("container_delete", "DELETE", item, Scope.System, "force:boolean? removeVolumes:boolean?", resource: "id");
        yield return new("container_tags", "PUT", item + "/tags", Scope.Local, body: "tags:strings", resource: "id");
        yield return new("container_resources", "GET", item + "/resources", Scope.System, resource: "id");
        yield return new("container_resources_update", "PATCH", item + "/resources", Scope.System, resource: "id",
            body: "cpuCores:number? memoryMb:integer? memorySwapMb:integer? restartPolicy? maximumRetryCount:integer?");
        yield return new("container_inspect", "GET", item + "/inspect", Scope.Local, resource: "id", sensitive: true);
        yield return new("container_update", "POST", item + "/update", Scope.Local, resource: "id",
            body: "NanoCpus:integer? Memory:integer? MemorySwap:integer? MemoryReservation:integer? RestartPolicy:policy?");
        yield return new("container_check_update", "GET", item + "/check-update", Scope.Local, resource: "id");
        yield return new("containers_updates", "GET", containers + "/updates", Scope.Local);
        yield return new("container_recreate", "POST", item + "/recreate", Scope.Local, body: "pullLatest:boolean?", resource: "id", job: true);
        yield return new("docker_disk_usage", "GET", containers + "/system-df", Scope.Local);
        yield return new("docker_prune", "POST", containers + "/prune", Scope.Local, job: true,
            body: "pruneContainers:boolean pruneImages:boolean pruneAllImages:boolean pruneVolumes:boolean pruneNetworks:boolean pruneBuildCache:boolean");
        yield return new("docker_prune_selective", "POST", containers + "/prune/selective", Scope.Local, job: true,
            body: "containerIds:strings? imageIds:strings? volumeNames:strings? pruneBuildCache:boolean?");

        const string assets = SystemRoute + "/docker/inventory/{kind}";
        foreach (string kind in new[] { "images", "networks", "volumes" })
        {
            yield return new("docker_" + kind + "_list", "GET", assets, Scope.System, selector: kind);
            string operation = kind == "images" ? "pull" : "create";
            yield return new($"docker_{kind}_{operation}", "POST", assets, Scope.System, selector: kind,
                body: $"kind={kind} operation={operation} target", job: operation == "pull");
            yield return new($"docker_{kind}_delete", "POST", assets, Scope.System, selector: kind,
                body: $"kind={kind} operation=delete target confirmation" + (kind == "volumes" ? " acceptDataLoss:boolean" : ""));
        }
        foreach (string action in new[] { "connect", "disconnect" })
            yield return new("docker_networks_" + action, "POST", assets, Scope.System, selector: "networks",
                body: $"kind=networks operation={action} target container");

        const string compose = "/api/v1/compose/{projectName}";
        yield return new("compose_list", "GET", "/api/v1/compose/projects/inventory", Scope.System);
        yield return new("compose_read", "GET", compose + "/file", Scope.System, sensitive: true);
        yield return new("compose_save", "PUT", compose + "/file", Scope.System, body: "content envContent? expectedRevision");
        yield return new("compose_save_restart", "PUT", compose + "/file", Scope.Local,
            body: "content envContent? expectedRevision restartStack=true", job: true);
        yield return new("compose_deploy", "POST", compose + "/deploy", Scope.System, job: true);

        const string deploy = "/api/deployments";
        yield return new("deployments_list", "GET", deploy, Scope.Local, "targetId? limit:integer?");
        yield return new("deployment_read", "GET", deploy + "/{id}", Scope.Local, sensitive: true);
        yield return new("deployment_stream", "GET", deploy + "/{id}/stream", Scope.Local, stream: true, sensitive: true);
        yield return new("container_deploy", "POST", item + "/deploy", Scope.Local, resource: "id");
        yield return new("deployment_create", "POST", deploy + "/scratch", Scope.Local,
            body: "image containerName ports? env? restartPolicy? network?");
        yield return new("container_test", "GET", deploy + "/containers/test-connection/{id}", Scope.Local, resource: "id", sensitive: true);
        yield return new("webhook_token", "GET", deploy + "/webhook-token", read: false);
    }
}
