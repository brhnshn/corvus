<p align="center">
  <img src=".github/assets/banner.jpg" alt="Corvus Banner" width="100%" />
</p>

<h1 align="center">Corvus</h1>

<p align="center">
  <strong>One container. Under 30 MB RAM. Docker, uptime, SSL and a public status page.</strong>
</p>

<p align="center">
  A self-hosted cockpit for homelabs and VPS fleets, built with .NET 9 Native AOT.
</p>

<p align="center">
  <a href="https://demo.usecorvus.me"><img src="https://img.shields.io/badge/Live_Demo-demo.usecorvus.me-10b981?logo=googlechrome&logoColor=white" alt="Live Demo" /></a>
  <a href="https://usecorvus.me"><img src="https://img.shields.io/badge/Website-usecorvus.me-blue?logo=googlechrome" alt="Website" /></a>
  <img src="https://img.shields.io/badge/.NET-9.0_Native_AOT-512BD4?logo=dotnet" alt=".NET 9" />
  <img src="https://img.shields.io/badge/RAM_Usage-%3C30_MB-success" alt="RAM <30MB" />
  <img src="https://img.shields.io/badge/Container-ghcr.io%2Fbrhnshn%2Fcorvus-24292e?logo=github" alt="GHCR Image" />
  <img src="https://img.shields.io/badge/Database-SQLite_+_PostgreSQL_+_Dapper.AOT-003B57?logo=sqlite" alt="Database" />
  <img src="https://img.shields.io/badge/Tests-561_Passing-brightgreen" alt="Tests" />
  <a href="https://github.com/brhnshn/Corvus/actions/workflows/codeql.yml"><img src="https://github.com/brhnshn/Corvus/actions/workflows/codeql.yml/badge.svg" alt="CodeQL" /></a>
  <a href="https://coderabbit.ai"><img src="https://img.shields.io/badge/CodeRabbit-Reviewed-ff5722?logo=coderabbit" alt="CodeRabbit" /></a>
  <img src="https://img.shields.io/badge/i18n-English_%7C_T%C3%BCrk%C3%A7e-blue" alt="i18n" />
  <img src="https://img.shields.io/badge/License-MIT-blue" alt="License" />
</p>

<p align="center">
  <a href="README.md"><img src="https://img.shields.io/badge/Language-English-blue?style=for-the-badge" alt="English" /></a>
  <a href="README.tr.md"><img src="https://img.shields.io/badge/Dil-Türkçe-red?style=for-the-badge" alt="Türkçe" /></a>
</p>

<p align="center">
  <a href="https://demo.usecorvus.me"><img src=".github/assets/corvus-demo.gif" alt="Corvus: dashboard, containers, uptime and public status page" width="100%" /></a>
</p>

<p align="center">
  <strong><a href="https://demo.usecorvus.me">▶ Try the live demo</a></strong> · no install, no sign-up
</p>

---

## 🌟 Overview

Most homelabs end up running a container manager, an uptime monitor and a status page side by side. **Corvus does all of it in one container**, with an embedded SQLite database and no external services.

| 🐳 Docker | 📈 Uptime & SSL | 🌐 Status Page | 🛰️ Multi-Node |
|:---|:---|:---|:---|
| Start, stop, logs, web terminal, Compose editor and 1-click deployments with rollback | HTTP/TCP/ping checks, SSL expiry, alerts to Discord, Telegram, Slack, email, ntfy and webhooks | Public, unauthenticated status page with incidents and maintenance notes | Outbound-only edge agent (<10 MB RAM) brings remote VPS nodes into the same panel |

