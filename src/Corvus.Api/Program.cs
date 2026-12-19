using Corvus.Api.Mcp;
using Corvus.Api.Services.Backups;
using Corvus.Api.BackgroundServices;
using Corvus.Api.Data;
using Corvus.Api.Endpoints;
using Corvus.Api.Models;
using Corvus.Api.Services;
using Microsoft.AspNetCore.HttpOverrides;

[module: Dapper.DapperAot]

// Port ayarı (CORVUS_PORT veya varsayılan 8090)
string port = Environment.GetEnvironmentVariable("CORVUS_PORT") ?? "8090";

// Docker HEALTHCHECK modu: sunucuyu başlatmadan çalışan örneği yoklar ve çıkar
if (Corvus.Api.Utils.HealthProbe.IsRequested(args))
{
    Environment.Exit(await Corvus.Api.Utils.HealthProbe.RunAsync(port));
}

bool setupCode = args is ["--setup-code"];
var builder = WebApplication.CreateSlimBuilder(setupCode ? [] : args);
if (setupCode)
{
    var factory = new DbConnectionFactory(builder.Configuration);
    try
    {
        if (File.Exists(factory.DatabasePath) && new SetupStore(factory).IssueCode() is { } code)
        {
            Console.WriteLine(code);
            return;
        }
    }
    catch (Microsoft.Data.Sqlite.SqliteException) { }
    Console.Error.WriteLine("Setup unavailable. Start an unclaimed Hub first.");
    Environment.ExitCode = 1;
    return;
}

var address = Environment.GetEnvironmentVariable("CORVUS_LOOPBACK_ONLY") == "1" ? "127.0.0.1" : "0.0.0.0";
builder.WebHost.UseUrls($"http://{address}:{port}");

// JSON AOT Source Generator yapılandırması
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, CorvusJsonSerializerContext.Default);
});

// HTTP Client & Bağımlılık Enjeksiyonu
builder.Services.AddHttpClient();

// Ters Proxy (Docker, Nginx, Traefik, Cloudflare vb.) baslik destegi.
// X-Forwarded-* yalnizca loopback + ozel aglardan (veya CORVUS_KNOWN_PROXIES listesinden) gelen eslerden kabul edilir;
// aksi halde internetten gelen istemci sahte X-Forwarded-For ile IP tabanli giris hiz sinirini atlatabilir.
string? knownProxiesEnv = Environment.GetEnvironmentVariable(Corvus.Api.Services.Auth.ForwardedHeadersTrust.EnvVar);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    Corvus.Api.Services.Auth.ForwardedHeadersTrust.Apply(options, knownProxiesEnv);
});
builder.Services.AddHttpClient("NotificationClient")
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false
    });
builder.Services.AddSingleton<IDbConnectionFactory, DbConnectionFactory>();
builder.Services.AddSingleton<SetupStore>();
builder.Services.AddSingleton<SetupAccess>();
builder.Services.AddScoped<SetupProbe>();
builder.Services.AddSingleton<HubBackups>();
builder.Services.AddHostedService<BackupScheduler>();
builder.Services.AddScoped<IServicesRepository, ServicesRepository>();
builder.Services.AddScoped<IMetricsRepository, MetricsRepository>();
builder.Services.AddScoped<IUptimeRepository, UptimeRepository>();
builder.Services.AddScoped<IBackupRepository, BackupRepository>();
builder.Services.AddScoped<IPushMonitorRepository, PushMonitorRepository>();
builder.Services.AddScoped<IIncidentRepository, IncidentRepository>();
builder.Services.AddSingleton<ISettingsRepository, SettingsRepository>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddSingleton<ISessionRepository, SessionRepository>();
builder.Services.AddScoped<IAlertRuleRepository, AlertRuleRepository>();
builder.Services.AddScoped<IActivityLogRepository, ActivityLogRepository>();
builder.Services.AddSingleton<AutomationStore>();
builder.Services.AddScoped<AutomationRunner>();
builder.Services.AddHostedService<AutomationWorker>();
builder.Services.AddScoped<ISystemRepository, SystemRepository>();
builder.Services.AddScoped<ISystemMetricRepository, SystemMetricRepository>();
builder.Services.AddSingleton<IDeploymentRepository, DeploymentRepository>();
builder.Services.AddSingleton<Corvus.Api.Services.Deployments.IDeploymentLockManager, Corvus.Api.Services.Deployments.DeploymentLockManager>();
builder.Services.AddSingleton<Corvus.Api.Services.Deployments.DeploymentEngine>();
builder.Services.AddSingleton<Corvus.Api.Services.Deployments.IDeploymentEngine>(sp => sp.GetRequiredService<Corvus.Api.Services.Deployments.DeploymentEngine>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<Corvus.Api.Services.Deployments.DeploymentEngine>());
builder.Services.AddSingleton<Corvus.Api.Services.Deployments.IDeployWebhookTokenValidator, Corvus.Api.Services.Deployments.DeployWebhookTokenValidator>();

