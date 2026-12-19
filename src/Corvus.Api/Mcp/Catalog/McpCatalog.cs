namespace Corvus.Api.Mcp.Catalog;

public static partial class McpCatalog
{
    public static IReadOnlyList<McpOperation> All { get; } =
        Array.AsReadOnly(Hub().Concat(Systems()).Concat(Docker()).ToArray());

    private static readonly Dictionary<string, McpOperation> ById = All.ToDictionary(op => op.Id, StringComparer.Ordinal);
    public static McpOperation? Find(string id) => ById.GetValueOrDefault(id);

    private static IEnumerable<McpOperation> Hub()
    {
        yield return new("hub_ready", "GET", "/api/ready");
        yield return new("hub_capabilities", "GET", "/api/v1/capabilities");
        yield return new("hub_version", "GET", "/api/version");
        yield return new("settings_read", "GET", "/api/settings", sensitive: true);
        yield return new("settings_public", "GET", "/api/settings/public");
        yield return new("settings_update", "PUT", "/api/settings", body: "*");
        yield return new("database_stats", "GET", "/api/settings/db-stats");
        yield return new("events_stream", "GET", "/api/stream/events", stream: true, sensitive: true);
        const string filters = "page:integer? limit:integer? category? search?";
        yield return new("activity_list", "GET", "/api/activity-logs", Scope.System, filters, sensitive: true);
        yield return new("activity_all", "GET", "/api/activity-logs", query: filters, sensitive: true);
        yield return new("services_all", "GET", "/api/services", sensitive: true);
        yield return new("dashboard_hub_summary", "GET", "/api/dashboard/summary", sensitive: true);
        yield return new("status_page", "GET", "/api/status-page");
        yield return new("users_list", "GET", "/api/users", sensitive: true);
        yield return new("user_create", "POST", "/api/users", body: "username password role");
        yield return new("user_role", "PUT", "/api/users/{id}/role", body: "role");
        yield return new("user_delete", "DELETE", "/api/users/{id}");
        yield return new("registration_toggle", "POST", "/api/auth/toggle-registration", body: "enabled:boolean");
        yield return new("password_change", "POST", "/api/auth/change-password", body: "currentPassword newPassword");
        yield return new("notification_test", "POST", "/api/notifications/test",
            body: "channel webhookUrl? botToken? chatId? smtpHost? smtpPort:integer? smtpUser? smtpPass? smtpFrom? smtpFromName? smtpTo? smtpTls:boolean?");

        const string backups = "/api/v1/backups";
        yield return new("backup_download", "GET", "/api/backup/download", sensitive: true, job: true);
        yield return new("backup_events", "GET", "/api/backup-events", query: "limit:integer?", sensitive: true);
        yield return new("backups_list", "GET", backups, sensitive: true);
        yield return new("backups_create", "POST", backups, job: true);
        yield return new("backups_policy", "PUT", backups + "/policy", body: "intervalHours:integer keep:integer");
        yield return new("backups_download", "GET", backups + "/{id}/download", sensitive: true, job: true);
        yield return new("backups_verify", "POST", backups + "/{id}/verify", job: true);
        yield return new("backups_restore", "POST", backups + "/{id}/restore", body: "confirmation acceptDataLoss:boolean", job: true);
        yield return new("backups_cancel_restore", "DELETE", backups + "/pending");

        const string alerts = "/api/alerts/rules";
        const string rule = "name targetType? targetId? metric? operator? thresholdValue:number durationSeconds:integer? cooldownMinutes:integer? isEnabled:boolean?";
        yield return new("alerts_list", "GET", alerts);
        yield return new("alert_read", "GET", alerts + "/{id}");
        yield return new("alert_create", "POST", alerts, body: rule);
        yield return new("alert_update", "PUT", alerts + "/{id}", body: rule);
        yield return new("alert_delete", "DELETE", alerts + "/{id}");

        yield return new("incidents_list", "GET", "/api/incidents");
        yield return new("incident_create", "POST", "/api/incidents", body: "title message severity? isPinned:boolean? status?");
        yield return new("incident_update", "PUT", "/api/incidents/{id}", body: "title message severity isPinned:boolean status");
        yield return new("incident_resolve", "POST", "/api/incidents/{id}/resolve");
        yield return new("incident_delete", "DELETE", "/api/incidents/{id}");

        const string monitors = "/api/push-monitors";
        yield return new("push_monitors_list", "GET", monitors, sensitive: true);
        yield return new("push_monitor_create", "POST", monitors, body: "name token? expectedIntervalMinutes:integer? gracePeriodMinutes:integer?");
        yield return new("push_monitor_update", "PUT", monitors + "/{id}", body: "name expectedIntervalMinutes:integer gracePeriodMinutes:integer");
        yield return new("push_monitor_delete", "DELETE", monitors + "/{id}");

        // Individual service and uptime operations enforce ownership in the repository.
        const string service = "name description? url? icon? category? healthCheckUrl? checkType? port:integer? isPublic:boolean? " +
            "isUptimeEnabled:boolean? checkInterval:integer? maxRetries:integer? retryInterval:integer? timeoutSeconds:integer? " +
            "ignoreTls:boolean? acceptedStatusCodes? httpMethod? expectedBody? tags:strings?";
        yield return new("services_list", "GET", "/api/services", Scope.System);
        yield return new("service_create", "POST", "/api/services", Scope.System, body: service);
        yield return new("service_read", "GET", "/api/services/{id}", Scope.System, sensitive: true);
        yield return new("service_update", "PUT", "/api/services/{id}", Scope.System, body: service);
        yield return new("service_delete", "DELETE", "/api/services/{id}", Scope.System);
        yield return new("services_reorder", "PUT", "/api/services/reorder", body: "serviceIds:strings");
        yield return new("uptime_read", "GET", "/api/uptime", Scope.System, query: "service_id range? summary:boolean? page:integer?");
        yield return new("uptime_daily", "GET", "/api/uptime/{id}/daily-stats", Scope.System, query: "days:integer?");
        yield return new("uptime_test", "POST", "/api/uptime/test-connection", body: "checkType? url? port:integer? timeoutSeconds:integer? ignoreTls:boolean? expectedBody?");
    }
}
