<p align="center">
  <img src=".github/assets/banner.jpg" alt="Corvus Banner" width="100%" />
</p>

<h1 align="center">Corvus</h1>

<p align="center">
  <strong>One Hub for Docker, uptime and scoped MCP access.</strong>
</p>

<p align="center">
  A self-hosted cockpit for homelabs and VPS fleets, built with .NET 10 Native AOT.
</p>

<p align="center">
  <a href="https://demo.usecorvus.me"><img src="https://img.shields.io/badge/Live_Demo-demo.usecorvus.me-10b981?logo=googlechrome&logoColor=white" alt="Live Demo" /></a>
  <a href="https://usecorvus.me"><img src="https://img.shields.io/badge/Website-usecorvus.me-blue?logo=googlechrome" alt="Website" /></a>
  <img src="https://img.shields.io/badge/.NET-10.0_Native_AOT-512BD4?logo=dotnet" alt=".NET 10" />
  <img src="https://img.shields.io/badge/Container-ghcr.io%2Fbrhnshn%2Fcorvus-24292e?logo=github" alt="GHCR Image" />
  <img src="https://img.shields.io/badge/Database-SQLite_+__Dapper.AOT-003B57?logo=sqlite" alt="Database" />
  <a href="https://github.com/brhnshn/Corvus/actions/workflows/codeql.yml"><img src="https://github.com/brhnshn/Corvus/actions/workflows/codeql.yml/badge.svg" alt="CodeQL" /></a>
  <a href="https://coderabbit.ai"><img src="https://img.shields.io/badge/CodeRabbit-Reviewed-ff5722?logo=coderabbit" alt="CodeRabbit" /></a>
  <img src="https://img.shields.io/badge/i18n-English_%7C_T%C3%BCrk%C3%A7e-blue" alt="i18n" />
  <img src="https://img.shields.io/badge/License-MIT-blue" alt="License" />
</p>

<p align="center">
  <a href="README.md"><img src="https://img.shields.io/badge/Language-English-blue?style=for-the-badge" alt="English" /></a>
  <a href="README.tr.md"><img src="https://img.shields.io/badge/Dil-Türkçe-red?style=for-the-badge" alt="Türkçe" /></a>
</p>

## Corvus 2.0

Track host resources, container health and uptime in one Hub. Add remote machines through outbound Agent connections. Keep your data in the SQLite volume.

![Overview](docs/screenshots/dashboard.png)

_Screenshots use sample data. The hosted demo and the latest published image may show an earlier version._

[Containers](docs/screenshots/containers.png) · [MCP](docs/screenshots/mcp.png) · [Mobile](docs/screenshots/mobile.png) · [Architecture](docs/architecture.md) · [Kuzgun](docs/design-system.md)

## Install with one Compose file

Save this as `docker-compose.yml` in an empty directory. To pin the release, replace `latest` with `2.0.0`.

```yaml
services:
  corvus:
    image: ghcr.io/brhnshn/corvus:latest
    container_name: corvus
    restart: unless-stopped
    ports:
      - "${CORVUS_BIND_ADDRESS:-127.0.0.1}:8090:8090"
    environment:
      - CORVUS_PORT=8090
      - CORVUS_DATA_DIR=/data
      - DOCKER_SOCKET=/var/run/docker.sock
      - CORVUS_AUTH_ENABLED=true
    security_opt:
      - no-new-privileges:true
    extra_hosts:
      - "host.docker.internal:host-gateway"
    logging:
      driver: "json-file"
      options:
        max-size: "10m"
        max-file: "3"
    volumes:
      # Docker socket mount:
      # A :ro bind still permits write operations through the Docker API.
      # Restrict API calls through a policy-enforcing proxy for monitoring.
      - /var/run/docker.sock:/var/run/docker.sock
      # Persistent SQLite database volume
      - corvus-data:/data

volumes:
  corvus-data:
```

```sh
docker compose up -d --wait
```