builder.Services.AddSingleton<IDockerHttpClient, DockerHttpClient>();
builder.Services.AddSingleton<IDockerService, DockerService>();
builder.Services.AddSingleton<Corvus.Api.Services.Auth.ILoginRateLimiter, Corvus.Api.Services.Auth.LoginRateLimiter>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<CorvusAuthFilter>();
builder.Services.AddSingleton<Corvus.Api.Services.Notifications.IDiscordChannelSender, Corvus.Api.Services.Notifications.DiscordChannelSender>();
builder.Services.AddSingleton<Corvus.Api.Services.Notifications.ITelegramChannelSender, Corvus.Api.Services.Notifications.TelegramChannelSender>();
builder.Services.AddSingleton<Corvus.Api.Services.Notifications.INtfyChannelSender, Corvus.Api.Services.Notifications.NtfyChannelSender>();
builder.Services.AddSingleton<Corvus.Api.Services.Notifications.IWebhookChannelSender, Corvus.Api.Services.Notifications.WebhookChannelSender>();
builder.Services.AddSingleton<Corvus.Api.Services.Notifications.ISlackChannelSender, Corvus.Api.Services.Notifications.SlackChannelSender>();
builder.Services.AddSingleton<Corvus.Api.Services.Notifications.ISmtpChannelSender, Corvus.Api.Services.Notifications.SmtpChannelSender>();
builder.Services.AddSingleton<INotificationService>(sp => new NotificationService(
    sp.GetRequiredService<ISettingsRepository>(),
    sp.GetRequiredService<Corvus.Api.Services.Notifications.IDiscordChannelSender>(),
    sp.GetRequiredService<Corvus.Api.Services.Notifications.ITelegramChannelSender>(),
    sp.GetRequiredService<Corvus.Api.Services.Notifications.INtfyChannelSender>(),
    sp.GetRequiredService<Corvus.Api.Services.Notifications.IWebhookChannelSender>(),
    sp.GetRequiredService<Corvus.Api.Services.Notifications.ISlackChannelSender>(),
    sp.GetRequiredService<Corvus.Api.Services.Notifications.ISmtpChannelSender>(),
    sp.GetRequiredService<ILogger<NotificationService>>()
));
builder.Services.AddSingleton<IFlappingDetector, FlappingDetector>();
builder.Services.AddSingleton<IEventBroadcaster, EventBroadcaster>();
builder.Services.AddSingleton<IUpdateCheckerService, UpdateCheckerService>();
builder.Services.AddSingleton<IOciRegistryClient, OciRegistryClient>();
builder.Services.AddSingleton<IComposeFileService, ComposeFileService>();
builder.Services.AddSingleton<IAutoHealingService, AutoHealingService>();
builder.Services.AddSingleton<IActivityLogService, ActivityLogService>();
builder.Services.AddHostedService(sp => (ActivityLogService)sp.GetRequiredService<IActivityLogService>());

