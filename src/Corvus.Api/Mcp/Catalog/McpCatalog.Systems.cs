namespace Corvus.Api.Mcp.Catalog;

public static partial class McpCatalog
{
    private const string SystemRoute = "/api/v1/systems/{id}";

    private static IEnumerable<McpOperation> Systems()
    {
        yield return new("systems_status", "GET", "/api/v1/systems/status");
        yield return new("systems_list", "GET", "/api/v1/systems", sensitive: true);
        yield return new("system_create", "POST", "/api/v1/systems", body: "name environment? tags:strings? notes?");
        yield return new("system_read", "GET", SystemRoute, Scope.System, sensitive: true);
        yield return new("system_update", "PUT", SystemRoute, Scope.System, body: "name? tags:strings? status?");
        yield return new("system_delete", "DELETE", SystemRoute, Scope.Remote);
        yield return new("system_token_revoke", "POST", SystemRoute + "/token/revoke", Scope.Remote);
        yield return new("system_capabilities", "GET", SystemRoute + "/capabilities", Scope.System);
        yield return new("system_metrics", "GET", SystemRoute + "/metrics", Scope.System, "range?");
        yield return new("system_stream", "GET", SystemRoute + "/stream", Scope.System, stream: true);
        yield return new("metrics_history", "GET", "/api/metrics/system", Scope.System, "range?");
        yield return new("metrics_latest", "GET", "/api/metrics/latest", Scope.System);
        yield return new("metrics_stream", "GET", "/api/metrics/stream", Scope.System, stream: true);
        yield return new("memory_read", "GET", "/api/metrics/latest", Scope.System,
            description: "Latest RAM used and total in MB, sample timestamp and stale flag");
        yield return new("dashboard_summary", "GET", "/api/dashboard/summary", Scope.System, sensitive: true);
        yield return new("host_terminal_status", "GET", SystemRoute + "/shell/status", Scope.System);
        yield return new("host_terminal_open", "GET", SystemRoute + "/shell", Scope.System, terminal: true);
        foreach (string kind in new[] { "processes", "storage", "jobs" })
            yield return new(kind + "_list", "GET", SystemRoute + "/tools/{kind}", Scope.System, selector: kind);
        yield return new("process_terminate", "POST", SystemRoute + "/tools/control", Scope.System,
            body: "action=TERM target identity confirmation");
        foreach (string action in new[] { "start", "stop" })
            yield return new("timer_" + action, "POST", SystemRoute + "/tools/control", Scope.System,
                body: $"action={action} target confirmation");

        const string units = SystemRoute + "/systemd";
        yield return new("systemd_list", "GET", units, Scope.System);
        foreach (string action in new[] { "start", "stop", "restart", "enable", "disable" })
            yield return new("systemd_" + action, "POST", units + "/{unitName}/action", Scope.System, body: "action=" + action);
        yield return new("systemd_logs", "GET", units + "/{unitName}/logs", Scope.System, "lines:integer?", sensitive: true);
        yield return new("journal_read", "GET", units + "/{unitName}/logs/live", Scope.System, "lines:integer? cursor?", sensitive: true);

        const string tasks = SystemRoute + "/automations";
        yield return new("automations_list", "GET", tasks, Scope.System);
        foreach (string action in new[] { "start", "restart" })
            yield return new("automation_create_" + action, "POST", tasks, Scope.System,
                body: $"action={action} containerId intervalMinutes:integer dailyMinute:integer");
        foreach (string operation in new[] { "enable", "disable", "run", "delete" })
            yield return new("automation_" + operation, "POST", tasks + "/{taskId}/{operation}", Scope.System,
                body: "revision:integer confirmation", selector: operation, job: operation == "run");

        foreach (var (op, fields) in new[]
        {
            ("list", "directory"), ("mkdir", "directory name"), ("upload", "directory name data:bytes"),
            ("read", "directory name revision"), ("save", "directory name revision data:bytes"),
            ("rename", "directory name revision newName"), ("delete", "directory name revision")
        })
            yield return new("files_" + op, "POST", SystemRoute + "/files", Scope.System,
                body: $"operation={op} {fields}", read: op is "list" or "read", sensitive: true);
    }
}