Open [the local panel](http://127.0.0.1:8090) and register the first administrator before enabling remote access. For a remote server, first run `ssh -N -L 8090:127.0.0.1:8090 user@server` on your computer. Use HTTPS for shared access. The default bind is now loopback. Check `CORVUS_BIND_ADDRESS`, existing proxy routes and the project volume before upgrading.

For a new 2.0 Hub, run `docker compose exec corvus ./Corvus.Api --setup-code` on the server. Enter the single-use code within ten minutes, review checks, choose local permissions and optionally connect MCP. Management permissions and MCP start off. Installations with existing users skip this flow.

Direct Docker socket access can control the host even with a read-only bind. For monitoring use a policy-enforcing [socket proxy](docker-compose.monitor.yml). Host SSH, the systemd bridge and managed files require [separate Linux setup](docs/host-access.md).

### First run

![Welcome](docs/screenshots/setup-welcome.png)

<details>
<summary>Show all five steps · sample data</summary>

![First administrator](docs/screenshots/setup-claim.png)

![System checks](docs/screenshots/setup-checks.png)

![Local permissions](docs/screenshots/setup-permissions.png)

![MCP connection](docs/screenshots/setup-assistant.png)

![Review](docs/screenshots/setup-summary.png)

</details>

[Install and upgrade](docs/first-run.md) · [AI assistant setup](docs/ai-setup.md) · [MCP](docs/mcp.md)

## MCP

In Settings → MCP, create an expiring connection. Select one target and start with `memory_read`. Ask for RAM usage and the sample time. Full access is off by default. It respects the host configuration, your account role and required approvals.

[Codex · Claude Code · Streamable HTTP](docs/mcp.md)

### Optional remote agent

Use the Hub URL and the key issued for that specific system. The outbound WebSocket uses `/api/v1/agent/tunnel`.

```bash
docker run -d \
  --name corvus-agent \
  --restart unless-stopped \
  -v /var/run/docker.sock:/var/run/docker.sock:ro \
  -v /proc:/host/proc:ro \
  -v /sys:/host/sys:ro \
  -e CORVUS_HUB_URL=wss://corvus.yourdomain.com \
  -e CORVUS_NODE_KEY=YOUR_NODE_KEY \
  ghcr.io/brhnshn/corvus-agent:latest
```

## 🎯 Architectural Scope & Philosophy

| Architectural Aspect | Corvus Design Approach | Traditional Heavy Stacks |
|:---|:---|:---|
| **Container Footprint** | **Single All-in-One Container** (~45 MB image) | Multi-container setups (App + Database + Cache) |
| **Database Dependency**| **Zero External DB** (Embedded SQLite WAL, single `.db` file) | Some tools require a dedicated PostgreSQL or MongoDB |
| **Docker Integration** | **Docker socket (full API access) or least-privilege [socket proxy](#option-b-docker-compose-composeyaml)** | Direct root-equivalent socket access |
| **Combined Scope** | **Container Lifecycle + Extended Uptime & SSL + Public Status Page** | Fragmented across 2-3 separate tools |
| **Backup / Portability**| **Single-file copy or `VACUUM INTO` snapshot download** | Database dumps (`pg_dump`, `mongodump`, volume exports) |

---

## 🔬 The Native AOT Engineering Advantage

Corvus is built from the ground up to challenge the misconception that modern enterprise frameworks require heavy containers:

1. **Zero CLR Virtual Machine Overhead:** Compiled ahead-of-time (`PublishAot=true`) directly to an optimized Linux x64/ARM64 ELF executable. There is no JIT compilation, dynamic IL generation, or heavy runtime metadata bundled in the image.
2. **Minimal Base Image:** Operates on top of `mcr.microsoft.com/dotnet/runtime-deps:10.0`.
3. **Aggressive Low-Memory Tuning:**
   - Non-concurrent workstation GC (`ServerGarbageCollection=false`, `DOTNET_gcConcurrent=0`).
   - Conservative allocation policy (`DOTNET_GCConserveMemory=9`).
   - Glibc arena constraints (`MALLOC_ARENA_MAX=2`).
   - Built-in `MemoryTrimmerBackgroundService` that flushes SQLite connection pools and invokes native `malloc_trim(0)` every 3 minutes.
4. **Embedded SQLite with Write-Ahead Logging (WAL):** Sub-millisecond reads/writes with automated rolling data retention cleanups (`RetentionCleanupService`), ensuring database files never suffer from unmonitored disk bloat.

---

## ✨ Key Features

<details>
<summary><strong>Show the full feature list</strong> (deployments, multi-node, systemd, alerting, RBAC, backups and more)</summary>

- **🚀 Native AOT Container Deployment Center & CI/CD Inbound Webhook:**
  - **Self-Hosted PaaS Engine (`DeploymentEngine.cs`):** 1-click rolling container deployments with discrete 5-step visual progress stepper (`Queued` ➔ `Pulling` ➔ `Recreating` ➔ `Healthcheck` ➔ `Live`).
  - **Image preflight.** A failed pull leaves the running container in place.
  - **Verified handoff.** Single-instance replacement can interrupt service. Corvus verifies the new container, data mounts and health before recording the handoff. Cleanup follows the durable record.
  - **Dual-Path Buffering Architecture:** Real-time Docker pull layer progress streams straight from RAM to SSE subscribers (<1ms latency) via `IEventBroadcaster`, while batching writes to SQLite WAL to eliminate database locks (`SQLITE_BUSY`).
  - **Synchronous CI/CD Pipeline Gate (`&wait=true`):** `POST /api/hooks/deploy/{token}?wait=true` keeps the HTTP connection open and returns HTTP 200 on success or HTTP 500 on failure, enabling GitHub Actions workflows to fail immediately on bad deployments without external tooling.
  - **Modular ANSI Terminal & Resilient F5 Reconnection:** High-contrast dark terminal log viewer with regex search and clipboard copy, maintaining active deployment state in `localStorage` across page refreshes.
  - **Zero-Friction CI/CD Webhook Wizard:** 1-click modal generating secure deploy tokens and ready-to-use GitHub Actions workflow YAML files.

- **🌐 Multi-Node Systems Cockpit & Edge Agent (`/systems`):**
  - **Zero-Inbound Port Architecture:** Edge servers connect outbound to Corvus Hub over encrypted TLS WebSocket (`/api/v1/agent/tunnel`), requiring zero open ports or firewall changes on monitored nodes.
  - **Ultra-Lightweight Edge Agent (`src/Corvus.Agent`):** Standalone .NET 10 Native AOT executable consuming <10 MB RAM, collecting CPU, RAM, Disk, and Network telemetries directly via Linux `/proc` filesystem.
  - **Zero-Alloc In-Memory Ring Buffer:** Stores rolling 60 telemetry points (3 minutes) in RAM using a 128-byte unmanaged struct (~7.2 KB RAM per node; ~360 KB for 50 systems) with 60s batched disk flushes.
  - **100ms Adaptive Systems SSE Stream (`/api/systems/{id}/stream`):** Delivers ultra-responsive real-time metric streams straight to the dashboard with zero polling overhead.
  - **Remote Docker Orchestration via Tunnel:** Manage remote containers (`start`, `stop`, `restart`, `logs`) across disparate VPS nodes directly through the Corvus UI cockpit.
  - **1-Click Host Registration:** Instant Docker run command generated with cryptographically secure node tokens (`crv_live_...`).
- **⚙️ Linux systemd and journal**
  - Inspect services on the Hub or a selected agent. Admins can control services and read logs.
  - **Follow live** checks for new entries two seconds after each response. Stop following or close the window to stop polling.
- **📝 Compose editor**
  - Review the target name and ID before editing YAML or `.env`. The editor saves a `.bak` copy of each file it replaces.
  - Save first, then apply the returned revision with Docker Compose. Check the project state before retrying an interrupted deployment.
- **⌨️ Universal Command Palette (`Ctrl+K` / `Cmd+K`) & Micro-Animations:**
  - **Zero-Dependency Fuzzy Search (`fuzzySearch.ts`):** Lightweight string matching algorithm delivering instant results across all pages, containers, actions, and settings.
  - **Full Keyboard Navigation:** Arrow key browsing (`↑`/`↓`/`Enter`) with quick shortcuts (`G D` Dashboard, `G C` Containers, `G S` Systems, `G A` Activity, `R` Refresh).
  - **Interactive Micro-Transitions (`PageTransition.tsx`, `useAnimatedNumber.ts`, `Skeleton.tsx`):** 180-220ms spring physics entrance transitions honoring `prefers-reduced-motion`, smooth live metric counter interpolations, and shimmer skeleton loading states.
- **📜 Event History & Audit Timeline (`/activity`):**
  - **Structured Audit Logging Engine (`015_activity_logs.sql`):** Captures container lifecycle changes (start, stop, restart), metric threshold alerts, and administrator actions.
  - **Non-Blocking Channel Pipeline (`ActivityLogService.cs`):** High-throughput, zero-latency buffered queuing using `System.Threading.Channels` with automated retention cleanup.
  - **Chronological Timeline UI (`ActivityTimeline/`):** Filter by event categories (`container`, `alert`, `security`, `service`, `system`), search by resource, and view detailed JSON payloads.
- **🚨 Proactive Metric Threshold Alerting Engine:**
  - **User-Configurable Metric Rules (`014_alert_rules.sql`):** Set CPU, RAM, and Disk % thresholds with customizable evaluation duration and anti-spam cooldown protection.
  - **Background Sliding Window Evaluator (`ThresholdEvaluatorService.cs`):** Continuous 20-second evaluation preventing false positives from transient spikes.
  - **Multi-Channel Dispatch:** Real-time breach warnings and `[RESOLVED]` recovery notifications dispatched across Discord, Telegram, Slack, SMTP, Ntfy, and Webhooks.
- **[Kuzgun](docs/design-system.md)** · One dark theme, shared controls and two overview layouts.
- **🔐 3-Tier Role-Based Access Control (RBAC) & Security Hardening:**
  - Granular `admin` (full system mutation), `operator` (container & stack operations), and `viewer` (read-only audit) roles protected at the endpoint level via `CorvusAuthFilter`.
  - **Zero-Trust Network Hardening & SSRF Defense (`SsrfGuard`):** Prohibits requests to AWS/GCP/Azure Cloud Metadata (`169.254.169.254`), IPv6 link-local addresses, and DNS rebinding attacks across uptime health probes and outbound webhooks.
  - **Closed Registration & Secure First-Run Setup:** First-run onboarding securely provisions the initial administrator and automatically disables open registration; sensitive system tokens and notification secrets (`smtp_pass`, webhook secrets) are masked on API responses.
  - **Persistent Session Store (`user_sessions` table):** Ensures user sessions survive container upgrades, restarts, and redeployments without losing sub-microsecond in-memory verification.
  - Modular **Profile & Security View** (`/profile`): Self-service password updates, 2FA management, and administrative user provisioning.
  - Centralized `corvus_unauthorized` session interceptor and resilient dynamic module reloader (`lazyWithRetry` & `ChunkErrorBoundary`).
- **📱 Mobile Glass Bottom Navigation Bar:**
  - 7-tab frosted glass bottom navigation bar (`BottomNav.tsx`) with expanding active tabs, sliding indicator, and safe-area notch padding.
  - Clean edge-to-edge mobile experience without redundant top bars or drawer clutter.
- **🌍 Fully Bilingual & Compile-Time i18n:**
  - Native React 19 Context with zero external library overhead (~1.2 KB) and compile-time type safety (`DeepStringify`).
  - English (`en`) as default, Turkish (`tr`) fully supported with one-click seamless switcher.
  - Outbound alerts (Discord, Telegram, Ntfy, Webhooks) synchronized to the configured system language.
- **🧠 In-Memory Micro-Cache & Aggressive Memory Compaction (Memory Trimmer):**
  - 2.5–10 second zero-allocation in-memory cache: Eliminates 90% of redundant Docker socket and SQLite calls during rapid tab switching (<150 KB memory footprint).
  - Batch container stats endpoint (`GET /api/containers/stats-summary`) with `one-shot=true` and sliding CPU delta calculation, eliminating Docker Engine 1-second sampling sleep and delivering sub-100ms instant metrics.
  - **MemoryTrimmerBackgroundService:** Periodically (every 3 min) flushes SQLite connection pools (`ClearAllPools`), truncates WAL logs via `PRAGMA wal_checkpoint(TRUNCATE);`, invokes Gen 2 aggressive compacting GC, and calls Linux libc `malloc_trim(0)`.
  - **Non-Concurrent Workstation GC** (`DOTNET_gcConcurrent=0`) and `DOTNET_GCConserveMemory=9` locking idle RAM strictly between 20–30 MB.
  - **RetentionCleanupService:** Performs automatic SQLite `VACUUM;` after daily cleanups to return orphaned freelist storage directly back to the host filesystem.
- **🚀 Dual-Mode Service Launcher & Smart Container Sync:**
  - **Smart Automatic Discovery:** Discovers Docker containers via direct Docker socket communication (`/var/run/docker.sock`). Caches unchanged container environment variables via `_inspectCache` and skips redundant database write transactions using `ComputeFingerprint`.
  - **Manual Services:** Add external URLs, bare-metal endpoints, IoT devices, or local services.
  - **Visual Reordering:** Drag & drop / up-down service ordering with persistent `display_order`.
- **🛡️ Advanced 3-State Resilience & Health Engine:**
  - `healthy` ➔ `degraded` ➔ `down` state machine: Prevents panicky false alarms during transient network glitches; only raises alarms after 3 consecutive failures.
  - Concurrent health probing powered by `Parallel.ForEachAsync` with bounded concurrency.
  - Automatic container loopback networking resolution (`host.docker.internal` / default bridge gateway routing).
- **⏱️ Extended Endpoint Uptime, ICMP Ping & Proactive SSL Expiry:**
  - **ICMP Ping Monitor:** Asynchronous packet round-trip latency (RTT) and reachability diagnostics via `System.Net.NetworkInformation.Ping` for bare-metal nodes, switches, and routers (`checkType: 'ping'`).
  - **Proactive SSL/TLS Expiry Alerts:** Early alerts dispatched to Discord, Telegram, Ntfy, and Webhooks at 14 and 7 days prior to certificate expiration with level-based daily debounce deduplication.
  - **User-Controlled (Opt-in) Uptime & Live Connection Testing:** One-click **"Web/Domain Only"** filter on discovered containers to isolate HTTP endpoints; verify reachability via instant "Test Connection" button (`POST /api/uptime/test-connection`) before opting in.
  - **Interactive Latency Badges:** Color-coded response time badges in recent checks (<200ms green, 200-500ms amber, >500ms red).
  - **Automatic Reverse Proxy Domain Detection:** Parses Traefik rules (`Host(...)`), Caddy labels, `VIRTUAL_HOST`, `LETSENCRYPT_HOST`, and container environment variables (`NEXT_PUBLIC_SITE_URL`, `SITE_URL`, `APP_URL`) to bind public domains instead of unreachable host loopbacks.
  - **Advanced Monitor Parameters (`AdvancedCheckOptions`):** Independent per-service check intervals (`check_interval`: 10s-300s), custom timeouts (`timeout_seconds`), failure tolerance (`max_retries` / `retry_interval`), ignore TLS errors (`ignore_tls`), accepted HTTP status codes (`accepted_status_codes`, e.g. `200-299, 401`), and HTTP method selection (GET/POST/HEAD).
  - **Native Docker Health Checks for Internal Containers:** Internal background services without exposed web ports are monitored via direct Docker daemon state (`checkType: 'docker'`).
- **🏷️ Multi-Environment Tagging & Quick Filtering:**
  - Assign environment and purpose tags (`Prod`, `Staging`, `DB`, `Internal`, `API`) to services and containers with deterministic FNV-1a pastel coloring.
  - Hybrid tag ingestion: Merges container labels (`corvus.tags`, `environment`, `env`, `com.docker.compose.project`) with SQLite-persisted user overrides (`PUT /api/containers/{id}/tags`).
  - Real-time tag filter bars (`TagFilterBar`) across both Services and Containers pages with instant count badges.
- **🦅 Pure Vector Brand Identity (Hex Sentinel):**
  - Crafted geometric logo fusing the Docker container hexagon, Corvus **C** monogram, and the vigilant raven sentinel.
  - Multi-resolution `favicon.ico`, pure vector `favicon.svg`, mobile PWA manifest, and comprehensive brand guidelines (`docs/branding/BRAND_GUIDELINES.md`).
- **💾 Dual-Mode Backup Management & Disaster Recovery:**
  - **Internal Snapshot Download:** One-click SQLite `VACUUM INTO` point-in-time database snapshot download (`GET /api/backup/download`), lock-free and instantly updating Dashboard stats via SSE.
  - **External Backup Push:** Easy integration for host backup tools (`restic`, `borg`, cron) with dynamic token generator and auto-configured `curl` snippets.
- **🧹 Flexible Data Retention & Storage Telemetry:**
  - Configurable retention presets: 7d, 15d, 30d (recommended), 60d, 90d, 180d, 365d, or **Unlimited (0)**.
  - **Intelligent 24-Hour Retention:** Automatically prunes routine non-state-changing pings older than 24 hours (`is_transition = 0`) while preserving transition audit records and populating 365-day lightweight daily summaries (`uptime_daily_stats`).
  - Informative disk-growth advisories when selecting Unlimited mode.
  - Real-time database disk footprint tracking (`GET /api/settings/db-stats`).
  - Dynamic background cleaner (`RetentionCleanupService`) with SQLite `PRAGMA optimize;`.
- **🖥️ Dedicated Full-Page Container Dashboard (`/containers/:id`):**
  - **URL-Addressable Full-Screen Control Center:** Migrated container inspection, live telemetry, streaming logs, web terminal, and resource management out of cramped popups into a dedicated full-page dashboard with deep-linking (`?tab=`) support (`pages/ContainerDetail/`).
  - **Historical Telemetry Time-Series Charts (`ContainerHistoricalCharts.tsx`):** Responsive `ObsidianAreaChart` charts rendering real-time CPU % load and memory usage trends with dynamic color degradation, custom tooltips, and memory limit context.
  - **Case-Insensitive Normalized Data Accessor (`inspectHelpers.ts`):** Bridges Docker daemon PascalCase properties with client-side camelCase structures, ensuring complete and error-free display of Environment Variables (`Env`), Exposed Port Bindings, Connected Docker Networks, and Storage Volume Mounts.
  - **Zero-Downtime Live Resource Tuning (`POST /api/containers/{id}/update`):** Dynamically adjust CPU cores (`NanoCpus`), RAM limits (`Memory`), and Restart Policies without stopping or restarting the container.
  - **Integrated Live Logs & Interactive xterm Terminal:** Full-screen xterm.js interactive shell (`TerminalTab.tsx`) and keyword-filtered, auto-scrolling SSE log viewer (`LogsTab.tsx`).
- **⚡ Fluid Row-Click Navigation & Quick Actions Toolbar (`ContainerQuickActions.tsx`):**
  - **Whole-Row Direct Click Navigation (`ContainerRow.tsx`):** Replaced 3-dots menu friction with full-row clickability featuring subtle micro-interaction transitions (`hover:bg-white/[0.08] active:scale-[0.998] transition-all`), navigating straight into `/containers/:id`.
  - **In-Row Quick Actions Toolbar:** 1-click icon buttons directly on table rows for instant navigation into Live Logs (`FileText`), Container Overview (`Info`), Telemetry & Resource Limits (`Activity`), and Web Terminal (`Terminal`).
  - **Clickable Published Ports:** External published ports (`host:port ↗`) behave as direct anchor links opening in a new browser tab with event bubbling isolation.
- **📦 OCI Registry Image Sentinel & Digest Tracking:**
  - **Zero-Bandwidth Manifest Inspection (`OciRegistryClient.cs`):** Performs zero-byte HEAD requests to `/v2/{repo}/manifests/{tag}` against Docker Hub, GitHub Container Registry (GHCR), and Quay to detect upstream image releases without downloading heavy layers.
  - **Image updates** `POST /api/containers/{id}/recreate` attempts to replace a local container with a new image. Service can be interrupted. Check deployment status and health after the operation.
- **📝 Compose projects**
  - Admins can edit existing projects managed by the selected Linux agent. The project header also offers group start, stop and restart actions.
- **🛡️ Event-Driven Auto-Healing & Inbound Deploy Webhooks:**
  - **Loop-Guarded Container Auto-Recovery (`AutoHealingService.cs`):** Revives crashed containers upon abnormal exit codes (ExitCode != 0, OOMKilled), guarded by a thread-safe sliding window (max 2 restarts within 15 minutes) to avoid infinite flapping loops.
  - **Instant Recovery Notifications (`NotificationService.cs`):** Multi-channel alerts dispatched across Discord, Telegram, Slack, SMTP, Ntfy, and Webhooks on successful auto-restart.
  - **Constant-Time Inbound Deploy Webhook (`DeployWebhookEndpoints.cs`):** CI/CD deploy webhook endpoint (`POST /api/hooks/deploy/{token}`) verified via cryptographic constant-time comparison (`CryptographicOperations.FixedTimeEquals`).
- **🪵 Interactive Web Terminal (Exec Shell) & Log Streaming:**
  - **In-Browser Web Terminal (`/bin/bash` -> `/bin/sh` -> `/bin/ash` -> `sh`):** Interactive shell access directly into running containers via zero-allocation ASP.NET Core Native AOT WebSocket proxy (`ArrayPool<byte>`, 8 KB static buffer footprint).
  - Unfrozen bidirectional keyboard streaming with Win32 pipe deadlocks resolved, immediate stdin stream flushing (`FlushAsync`), dynamic UTF-8 handshake calculations, ANSI 256-color support (`TERM=xterm-256color`), and strict RBAC protection (`[RequireAdmin]`, 403 Forbidden).
  - Zero-allocation multiplexed demuxer (`DockerLogDemuxer.cs`) for Docker stdout/stderr streams.
- **⚡ Safe Dry-Run System Prune (`SystemPruneModal.tsx`):**
  - Audits reclaimable disk space first via Docker `GET /system/df` with itemized tables for Stopped Containers, Unused Images, Orphaned Volumes (safeguarded by default with data-loss warnings), and Build Cache before selective deletion (`POST /api/containers/prune/selective`).
- **🔔 Multi-Channel Alerting Engine & Flapping Protection:**
  - Tabbed notification configuration: **Discord**, **Telegram**, **Email (SMTP)**, **Slack Webhooks**, **Ntfy / Gotify**, and **Generic Webhooks**.
  - **Intelligent Flapping Suppression (`IFlappingDetector`):** Sliding-window transition tracking suppresses alert spam during intermittent flapping, dispatching single warning (Amber) and resolved (Green) notifications.
  - Interactive multi-recipient chip input (`EmailRecipientInput`) with regex validation and clipboard parsing.
- **📉 Time-Series Downsampling & Historical Rollups:**
  - Automatic downsampling of 15-second raw metrics (`system_metrics`) into hourly summary records (`system_metrics_hourly`).
  - Dual retention policy: 7 days retention for high-frequency raw telemetry, 365 days retention for hourly rollups.
  - High-performance unified queries powering `30d`, `90d`, and `1y` time-series views with zero chart gaps.
- **🏷️ Environment Tags & Category Grouping:**
  - Group and filter services and containers by environment tags (e.g. `Prod`, `Staging`, `Database`, `Internal`, `API`).
  - Modular `TagBadge` (deterministic pastel hash colors and semantic presets), `TagInput` (Enter/comma creation, chip pills, quick recommendations), and `TagFilterBar` (real-time counts, one-click multi-tag filtering).
  - Automated tag derivation from Docker container labels (`corvus.tags`, `environment`, `env`, `com.docker.compose.project`).
  - Persistent override retention: tags assigned to Docker services are safeguarded in SQLite `service_overrides` and never overwritten by rediscovery cycles.
- **⏱️ Extended Endpoint Uptime & SSL Tracking:**
  - **User-Controlled (Opt-in) Uptime & Live Connection Testing:** Containers discovered from Docker are not blindly polled; they reside cleanly in an unmonitored pool on the Uptime page. Users configure target endpoints, verify reachability via an instant "Test Connection" button (`POST /api/uptime/test-connection`), and explicitly opt in.
  - **Automatic Reverse Proxy Domain Detection:** Parses Traefik rules (`Host(...)`), Caddy labels, `VIRTUAL_HOST`, `LETSENCRYPT_HOST`, and container environment variables (`NEXT_PUBLIC_SITE_URL`, `SITE_URL`, `APP_URL`) to bind public domains instead of unreachable host loopbacks.
  - **Advanced Monitor Parameters (`AdvancedCheckOptions`):** Independent per-service check intervals (`check_interval`: 10s-300s), custom timeouts (`timeout_seconds`), failure tolerance (`max_retries` / `retry_interval`), ignore TLS errors (`ignore_tls`), accepted HTTP status codes (`accepted_status_codes`, e.g. `200-299, 401`), and HTTP method selection (GET/POST/HEAD).
  - **Customizable Service Endpoints & Check Types:** Standalone modular modal accessible from both Services and Uptime pages to configure target URLs, custom health endpoints (`/api/health`), TCP ports, or native Docker daemon health checks. Preserved across restarts via `service_overrides`.
  - **Native Docker Health Checks for Internal/Agent Containers:** Internal background services without exposed web ports (e.g. `internal-agent`, `cloudflared`, `local-dns`) are monitored via direct Docker daemon state (`checkType: 'docker'`), providing real green SLA bars and audit trails.
  - **HTTP/HTTPS & TCP Port Ping:** Socket-level connection test for non-HTTP services (databases, SSH, game servers).
  - **SSL Certificate Expiration:** Auto-tracks SSL remaining days and issuer; triggers alert if expiration is within 14 days.
- **💀 Dead Man's Snitch (Periodic Push Monitor):**
  - Monitor cron jobs and backup scripts (`borg`, `restic`, scripts).
  - Configurable expected interval (e.g. every 24h) and grace period; automatically alerts when overdue.
- **🌐 Public Status Page (Always Active & Strictly Opt-in):**
  - **Direct Access (`/status`):** Active and accessible out of the box for public services without requiring administrative toggle activation.
  - **Strictly Opt-in:** Discovered Docker containers and manual services are never auto-published; only services explicitly marked with both `is_public` and `is_uptime_enabled` appear on the public board.
  - **Interactive 30-Check Latency Bars:** Mini status bars representing the last 30 checks with hover tooltips displaying check latency (ms), timestamp, and pass/fail status.
  - **Collapsible Category Accordions:** Services organized by category with aggregate health status badges and collapse/expand controls.
  - **System Incidents & Scheduled Maintenance Banners:** Real-time operational incident and scheduled maintenance notices (`service_incidents`) managed via the administrative Incidents tab.
  - **Lightweight Yearly Rollup:** Backed by 365-day daily summaries (`uptime_daily_stats`), providing long-term SLA insights with minimal disk footprint.
- **🛡️ Hardened Authentication, Zero-Trust SSO & DoS Protection:**
  - **600k Iteration PBKDF2 (OWASP 2023) & Cryptographic Salting:** 16-byte cryptographic random salt with PBKDF2-HMAC-SHA256 password hashing; automatic transparent rehash migration for legacy and low-iteration accounts; 8-character minimum password policy.
  - **Brute-Force & CPU DoS Mitigation:** In-memory rate limiting blocks client IP/username after 5 failed attempts in 1 minute with a 1-minute temporary lockout (`HTTP 429`).
  - **Hardened Reverse Proxy Headers:** Spoofing prevention for SSO headers (`Tailscale`, `Cloudflare Access`, `Remote-User`, `X-Forwarded-User`) via opt-in `CORVUS_TRUST_PROXY_HEADERS`; they are accepted only when the directly connected proxy is loopback or listed in `CORVUS_TRUSTED_PROXIES`.
  - **Trusted Forwarding Proxies:** `X-Forwarded-For` / `X-Forwarded-Proto` are honored only from loopback and private networks (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `fc00::/7`), so a reverse proxy on the Docker network works out of the box while direct clients cannot spoof their IP to bypass rate limiting. Set `CORVUS_KNOWN_PROXIES` (comma-separated IPs/CIDRs, e.g. `CORVUS_KNOWN_PROXIES=172.18.0.0/16`) to replace the private-network default; loopback is always trusted.
  - **Strict CORS Policy:** Credentialed cross-origin requests restricted to explicitly defined `CORVUS_ALLOWED_ORIGINS` or local development.
  - **Modernized Auth Screen:** Reveal/hide password toggle, full password manager (`autoComplete`) support, and Docker `.env` initial login switch.
- **📱 Responsive Mobile & Tablet First Command Center:**
  - 2-column KPI strip (Services, Containers, CPU, RAM), full-width disk progress card, and side-by-side active container cards.
  - Slide-over drawer navigation, sticky mobile header, and dual-mode responsive tables/cards.
- **🔄 Automated Semantic Version & Update Checker:**
  - Dynamic SemVer comparison against GitHub Releases API (`GET /api/version`) with one-click update notice banner.
- **⚡ Performance & Optimization:**
  - SQLite WAL mode with `PRAGMA busy_timeout = 5000;`, `PRAGMA synchronous = NORMAL;`, `PRAGMA cache_size = -2000;`.
  - Container-level glibc arena constraints (`MALLOC_ARENA_MAX=2`) and zero-body streaming response reads to eliminate multi-threaded memory bloat.
  - Composite indexes on time-series telemetry tables (`004_performance_indexes.sql`).
  - Pages load on demand with `React.lazy` and Vite.

</details>

---

## Enabling management tools

### SSH

[Optional Linux host access](docs/host-access.md) provisions a separate SSH account, systemd and a dedicated file root. Disabled by default.

Admins can open SSH terminals for preconfigured hosts. Each target has a separate identity and host key. See the [SSH guide](docs/ssh.md).

### Linux

Admins can inspect processes, storage, cron and systemd timers on each system. Signalling processes and managing timers require explicit permission. [Setup](docs/system-tools.md).

### Docker

Docker inventory now supports image pulls, volume and network creation, network attachments and confirmed removal. Target and admin permissions are checked for each operation.

### SQLite

Create, verify and stage Hub SQLite snapshots for recovery from Backups. [Recovery guide](docs/backups.md).

### Automation

Schedule automations pinned to a specific host and container. Enable, run and review previous executions from the automation page. [Scheduling and restore behavior](docs/automations.md).

### Files

Manage files inside a dedicated opt-in root on the selected host. [Setup](docs/files.md).

### UI

Updated mobile navigation, theme controls, shared forms and admin links across the application.

---

## 🏗️ Architecture

```
Corvus Architecture:
┌────────────────────────────────────────────────────────┐
│               Corvus Web Dashboard                    │
│   (React 19 + TypeScript + Tailwind v4 + daisyUI 5)   │
│   [Routes: Dashboard, Services, Containers, Uptime,    │
│            Metrics, Settings, Public Status (/status)] │
└───────────────────────────┬────────────────────────────┘
                            │ REST API + SSE Stream (/api/stream/events)
┌───────────────────────────▼────────────────────────────┐
│               Corvus Core Engine                       │
│       ASP.NET Core Minimal API (.NET 10 Native AOT)     │
├───────────────────────────┬────────────────────────────┤
│  Docker REST API Client   │  SQLite + Dapper.AOT       │
│  (SocketsHttpHandler)     │  (DbUp Migrations 001-006) │
├───────────────────────────┴────────────────────────────┤
│  Core Services:                                        │
│  - DockerLogDemuxer (Zero-alloc multiplexed demuxer)   │
│  - NotificationService (Discord, Telegram, Ntfy, Web)  │
│  - EventBroadcaster (Channel<ServerEventDto> for SSE)  │
│  - AuthService (Zero-Trust SSO + Session Cookies)      │
├────────────────────────────────────────────────────────┤
│  Background Services:                                  │
│  - ContainerDiscoveryService (10s)                     │
│  - SystemMetricsCollector (15s)                        │
│  - UptimeCheckerService (TCP Ping, SSL, Snitch - 60s)  │
│  - RetentionCleanupService (24h)                       │
└────────────────────────────────────────────────────────┘
```

---

## 🏷️ Docker Container Labels

Enhance your containers with Corvus metadata labels in your compose files:

```yaml
labels:
  - "corvus.name=Nextcloud Hub"
  - "corvus.category=Cloud Storage"
  - "corvus.description=Personal file sync and share"
  - "corvus.url=https://cloud.example.com"
  - "corvus.healthcheck=https://cloud.example.com/status.php"
  - "corvus.icon=cloud"
  - "corvus.ignore=false"
```

---

## 📡 API Endpoints Overview

| Method & Path | Description |
|---|---|
| `GET /api/dashboard/summary` | Consolidated KPI overview |
| `GET /api/services` | Service catalogue with ordering and SSL info |
| `PUT /api/services/reorder` | Update visual service ordering |
| `GET /api/status-page` | Public unauthenticated system status summary (services, 30-check sparklines & incidents) |
| `GET /api/incidents` | List active and historical system incidents & maintenance notices |
| `POST /api/incidents` | Create a new system incident or maintenance notice |
| `PUT /api/incidents/{id}` | Update incident details, severity, or message |
| `POST /api/incidents/{id}/resolve` | Mark an incident as resolved |
| `DELETE /api/incidents/{id}` | Remove an incident record |
| `GET /api/uptime/{id}/daily-stats` | 365-day daily uptime rollup statistics |
| `GET /api/containers` | Docker containers list with state and ports |
| `GET /api/containers/{id}/stats` | Live container CPU%, RAM, Net I/O |
| `GET /api/containers/{id}/logs` | Snapshot container logs |
| `GET /api/containers/{id}/logs/stream` | Real-time SSE container log stream |
| `POST /api/containers/{id}/start` | Start container |
| `POST /api/containers/{id}/stop` | Stop container |
| `POST /api/containers/{id}/pause` | Pause container |
| `POST /api/containers/{id}/unpause` | Unpause container |
| `POST /api/containers/{id}/restart` | Restart container |
| `GET /api/push-monitors` | List Dead Man's Snitch periodic push monitors |
| `POST /api/push-monitors` | Create new Dead Man's Snitch monitor |
| `POST /api/push/{token}` | Push webhook ping for backups and cron jobs |
| `GET /api/backup/download` | Lock-free internal SQLite database snapshot download (`.db`) |
| `GET /api/settings/db-stats` | Real-time SQLite database & WAL disk size telemetry |
| `GET /api/settings` | Retrieve all system settings |
| `PUT /api/settings` | Update system configuration parameters |
| `GET /api/stream/events` | Server-Sent Events live status stream |
| `GET /api/auth/status` | Current session & Zero-Trust SSO detection |
| `GET /api/systems` | List registered fleet systems with live CPU, RAM, Disk metrics |
| `POST /api/systems` | Register a new edge node and issue agent token |
| `GET /api/systems/{id}/stream` | **SSE:** 100ms adaptive high-frequency telemetry stream |
| `GET /api/v1/agent/tunnel` | **WSS Tunnel:** Secure bidirectional Edge Agent connection |
| `GET /api/v1/systems/{id}/docker/inventory/{kind}` | Read-only image, volume or network listing for admins |
| `GET /api/containers/{id}/resources` | Read the target container's CPU, memory, swap and restart settings |
| `PATCH /api/containers/{id}/resources` | Apply specified resource settings to the target container |
| `WS /api/containers/{id}/terminal?systemId={target}&shell=auto` | Open an admin shell in the selected container |
| `GET /api/v1/systems/{id}/capabilities` | Check tools and actions available to the current role on the selected target |
| `GET /api/v1/compose/projects/inventory?systemId={id}` | Admins can list project names, container counts and project location status |
| `GET /api/v1/systems/{id}/systemd` | List services and their current states |
| `POST /api/v1/systems/{id}/systemd/{unitName}/action` | Control a service with a JSON body such as `{"action":"restart"}` |
| `GET /api/v1/systems/{id}/systemd/{unitName}/logs` | Read a snapshot of the last `lines` records (default 100) |
| `GET /api/v1/systems/{id}/systemd/{unitName}/logs/live` | Read a journal page and its continuation cursor |
| `GET /api/compose/{projectName}/file` | Read YAML, optional `.env` and `revision` |
| `PUT /api/compose/{projectName}/file` | Save with `expectedRevision` and return the new revision |
| `POST /api/compose/{projectName}/deploy` | Apply the saved revision supplied in `If-Match` |
| `GET /api/activity` | Structured audit trail and event timeline |

### Mobile navigation and Panel layout

On mobile, use the four shortcuts and **More** in the bottom bar. Check the active system before taking action. Choose **Panel** in the desktop header or under **More** on mobile. On desktop, use the left sidebar to navigate. You can return to the classic layout using the same control. Your browser remembers the choice. To sign out, use the logout icon in the desktop header or **More → Log Out** on mobile.

Panel shows the last hour of CPU and RAM history for the selected system. Tap the chart or focus it and use the arrow keys to inspect samples. Select a column heading to sort Docker containers or services. Expand a row to see its details.

### Access on the selected system

Use `local-host` for the Hub or a registered agent ID for a remote system. The dashboard reports access to Docker inventory, Compose, systemd and journals. Check the connection if the agent is offline. Update the agent if the response says `upgrade_required`. A status of `unavailable` means the check did not return a usable result. An online host can still lack individual tools.

In **Containers → Compose groups**, admins can inspect existing projects in place. Inventory requests require an explicit target. Responses omit file paths, YAML and environment variables. A recognized location does not guarantee write access. File access, project ownership and revisions are checked during editing. The agent leaves external projects read-only unless the operator explicitly adds them to its allowlist. In the monitoring profile the proxy blocks Docker writes. `CORVUS_DOCKER_READ_ONLY=true` limits Docker actions advertised by the Hub in the panel. This setting alone does not block API writes.

### Docker inventory, terminal and resources

Open Docker inventory on the Containers page. It requests only the selected list of `images`, `volumes` or `networks`. Images show the first tag or ID and size. Volumes and networks show their driver. This read-only API omits driver options, mount paths and Docker labels. Each type is limited to 1,024 entries and an 8 MiB Docker response.

To use remote terminals and resource management, enable Hub authentication, sign in as an admin and upgrade the agent. Supply the full 64-character container ID and an explicit target. Resource requests accept `X-System-Id` or `systemId`. For example, `{"cpuCores":0.5}` changes only the CPU limit. If the current combined memory and swap limit is zero or smaller than the requested RAM limit, set both together. For example, `{"memoryMb":64,"memorySwapMb":128}` allows 64 MiB of RAM and up to 64 MiB of additional swap. A current value of -1 means unlimited swap. Read the current settings before retrying an unconfirmed Docker update.

Remote terminals are disabled by default. Set `CORVUS_ALLOW_TERMINAL=true` only on trusted agents. Reverse proxies must preserve the original `Host` and forward `X-Forwarded-Proto` through a trusted proxy for HTTPS. The browser must connect from the same origin. Each agent connection allows one terminal, with a 64 KiB message limit and a 30-minute session limit. Changing the target or hiding the browser tab closes the remote connection. Exit the shell before disconnecting. Closing a connection does not guarantee every process inside the container exits.

### systemd and journal access

Use `local` for the Hub or the registered agent ID for a remote system. Include the full unit name, such as `nginx.service`. With authentication enabled, signed-in users can list services. Only admins can read logs, edit Compose projects or send `start`, `stop`, `restart`, `enable` and `disable` actions.

Request `/api/v1/systems/{id}/systemd/{unitName}/logs/live?lines=100` without a cursor. Pass the returned `cursor` as a URL-encoded query parameter on the next request. **Follow live** waits two seconds after each response and keeps repeated entries. HTTP 410 means the previous record could not be matched. Restart without a cursor. If an older agent returns 501, use the `/logs` snapshot and refresh manually.

### Remote Compose

Set the `X-System-Id` header or `systemId` query parameter to the agent ID or `local-host` on every request. Blank or conflicting targets return 400. Only the legacy file and deploy routes default to the local Hub when both are omitted. A failed remote request never redirects to the Hub. Both `/api/compose` and `/api/v1/compose` work.

By default, the Linux agent manages existing `stacks/<project>/compose.yaml` projects beside its executable and their optional `.env`. To edit an external project in place, explicitly allow it on the target agent. Add the following to the agent service only when you intend to grant full access to the project directory.

```yaml
environment:
  CORVUS_COMPOSE_PROJECTS: '[{"name":"lab","directory":"/srv/lab","files":["compose.yaml","override.yaml"]}]'
volumes:
  - /srv/lab:/srv/lab
```

An authenticated admin session is required. Permission covers reading and saving the first YAML file and the adjacent `.env` file, including creating `.env`, and applying all YAML files in order. Every file contributes to the revision. Docker labels must confirm the project name, working directory and ordered files for at least one container and every other member. Project names and directories must be unique in the allowlist. Invalid configuration disables file operations.

Use only trusted directories protected from changes by other users. Symlinks, multiple hard links, special files and alternate environment files are rejected. A working directory does not sandbox file references inside YAML or constrain Docker privileges. Treat admins who can apply Compose projects as trusted host operators. Use one writer per project. Setting the same variable on the local Hub restricts editing to listed projects. An unconfigured Hub preserves its existing local path resolution.

Use the revision from the selected node for `expectedRevision` and the new revision from the save response for `If-Match`. A 409 indicates a revision conflict or a project the agent could not verify. Check the target, project labels and files, then reload. A 501 means the agent lacks managed Compose support. Upgrade it before editing. An offline agent returns 503.

**Runtime requirements.** Default images do not guarantee the required CLI tools or host access. The selected host needs `systemctl` and system bus access for service management, plus `journalctl` and journal read permissions for logs. Applying Compose requires Docker access, the Docker CLI with the Compose plugin and writable project files.

---

## 🛠️ Development & Building from Source

### Prerequisites
- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Node.js 20+](https://nodejs.org/)

### Building the Project
1. **Frontend:**
   ```bash
   cd src/Corvus.Web
   npm install
   npm run build
   ```
2. **Backend:**
   ```bash
   cd ../Corvus.Api
   dotnet run
   ```

   On Windows with Docker Desktop in Linux container mode, set `$env:DOCKER_HOST = 'npipe:////./pipe/dockerDesktopLinuxEngine'` in PowerShell before running the backend or Docker-dependent tests.

3. **Running Automated Tests:**
   ```bash
   # Backend Tests
   dotnet test tests/Corvus.Api.Tests

   # Frontend Tests
   cd src/Corvus.Web && npm test
   ```

---

### Publishing from GitHub Actions

Store `DEPLOY_URL`, `DEPLOY_TOKEN`, `DEPLOY_PAYLOAD`, `CORVUS_READY_URL` and `CORVUS_READY_TOKEN` in GitHub Actions Secrets. The HTTPS readiness service must require a separate read-only bearer token and return the Hub’s `/api/ready` output as plain text. Before upgrading, save a consistent SQLite backup and the running image digests. The deployment service pulls the Hub by `latest`, so this tag changes before the live check. The agent tag changes only after the Hub returns the expected build ID.

Before handing off to the deployment script, the workflow can restore Hub `latest` if it still points to this run’s digest. After handoff, a timeout, rejection or agent failure leaves Hub `latest` untouched because SQLite may already have migrated. A partial agent tag update is reverted only if it still matches this run. The workflow never downgrades SQLite.

Before retrying, compare the previous digests in the Actions step summary with the running Hub, check deployment status, `/api/ready` and the SQLite schema. If rollback is necessary, stop writes, preserve the current database and restore a verified, compatible backup before starting the previous Hub.

## 💡 Inspirations & Credits

Corvus is inspired by the architectural philosophies of pioneering open-source homelab, container management, and observability tools, re-imagined from the ground up as a single, ultra-lightweight .NET 10 Native AOT command center:
- [Uptime Kuma](https://github.com/louislam/uptime-kuma) — Health monitoring philosophy and status page concepts
- [Beszel](https://github.com/henrygd/beszel) — Compact telemetry and system resource metrics approach
- [Portainer](https://github.com/portainer/portainer) — Container lifecycle management vision
- [Coolify](https://github.com/coollabsio/coolify) — Self-hosted deployment and developer experience philosophy
- [Watchtower](https://github.com/containrrr/watchtower) — Automated container update and image polling concepts
- [Checkmate](https://github.com/bluewave-labs/checkmate) — Incident tracking and modern observability aesthetics

---

## 📄 License

This project is licensed under the [MIT License](LICENSE).