// Sistemler (Systems) Yönetimi Servisleri
builder.Services.AddSingleton<Corvus.Api.Services.Systems.ITelemetryRingBuffer, Corvus.Api.Services.Systems.TelemetryRingBuffer>();
builder.Services.AddScoped<Corvus.Api.Services.Systems.ISystemStatusService, Corvus.Api.Services.Systems.SystemStatusService>();
builder.Services.AddScoped<Corvus.Api.Services.Systems.ISystemAuthService, Corvus.Api.Services.Systems.SystemAuthService>();
builder.Services.AddSingleton<Corvus.Api.Services.Systems.ISystemTunnelManager, Corvus.Api.Services.Systems.SystemTunnelManager>();
builder.Services.AddSingleton<Corvus.Api.Services.Systems.ISystemdServiceClient, Corvus.Api.Services.Systems.SystemdServiceClient>();

// Arka Plan Servisleri
builder.Services.AddSingleton<DiscoveryClock>();
builder.Services.AddHostedService<ContainerDiscoveryService>();
builder.Services.AddHostedService<SystemMetricsCollector>();
builder.Services.AddHostedService<UptimeCheckerService>();
builder.Services.AddHostedService<RetentionCleanupService>();
builder.Services.AddHostedService<MemoryTrimmerBackgroundService>();
builder.Services.AddHostedService<ThresholdEvaluatorService>();
builder.Services.AddHostedService<Corvus.Api.BackgroundServices.MetricsBatchFlusherBackgroundService>();
builder.Services.AddHostedService<Corvus.Api.BackgroundServices.MetricsRetentionWorker>();
builder.Services.AddHostedService<Corvus.Api.BackgroundServices.SystemWatchdogService>();

// CORS (Sertleştirilmiş Güvenlik: Geliştirme modu veya CORVUS_ALLOWED_ORIGINS ile kontrollü erişim)
string? allowedOriginsEnv = Environment.GetEnvironmentVariable("CORVUS_ALLOWED_ORIGINS");
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        if (!string.IsNullOrWhiteSpace(allowedOriginsEnv))
        {
            var origins = allowedOriginsEnv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            policy.WithOrigins(origins)
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        }
        else if (builder.Environment.IsDevelopment())
        {
            policy.AllowAnyHeader()
                  .AllowAnyMethod()
                  .SetIsOriginAllowed(_ => true)
                  .AllowCredentials();
        }
        else
        {
            // Üretimde rastgele origin'lere kimlikli (credentialed) erişim engellenir (Same-origin otomatik çalışır)
            policy.AllowAnyHeader()
                  .AllowAnyMethod();
        }
    });
});

builder.Services.AddScoped<McpAccess>();
builder.Services.AddScoped<McpTools>();
builder.Services.AddSingleton<McpDispatch>();
builder.Services.AddSingleton<McpJobs>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<McpJobs>());

var app = builder.Build();
using var backupLease = app.Services.GetRequiredService<HubBackups>().AcquireLease();

var invalidProxyEntries = Corvus.Api.Services.Auth.ForwardedHeadersTrust.Apply(new ForwardedHeadersOptions(), knownProxiesEnv);
if (invalidProxyEntries.Count > 0)
{
    app.Logger.LogWarning("{EnvVar} içindeki geçersiz girdiler yok sayıldı: {Entries}",
        Corvus.Api.Services.Auth.ForwardedHeadersTrust.EnvVar,
        Corvus.Api.Utils.SecuritySanitizer.SanitizeLog(string.Join(", ", invalidProxyEntries)));
}