**How light is it?** In production, next to 17 other containers, `docker stats` reports **~26 MB** for Corvus. That comes from Native AOT compilation (no JIT, no runtime VM), a ~45 MB image and aggressive GC/`malloc_trim` tuning, [explained below](#-the-native-aot-engineering-advantage).

---

## ⚡ 10-Second Quick Start

Get Corvus up and running on your Docker host with a single command:

### Option A: Single Docker Command (Corvus Hub)
```bash
docker run -d \
  --name corvus \
  --restart unless-stopped \
  -p 8090:8090 \
  -v /var/run/docker.sock:/var/run/docker.sock:ro \
  -v corvus-data:/data \
  ghcr.io/brhnshn/corvus:latest
```

### Option B: Docker Compose (`compose.yaml`)
```yaml
services:
  corvus:
    image: ghcr.io/brhnshn/corvus:latest
    container_name: corvus
    restart: unless-stopped
    ports:
      - "8090:8090"
    environment:
      - CORVUS_PORT=8090
      - CORVUS_DATA_DIR=/data
      - DOCKER_SOCKET=/var/run/docker.sock
      - CORVUS_AUTH_ENABLED=true
      - CORVUS_AUTH_USER=admin
      - CORVUS_AUTH_PASS=corvus123
    volumes:
      - /var/run/docker.sock:/var/run/docker.sock:ro
      - corvus-data:/data

volumes:
  corvus-data:
```

```bash
docker compose up -d
```

**Optional: socket proxy (`tecnativa/docker-socket-proxy`).** Mounting `docker.sock` read-write is effectively root access to the host. Instead, Corvus can reach Docker over plain TCP (`DOCKER_HOST=tcp://socket-proxy:2375`, which takes precedence over `DOCKER_SOCKET`; TLS-enabled TCP is not supported). A commented example is included in [`docker-compose.yml`](docker-compose.yml). `unix://` prefixes are also accepted.

### Option C: Corvus Edge Agent (For Remote / Monitored Nodes)
Deploy the ultra-lightweight (<10 MB RAM) edge agent to monitor additional VPS nodes without opening inbound ports:
```bash
docker run -d \
  --name corvus-agent \
  --restart unless-stopped \
  -v /var/run/docker.sock:/var/run/docker.sock:ro \
  -v /proc:/host/proc:ro \
  -v /sys:/host/sys:ro \
  -e CORVUS_HUB_URL=wss://corvus.yourdomain.com \
  -e CORVUS_SYSTEM_TOKEN=crv_live_... \
  ghcr.io/brhnshn/corvus-agent:latest
```

Open your browser at **`http://localhost:8090`** (or public status page at **`http://localhost:8090/status`**).

---

## 🎯 Architectural Scope & Philosophy

| Architectural Aspect | Corvus Design Approach | Traditional Heavy Stacks |
|:---|:---|:---|
| **Container Footprint** | **Single All-in-One Container** (~45 MB image) | Multi-container setups (App + Database + Cache) |
| **Idle Memory (RAM)** | **<30 MB RAM** for all features combined (Workstation GC + `malloc_trim`) | One process per tool, each with its own memory budget |
| **Database Dependency**| **Zero External DB** (Embedded SQLite WAL, single `.db` file) | Some tools require a dedicated PostgreSQL or MongoDB |
| **Docker Integration** | **Socket (`:ro` for monitoring only) or least-privilege [socket proxy](#option-b-docker-compose-composeyaml)** | Direct root-equivalent socket access |
| **Combined Scope** | **Container Lifecycle + Extended Uptime & SSL + Public Status Page** | Fragmented across 2-3 separate tools |
| **Backup / Portability**| **Single-file copy or `VACUUM INTO` snapshot download** | Database dumps (`pg_dump`, `mongodump`, volume exports) |

---

## 🔬 The Native AOT Engineering Advantage

Corvus is built from the ground up to challenge the misconception that modern enterprise frameworks require heavy containers:

1. **Zero CLR Virtual Machine Overhead:** Compiled ahead-of-time (`PublishAot=true`) directly to an optimized Linux x64/ARM64 ELF executable. There is no JIT compilation, dynamic IL generation, or heavy runtime metadata bundled in the image.
2. **Minimal Base Image:** Operates on top of `mcr.microsoft.com/dotnet/runtime-deps:9.0` (chiseled minimal glibc), keeping the base OS layer at only ~13 MB.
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
  - **Fail-Fast Pre-Pull Validation (100% Uptime Guarantee):** Pulls and verifies new image layers before stopping or modifying the active container; aborts instantly without downtime if registry returns 401/404 or times out.
  - **Deterministic Nano-Rollback:** Renames running containers to unique temporary backups (`${name}_corvus_backup_${timestamp}_${guid}`) and executes ordered zero-downtime rollback if startup or healthchecks fail.
  - **Dual-Path Buffering Architecture:** Real-time Docker pull layer progress streams straight from RAM to SSE subscribers (<1ms latency) via `IEventBroadcaster`, while batching writes to SQLite WAL to eliminate database locks (`SQLITE_BUSY`).
  - **Synchronous CI/CD Pipeline Gate (`&wait=true`):** `POST /api/hooks/deploy/{token}?wait=true` keeps the HTTP connection open and returns HTTP 200 on success or HTTP 500 on failure, enabling GitHub Actions workflows to fail immediately on bad deployments without external tooling.
  - **Modular ANSI Terminal & Resilient F5 Reconnection:** High-contrast dark terminal log viewer with regex search and clipboard copy, maintaining active deployment state in `localStorage` across page refreshes.
  - **Zero-Friction CI/CD Webhook Wizard:** 1-click modal generating secure deploy tokens and ready-to-use GitHub Actions workflow YAML files.

- **🌐 Multi-Node Systems Cockpit & Edge Agent (`/systems`):**
  - **Zero-Inbound Port Architecture:** Edge servers connect outbound to Corvus Hub over encrypted TLS WebSocket (`/agent/connect`), requiring zero open ports or firewall changes on monitored nodes.
  - **Ultra-Lightweight Edge Agent (`src/Corvus.Agent`):** Standalone .NET 9 Native AOT executable consuming <10 MB RAM, collecting CPU, RAM, Disk, and Network telemetries directly via Linux `/proc` filesystem.
  - **Zero-Alloc In-Memory Ring Buffer:** Stores rolling 60 telemetry points (3 minutes) in RAM using a 128-byte unmanaged struct (~7.2 KB RAM per node; ~360 KB for 50 systems) with 60s batched disk flushes.
  - **100ms Adaptive Systems SSE Stream (`/api/systems/{id}/stream`):** Delivers ultra-responsive real-time metric streams straight to the dashboard with zero polling overhead.
  - **Remote Docker Orchestration via Tunnel:** Manage remote containers (`start`, `stop`, `restart`, `logs`) across disparate VPS nodes directly through the Corvus UI cockpit.
  - **1-Click Host Registration:** Instant Docker run command generated with cryptographically secure node tokens (`crv_live_...`).
- **⚙️ Linux Systemd Service Management & Live Journalctl:**
  - Whitelist-filtered, regex-guarded Linux systemd unit inspection (`/api/systemd/services`).
  - Unit lifecycle control: Start, stop, restart, enable on boot, and disable on boot with administrative safeguards.
  - Live execution log streaming via `journalctl -u {service} -n 100`.
- **📝 Visual Docker Compose & .env Stack Editor:**
  - In-browser code editor with automatic TAB key indentation detection, dirty state warnings, and automated `.bak` backups before saves.
  - Live streamed deployment and one-click container re-creation with automatic fallback rollback on failure.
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
- **🎨 ObsidianUI Design System & Motion Physics Engine:**
  - **Greyish Cloud White Theme:** High-contrast neutral palette (`#F5F6F8`) with zero distracting gradients.
  - **Threshold-Driven Color Semantics:** Strict operational threshold colors across charts and progress bars (<70% green `#34d399`, 70-89% amber `#fbbf24`, >=90% rose `#f87171`).
  - **Spring Micro-Animations:** 180ms - 220ms deceleration physics (`cubic-bezier(0.16, 1, 0.3, 1)`) with native `prefers-reduced-motion` compliance.
  - **Modular UI Component Library (`src/components/ui/`):** Enterprise-grade, type-safe components adhering to the zero-monolith clean architecture rule: `Button`, `Modal`, `Pill`, `ProgressBar`, `StatTile`, `SearchInput`, `FilterChip`, `TagChip`, `Segment`, `Sheet`, `Toast`, `EmptyState`, `SslBadge`, `HistoryBars`.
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
  - **Historical Telemetry Time-Series Charts (`ContainerHistoricalCharts.tsx`):** Responsive Recharts Area charts rendering real-time CPU % load and memory usage trends with dynamic color degradation, custom tooltips, and memory limit context.
  - **Case-Insensitive Normalized Data Accessor (`inspectHelpers.ts`):** Bridges Docker daemon PascalCase properties with client-side camelCase structures, ensuring complete and error-free display of Environment Variables (`Env`), Exposed Port Bindings, Connected Docker Networks, and Storage Volume Mounts.
  - **Zero-Downtime Live Resource Tuning (`POST /api/containers/{id}/update`):** Dynamically adjust CPU cores (`NanoCpus`), RAM limits (`Memory`), and Restart Policies without stopping or restarting the container.
  - **Integrated Live Logs & Interactive xterm Terminal:** Full-screen xterm.js interactive shell (`TerminalTab.tsx`) and keyword-filtered, auto-scrolling SSE log viewer (`LogsTab.tsx`).
- **⚡ Fluid Row-Click Navigation & Quick Actions Toolbar (`ContainerQuickActions.tsx`):**
  - **Whole-Row Direct Click Navigation (`ContainerRow.tsx`):** Replaced 3-dots menu friction with full-row clickability featuring subtle micro-interaction transitions (`hover:bg-white/[0.08] active:scale-[0.998] transition-all`), navigating straight into `/containers/:id`.
  - **In-Row Quick Actions Toolbar:** 1-click icon buttons directly on table rows for instant navigation into Live Logs (`FileText`), Container Overview (`Info`), Telemetry & Resource Limits (`Activity`), and Web Terminal (`Terminal`).
  - **Clickable Published Ports:** External published ports (`host:port ↗`) behave as direct anchor links opening in a new browser tab with event bubbling isolation.
- **📦 OCI Registry Image Sentinel & Digest Tracking:**
  - **Zero-Bandwidth Manifest Inspection (`OciRegistryClient.cs`):** Performs zero-byte HEAD requests to `/v2/{repo}/manifests/{tag}` against Docker Hub, GitHub Container Registry (GHCR), and Quay to detect upstream image releases without downloading heavy layers.
  - **One-Click Safe Recreate (`POST /api/containers/{id}/recreate`):** Amber "Update Available" indicator badge across container lists and 1-click recreate modal (`ImageUpdateModal.tsx`) pulling the latest image and seamlessly re-spawning the container with identical configuration.
- **📝 Docker Compose YAML Inspector & Safe In-Place Editor:**
  - **Path-Traversal Protected YAML Service (`ComposeFileService.cs`, `ComposeEndpoints.cs`):** Resolves Compose files via container labels, strictly blocks directory traversal (`..`), and automatically takes timestamped `.bak` backups before writing to disk.
  - **Modular In-Browser Editor (`ComposeConfigModal.tsx`):** Monospace YAML editor with line counts, file size indicators, and "Save & Restart Stack" capabilities.
  - **Docker Compose Stack Bulk Actions (`ComposeStackGroup.tsx`):** Bulk Restart Stack, Start Stack, and Stop Stack actions directly on Compose project headers.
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
  - Route code-splitting via `React.lazy` and Vite `manualChunks` (initial bundle <200 KB).

</details>

---

## 🏗️ Architecture

```
Corvus Architecture:
┌────────────────────────────────────────────────────────┐
│               Corvus Web Dashboard                    │
│   (React 19 + TypeScript + Tailwind v4 + Recharts)    │
│   [Routes: Dashboard, Services, Containers, Uptime,    │
│            Metrics, Settings, Public Status (/status)] │
└───────────────────────────┬────────────────────────────┘
                            │ REST API + SSE Stream (/api/stream/events)
┌───────────────────────────▼────────────────────────────┐
│               Corvus Core Engine                       │
│       ASP.NET Core Minimal API (.NET 9 Native AOT)     │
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
| `GET /agent/connect` | **WSS Tunnel:** Secure bidirectional Edge Agent connection |
| `GET /api/systemd/services` | List whitelist-filtered Linux systemd services |
| `POST /api/systemd/services/{name}/restart` | Restart systemd unit |
| `GET /api/systemd/services/{name}/logs` | Stream live systemd journalctl execution logs |
| `GET /api/activity` | Structured audit trail and event timeline |

---

## 🛠️ Development & Building from Source

### Prerequisites
- [.NET 9.0 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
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
3. **Running Automated Tests (561 Total):**
   ```bash
   # Backend Tests (475 passing xUnit tests)
   dotnet test tests/Corvus.Api.Tests

   # Frontend Tests (86 passing Vitest tests)
   cd src/Corvus.Web && npm test
   ```

---

## 💡 Inspirations & Credits

Corvus is inspired by the architectural philosophies of pioneering open-source homelab, container management, and observability tools, re-imagined from the ground up as a single, ultra-lightweight .NET 9 Native AOT command center:
- [Uptime Kuma](https://github.com/louislam/uptime-kuma) — Health monitoring philosophy and status page concepts
- [Beszel](https://github.com/henrygd/beszel) — Compact telemetry and system resource metrics approach
- [Portainer](https://github.com/portainer/portainer) — Container lifecycle management vision
- [Coolify](https://github.com/coollabsio/coolify) — Self-hosted deployment and developer experience philosophy
- [Watchtower](https://github.com/containrrr/watchtower) — Automated container update and image polling concepts
- [Checkmate](https://github.com/bluewave-labs/checkmate) — Incident tracking and modern observability aesthetics

---

## 📄 License

This project is licensed under the [MIT License](LICENSE).