// Gerçek TCP eşini X-Forwarded-For uygulanmadan önce sakla (SSO başlık güveni bu adrese göre verilir)
app.Use((context, next) =>
{
    context.Items[Corvus.Api.Services.Auth.ForwardedHeadersTrust.PeerIpItemKey] = context.Connection.RemoteIpAddress;
    return next(context);
});
app.UseForwardedHeaders();

// Veritabanı otomatik migration çalıştırma
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        var backups = scope.ServiceProvider.GetRequiredService<HubBackups>();
        bool changed = backups.BeforeMigration(scope.ServiceProvider.GetRequiredService<IAuthService>().IsAuthEnabled);
        DatabaseMigrator.Migrate(db, logger);
        if (!scope.ServiceProvider.GetRequiredService<IAuthService>().IsAuthEnabled &&
            scope.ServiceProvider.GetRequiredService<SetupAccess>().Status.Step != 0)
            throw new InvalidOperationException("First-run setup requires CORVUS_AUTH_ENABLED=true.");
        if (changed)
        {
            backups.AfterMigration();
            app.Lifetime.ApplicationStarted.Register(backups.Started);
        }
        scope.ServiceProvider.GetRequiredService<AutomationStore>().Recover(AutomationRunner.Now, changed);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Veritabanı migration veya başlangıç temizliği sırasında kritik hata!");
        throw;
    }
}

// Global HTTP Güvenlik Başlıkları (Security Hardening)
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Content-Type-Options"] = "nosniff";
    headers["X-Frame-Options"] = "DENY";
    headers["Referrer-Policy"] = "same-origin";
    headers["Content-Security-Policy"] = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; img-src 'self' data: https:; font-src 'self' data: https://fonts.gstatic.com; connect-src 'self' ws: wss: https://fonts.googleapis.com https://fonts.gstatic.com; frame-ancestors 'none'; base-uri 'self';";
    await next();
});

app.Use(async (context, next) =>
{
    try { await next(); }
    catch (Corvus.Api.Services.SessionStoreException) when (!context.Response.HasStarted)
    {
        app.Logger.LogError("Session storage operation failed.");
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    }
    catch (Corvus.Api.Services.Docker.DockerInventoryException) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
    }
});

app.UseCors();
app.UseWebSockets();
app.Use(SetupGate.Invoke);

// Statik Dosyalar (Frontend SPA çıktısı için optimize önbellekleme)
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        // Vite tarafından hash'lenmiş JS/CSS varlıkları için 1 yıllık immutable önbellek
        if (ctx.File.Name.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || 
            ctx.File.Name.EndsWith(".css", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        }
        else if (ctx.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        }
    }
});

// Minimal API Endpoint Grupları
app.MapSetupEndpoints();
app.MapCorvusMcp();
app.MapReadinessEndpoints();
app.MapServicesEndpoints();
app.MapContainersEndpoints();
app.MapMetricsEndpoints();
app.MapUptimeEndpoints();
app.MapPushEndpoints();
app.MapAuthEndpoints();
app.MapUsersEndpoints();
app.MapDashboardEndpoints();
app.MapSettingsEndpoints();
app.MapBackupEndpoints();
app.MapBackupCenter();
app.MapStatusPageEndpoints();
app.MapIncidentEndpoints();
app.MapNotificationEndpoints();
app.MapStreamEndpoints();
app.MapComposeEndpoints();
app.MapDeploymentsEndpoints();
app.MapDeployWebhookEndpoints();
app.MapAlertRulesEndpoints();
app.MapActivityLogEndpoints();
app.MapAutomationEndpoints();
app.MapSystemsEndpoints();
app.MapHostTerminal();
app.MapAgentTunnelEndpoints();

// SPA Routing Fallback (Asla önbelleklenmemeli; her zaman taze chunk hash'lerini döndürür)
app.MapFallbackToFile("index.html", new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate, max-age=0";
        ctx.Context.Response.Headers.Pragma = "no-cache";
        ctx.Context.Response.Headers.Expires = "0";
    }
});

app.Run();
