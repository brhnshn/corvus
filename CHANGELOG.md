# Changelog

All notable changes to this project will be documented in this file.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [2.0.0]

- Deployment checks now use GitHub Actions secrets and a dedicated read-only readiness token.

- Local process termination requires systemd permission. Session cookies use the trusted request scheme. Releases require the current main revision.

- Added the animated setup flow, MCP presets and illustrated installation guides. Legacy Compose routes honor local permissions. Remote resource updates remain independent of local Docker permissions.

### Upgrade notes

- For a new 2.0 Hub, run `docker compose exec corvus ./Corvus.Api --setup-code` on the server. Enter the single-use code within ten minutes, review checks, choose local permissions and optionally connect MCP. Management permissions and MCP start off. Installations with existing users skip this flow. Environment-only administrator credentials are no longer accepted.
- Compose defaults to loopback. Review `CORVUS_BIND_ADDRESS` and proxy routing. Native systemd and journal access require `CORVUS_SYSTEMD_ENABLED=true` on each participating machine.

### Changed
- Added opt-in Linux host setup for the Docker Hub service and local access checks in MCP settings.
- Short screens now scroll the sidebar without shrinking navigation rows. Dashboard cards have more space and container filters wrap on desktop.
- The Kuzgun dark theme now covers the dashboard, tools, settings, sign-in and public status pages. CPU and RAM previews share the existing one-hour history request. Both dashboard views remain available.

### Added
- Manage assistant access under Settings with searchable permissions, target restrictions, key rotation and ready-to-copy Codex and Claude Code configuration.
- [MCP connections](docs/mcp.md) expose panel operations through the Hub with client-specific targets, approvals, audit history, expiring credentials and optional full access. Read RAM without opening a terminal. Scope container actions by ID and revoke active connections from Settings.
- Paged large Docker lists and bound SQLite inventory queries through a single JSON parameter. Restored schedules require explicit reactivation.
- Updated mobile navigation, theme controls, shared forms and admin links across the application.
- Manage files inside a dedicated opt-in root on the selected host. [Setup](docs/files.md).
- Schedule automations pinned to a specific host and container. Enable, run and review previous executions from the automation page.
- Create, verify and stage Hub SQLite snapshots for recovery from Backups. [Recovery guide](docs/backups.md).
- Docker inventory now supports image pulls, volume and network creation, network attachments and confirmed removal. Target and admin permissions are checked for each operation.
- Admins can inspect processes, storage, cron and systemd timers on each system. Signalling processes and managing timers require explicit permission. [Setup](docs/system-tools.md).
- Admins can open SSH terminals for preconfigured hosts. Each target has a separate identity and host key. See the [SSH guide](docs/ssh.md).
- The mobile dock shows four shortcuts, More and the active system. The Panel layout uses the left sidebar on desktop. Switch between Panel and classic in the desktop header or the mobile More menu. Your browser remembers the choice.
- Admins can edit explicitly allowed external Compose projects in place. File order, environment files and revisions are checked.
- Admins can manage remote container resources and open terminals on agents that opt in. Read-only image, volume and network lists load on demand.
- The dashboard reports Docker, Compose, systemd and journal access on the selected Hub or agent. Available actions reflect user roles, the read-only monitoring profile, outdated agents and connectivity.
- Admins can list existing Compose projects in place and see why the agent cannot manage a project. Read-only inventory omits file paths and contents.
- Admins can follow local and remote systemd journals. The viewer polls by cursor, preserves repeated entries and stops when closed. The snapshot API remains available on older agents that support it.
- Admins can edit and apply an existing remote `stacks/<project>/compose.yaml` and its optional `.env` when the Docker labels match the agent-managed directory and single file. Save and apply require revisions from the selected node. Upgrade older agents to enable remote editing.

### Performance
- Long container lists render the first 100 rows. List polling pauses in hidden tabs and bursts of container events are combined.

### Fixed
- Compose and the API use the same explicit Docker endpoint on Windows. Empty endpoint values are rejected.
- Upgrades of existing databases stop if a verified SQLite snapshot cannot be saved before migration 021.
- Agent promotion now waits for the expected Hub build. Deployment failures after handoff no longer trigger an automatic Hub downgrade.
- The Hub rejects Compose projects that declare a different environment file before opening the default `.env`. Remote replies must match the system and connection that received the request.
- Protect container identity, mounts and backups during replacement. Reject incomplete image pulls, stale Compose revisions and unsupported remote operations.
- Preserve monitoring history across transient inventory failures and correct metric windows, session persistence and live updates.
- On startup, the Hub checks container identity, image, mounts and health before accepting an interrupted replacement. It restores the previous state when safe, preserves backups and flags ambiguous cases for review. If Docker is unavailable, it retries in the background and keeps the affected target locked.

### Changed
- Move Hub, agent and tests to .NET 10. Verify readiness and the deployed build before completing a release. Exclude debug symbols from runtime images.
- The Compose API now requires revision checks. Configure CORVUS_READY_URL before publishing.
- Hub and agent Native AOT builds limit parallelism. For smaller local builders, the Hub accepts `--build-arg CORVUS_COMPACT_BUILD=true` to skip analyzers and debug symbols. Standard CI builds keep both.
- Before promotion, the release workflow verifies each image targets the correct executable and matches the GNU build ID of each Hub and agent binary to its own `.dbg` file.
- Before upgrading, save a consistent SQLite backup and both previous image digests. To return to 1.6.26, restore the matching database in a separate directory. The old metric writer can fail on the new schema.

## [1.6.26] - 2026-12-14 — Trivy Gate, Patched Base Images & Container Healthchecks

### Security
- **Patched Debian Base Packages in Docker Images**: Both images (`Dockerfile`, `Dockerfile.agent`) now run `apt-get upgrade` on top of `mcr.microsoft.com/dotnet/runtime-deps:9.0`, picking up Debian 12 security fixes released after the base image was published. This removes the fixable HIGH findings Trivy reported in the hub image: `glibc` (`libc6`, `libc-bin`, CVE-2026-136270), `util-linux` (`libblkid1`, `libmount1`, `libsmartcols1`, `libuuid1`, `mount`, `bsdutils`, CVE-2026-53613), `pam` (`libpam*`, CVE-2025-6020), `zlib1g` (CVE-2026-85091) and `libzstd1` (CVE-2026-124851), plus the related MEDIUM/LOW ones. The image stays Native AOT on `runtime-deps`; no packages are added.
- **Root User Documented, Not Changed**: Trivy `DS-0002` (container runs as root) is accepted for both images in a path-scoped `.trivyignore.yaml` with the reason: the hub and the agent bind-mount the host Docker socket (`root:docker 0660`, host-specific GID) and existing `/data` volumes are root-owned, so a fixed non-root user would break Docker access and SQLite for current deployments. `no-new-privileges` and the optional socket proxy remain the recommended mitigations.

### Added
- **Container `HEALTHCHECK`**: The hub image checks itself with `./Corvus.Api --healthcheck`, a shell-free self-probe of the anonymous `GET /api/auth/status` endpoint (which also touches the database) on `127.0.0.1:$CORVUS_PORT`; non-2xx, timeout (4 s) or connection errors mark the container unhealthy. The agent image uses `./Corvus.Agent --healthcheck`, which reports healthy while telemetry reaches the hub: the agent refreshes a heartbeat file in the temp directory after a successful send (at most every 10 s), and the check fails if it is older than 90 s. `docker ps` now shows `healthy`/`unhealthy` for both containers.

### Fixed
- **Trivy Workflow Always Failing**: `trivy-action` drops the `severity` filter when the output format is SARIF, so `exit-code: 1` failed the job on every LOW/MEDIUM finding too. Each job now uploads a full-severity SARIF report without failing, then runs a separate table-format gate that fails only on fixable CRITICAL/HIGH findings. Both use `.trivyignore.yaml`.

### Tests
- Added `ContainerHealthcheckTests` for the hub probe (success, error status, unreachable server, invalid port, loopback URL) and the agent heartbeat (missing, fresh, stale). Total: 487 backend tests.

## [1.6.25] - 2026-12-14 — Forwarded Header Trust, Reserved Username & Uptime Isolation

### Security
- **Reserved `anonymous` Username**: With authentication enabled, an account named `anonymous` was granted the `admin` role regardless of its stored role. `anonymous` is now reserved: registration and admin user creation reject it (any case, surrounding whitespace ignored), and the role shortcut applies only when authentication is disabled. Existing accounts with that name get their stored role.
- **Forwarded Headers Only From Trusted Proxies**: `X-Forwarded-For` and `X-Forwarded-Proto` were honored from any peer, so a directly connected client could spoof its IP to rotate login, registration and deploy-webhook rate-limit keys. They are now applied only from loopback and private networks (`10.0.0.0/8`, `172.16.0.0/12`, `192.168.0.0/16`, `fc00::/7`), so reverse proxies on the Docker network (Caddy, Nginx, Traefik) keep working unchanged. **New optional variable `CORVUS_KNOWN_PROXIES`** (comma-separated IPs and/or CIDRs) replaces the private-network default; loopback is always trusted. Invalid entries are logged at startup and ignored, and the trusted lists are never left empty, so a typo cannot fall back to trusting every peer. Set it if your reverse proxy reaches Corvus from a public address, or if every client shows up as the Docker gateway address (rootless Docker, Docker Desktop); otherwise client IPs in rate limiting and audit logs show the proxy's address.
- **SSO Header Trust Uses the Direct Peer (behavior change)**: With `CORVUS_TRUST_PROXY_HEADERS=true`, the SSO identity headers (`Remote-User`, `Tailscale-User-Login`, `Cf-Access-Authenticated-User-Email`, `X-Forwarded-User`) are now accepted only when the directly connected peer, meaning the proxy itself, is loopback or listed in `CORVUS_TRUSTED_PROXIES`. The `X-Forwarded-For` address is no longer used for this decision, which closes a spoof where a forged loopback forwarded address was enough. If you listed end-user IPs in `CORVUS_TRUSTED_PROXIES`, list the proxy's IP instead.

### Fixed
- **One Bad Uptime Config Aborting the Whole Round**: A single HTTP monitor with an invalid method or unparseable URL threw before the check's `try`, and because results are saved only after the parallel batch finishes, no service got a result that round. Request construction is now guarded, so the service is reported `down` with a configuration error; each service is also isolated inside the batch, and the others are still recorded. `POST`/`PUT /api/services` now return `400` for an invalid HTTP method or an unparseable HTTP check URL when uptime is enabled.
- **Compose Deploy Pipe Deadlock**: `POST /api/compose/{project}/deploy` and the agent's `compose.up` read stdout to the end before stderr, so large `docker compose` output on stderr could hang the deploy forever. Both streams are now read concurrently, and a deploy running longer than 10 minutes is killed (with its process tree) and reported as failed.
- **Fragmented Agent Messages Dropping the Tunnel**: The edge agent decoded each WebSocket frame on its own and ignored `EndOfMessage`, so any hub message above 64 KB failed to parse and made the agent reconnect. Messages are now reassembled up to the same 1 MiB limit as the hub, and an agent response over 1 MiB (for example a very large log tail) is replaced with an error response instead of getting the node's tunnel closed.
- **Node Status Flipping to `degraded` on Reconnect**: When an agent reconnected, the closing old tunnel still wrote `degraded` after the new one had registered as `online`. The status is now written only if no replacement tunnel is connected.
- **False Dead Man's Snitch Alerts**: Push monitors were judged against a push-monitor cache refreshed every 25 s, so a ping that arrived, or a monitor deleted, shortly before the deadline could still trigger a `down` alert. An overdue monitor is now re-read from the database before acting; deleted monitors are skipped.

### Performance
- **Login Rate Limiter Sweep**: The stale-entry sweep of the rate limiter ran on every failed login once it held more than 200 keys, so varying the username made each failure O(n). It now runs at most once every 30 s.

### Tests
- Added `ForwardedHeadersTrustTests`, `UptimeCheckIsolationTests`, `UptimeBatchIsolationTests`, `ProcessOutputReaderTests`, `AgentTunnelMessageReaderTests`, `AgentTunnelStatusTests` and `PushMonitorStaleCacheTests`, plus reserved-username cases in `AuthServiceTests`. Total: 475 backend tests.

## [1.6.24] - 2026-11-28 — Trivy CI & Security Hardening

### Security
- **Trivy CI Security Scanning**: Added `.github/workflows/trivy.yml` for filesystem (`vuln,secret,misconfig`) and local Docker image vulnerability scanning (CRITICAL/HIGH) with SARIF upload, pinned to `aquasecurity/trivy-action@ed142fd0673e97e23eac54620cfb913e5ce36c25` (v0.36.0) and Trivy `v0.76.2`.
- **Activity Log LIKE Wildcard Escaping**: Escaped `%`, `_`, and `\` characters in `ActivityLogRepository.GetPagedAsync` search queries using `ESCAPE '\'` to prevent SQL `LIKE` wildcard injection.
- **Uptime Test-Connection URL Scheme Enforcement**: Enforced `http://`/`https://` scheme validation before `SsrfGuard` evaluation in `POST /api/uptime/test-connection`.
- **Agent Tunnel Timeout & Frame Guard**: Added bounded send timeouts to `SystemTunnelManager` (`SendDockerRequestAsync` and `SendRawBinaryAsync`) to prevent `SendLock` deadlocks on stalled sockets, added a 90-second receive idle timeout, 1 MB fragmented frame limit, and scoped `IServiceScopeFactory` resolution in `AgentTunnelEndpoints`.

### Tests
- Added `GetPagedAsync_EscapesLikeWildcards_InSearch` in `ActivityLogRepositoryTests` and `TunnelAndSecurityTests` (3 tests). Total: 421 backend tests.

## [1.6.23] - 2026-11-23 — Uptime Settings Survive Container Recreates

### Fixed
- **Uptime Settings Lost on Container Recreate**: User settings in `service_overrides` are keyed by container ID and `docker_<first 12>` service ID, so a Watchtower update or `docker compose up` that recreated a container left its uptime toggle, public URL and check options orphaned; the new container silently fell back to "uptime off". Discovery now rebinds an orphaned override to the new container with the same name (also when the old name was compose's transient `<old id>_<name>`), and overrides remember the Docker container name (migration `020`) so renamed services follow too. Overrides that belong to another node's container are never taken.
- **Discovery Overwriting Uptime Status**: The Docker upsert decided status ownership from `services.is_uptime_enabled` only, while the effective flag lives in `service_overrides`. For services enabled through an override, every discovery sync reset the checker's `down`/`degraded` back to the Docker state (`healthy`). The upsert now uses the effective flag.
- **Discovery Sync Every 10 s**: Docker returns a container's port list in random order. Mapping picked the first published port, so the default URL and the discovery fingerprint changed almost every cycle and the whole batch was rewritten to SQLite every 10–20 s. The lowest published port is now chosen.
- **Uptime Checks Stuck After `down`**: The checker skipped Docker services whose stored status was `down`, which it also writes itself; once a check marked a service down it was never checked again. The skip now uses the container's actual Docker state and falls back to the stored status only when Docker is unreachable or the container is on another node.
- **Uptime History Lost on Container Recreate**: Removing the old service row cascaded its `uptime_checks` away, and its daily stats stayed under the old ID. When an override is rebound to the recreated container, its checks and daily stats now move to the new service ID too, which also restores daily stats left behind by earlier recreates.
- **Stale Transient Container Names**: A service first discovered under compose's transient name (`e52e83aff78a_portfolio_web`) kept it forever; the Docker name is now refreshed on every sync. A user-set name for a Docker service stays in its override.
- **Response Time Included Retry Wait**: HTTP and TCP checks timed the whole check, retries and the retry interval included, so a failed 5 s check was stored as ~40 s and a recovered service showed ~30 s for a 12 ms response. Response time is now the duration of the last attempt.

### Security
- **Secrets in HTTP Client Logs**: `System.Net.Http.HttpClient` logged every outgoing request URL at Information level, which put the Telegram bot token (and any webhook token in a URL) into container logs. The category now logs at Warning. If you ran an earlier version with Telegram notifications, rotate the bot token.

### Tests
- Added `UptimeOverrideRebindTests` (12), `UptimeResponseTimeTests` and `LoggingSecretsTests`. Total: 417 backend tests.

## [1.6.22] - 2026-11-23 — Push Monitor Failure Alerts

### Fixed
- **Push Monitor Failure Status**: A `failure` push to `/api/push/{token}` (POST body `status` or GET `?status=`) used to mark the Dead Man's Snitch monitor `healthy` and reset its timer, silencing the alarm for a failed backup. A failure push (`failure` or `down`, case-insensitive) now sets the monitor to `down` without touching `last_seen_at` and sends a down alert through the existing service alert channels, once per transition to `down`. `success` pushes behave as before, and both outcomes are still recorded in `backup_events`.

### Tests
- Added `PushEndpointsTests` covering failure, `down` variants, repeated failures, event recording and recovery on success. Total: 403 backend tests.

## [1.6.21] - 2026-10-28 — Docker Socket Proxy Support, Safe TLS Default & README Landing Refresh

### Added
- **Docker Socket Proxy Support**: Corvus can now reach Docker over plain TCP via `DOCKER_HOST=tcp://host:port` (e.g. `tecnativa/docker-socket-proxy`), including exec/terminal streams. `DOCKER_HOST` takes precedence over `DOCKER_SOCKET`; `unix://` prefixes are accepted, TLS-enabled endpoints are rejected with a clear log message. `docker-compose.yml` ships a commented least-privilege proxy example.

### Fixed
- **TLS Verification Default**: `POST /api/uptime/test-connection` no longer skips certificate validation when `ignoreTls` is omitted; it now defaults to `false`. Monitors with "ignore TLS" enabled keep their behaviour.
- **System Status Retention**: The status endpoint reported a hard-coded retention (7 days for SQLite, unlimited for PostgreSQL). It now reports the effective `retention_days` setting (then `CORVUS_METRICS_RETENTION_DAYS`, then 30), matching `RetentionCleanupService`.
- **Systemd Node Selection**: The systemd units tab kept its own selected node (defaulting to `local` instead of `local-host`). It now uses the shared `useActiveSystem` store, and `http.ts`, `deployments.ts` and `useSystemMetricsStream` read the active node through `getActiveSystemId()` instead of `localStorage`.

### Documentation
- **README Landing Refresh (EN + TR)**: New tagline ("One container. Under 30 MB RAM."), 10-second demo GIF linking to the live demo, a four-column overview (Docker, Uptime & SSL, Status Page, Multi-Node), a measured ~26 MB production footprint, socket-proxy setup notes and a collapsible full feature list. The comparison table no longer claims 300 MB – 1 GB for other tools or a read-only socket by default.

### Tests
- Added `DockerEndpointTests` (parsing + loopback TCP transport), `TestConnectionDefaultsTests`, a retention setting test, `activeSystemStore` and `useSystemdUnits` Vitest suites. Totals: 394 backend + 86 frontend.

## [1.6.20] - 2026-10-25 — Active Node State Consolidation, Command Palette Switch Fix & Frontend Modularization

### Fixed
- **Deleted Node Fallback**: `useActiveSystemStatus` now automatically falls back to the default `local-host` if the currently active node was removed from the fleet, preventing stale selections on deleted systems.
- **Command Palette Node Switch**: Command palette `> switch` command now updates both system ID and name in storage, invalidates cache, dispatches the global active system change event, and routes to dashboard instead of leaving open views on the stale node.

### Changed
- **Modular Component Decomposition (AppRoot)**: Split App.tsx (339 → 168 lines) into lazyPages module registry, PageLoader sub-component, and custom hooks (useAuthStatus, useEventStream, useDocumentTitle).
- **Modular State Hook Decomposition (ContainersPageState)**: Split useContainersPageState.ts (346 → 82 lines) into focused domain hooks in pages/Containers/pageState/ (useContainersData, useContainerFilters, useContainerActions, useContainerDeployment) while maintaining exact ReturnType signature.
- **Modular Component Decomposition (SettingsPage)**: Split Settings/index.tsx (343 → 144 lines) into useSettingsPage hook, SettingsTabNav, and SettingsHeader sub-components.
- **Modular Component Decomposition (ContainersPage)**: Split Containers/index.tsx (319 → 202 lines) into ContainersToolbar, ContainersFilterChips, and ContainersEmptyStates sub-components, consolidating shared action handlers.
- **Modular Component Decomposition (Sidebar)**: Split Sidebar.tsx (327 → 85 lines) into useSidebarResize, useNavPills, SidebarNav, and SidebarFooter in components/sidebar/.
- **Modular Component Decomposition (IncidentsTab)**: Split IncidentsTab.tsx (335 → 99 lines) into useIncidents hook, IncidentsToolbar, IncidentCard, and incidents.utils.tsx in pages/Uptime/incidents/.
- **Modular Component Decomposition (ContainerRow)**: Split ContainerRow.tsx (357 → 105 lines) into ContainerRowNameCell, ContainerRowResources, ContainerRowImagePorts, and ContainerRowActions in pages/Containers/row/.
- **Modular Component Decomposition (ContainerOverviewTab)**: Split ContainerOverviewTab.tsx (317 → 85 lines) into OverviewActionsToolbar, OverviewStatusCards, OverviewLimitCards, and OverviewRuntimeInfo sub-components in detail/overview/.
- **Modular Component Decomposition (ContainerDetailModal)**: Split ContainerDetailModal.tsx (311 → 144 lines) into useContainerInspect hook, ContainerDetailTabNav, and ContainerDetailTabContent sub-components.
- **Modular Component Decomposition (TerminalTab)**: Split TerminalTab.tsx (304 → 52 lines) into useTabTerminal hook and TerminalToolbar sub-component, reusing shared terminal.utils.ts.
- **Active System State Consolidation**: Centralized selected node (`activeSystemId` / `activeSystemName`) state management into `activeSystemStore.ts` and `useActiveSystem` hook. Replaced duplicate `useState` and manual listener logic across pages (`Dashboard`, `Containers`, `Services`, `SystemMetrics`, `Uptime`, `ActivityTimeline`, `Systems`, and `AppLayout`).
- **Activity Timeline Race Condition**: Removed redundant event listener that dispatched stale requests in `ActivityTimeline`.

## [1.6.19] - 2026-10-24 — Live UI Audit Fixes: Offline Node Status, Chart Peaks & Readable Activity Log

### Fixed
- **Chart Peak Value**: `ObsidianAreaChart` showed the axis ceiling as "Peak" (CPU "100%", RAM "2.9 / 2.9 GB") instead of the highest measured value. It now shows the real data peak.
- **Offline Node Shown as Healthy**: The node status dot in the sidebar and header was hard-coded green. The new `useActiveSystemStatus` hook reads the selected node's status (polled every 30 s) and colours the dot accordingly. The Overview banner now reports "node is offline" instead of "All services healthy" when the selected node's agent is not reporting.
- **Readable Activity Log**: Container restart/start/stop/delete events are logged with the container name (falls back to the 12-char short ID) instead of the full 64-char ID, and with the correct `systemId` so remote-node events no longer land under the local host. Older rows with raw IDs are shortened in the UI. Turkish API messages now say "Konteyner" instead of "Container".
- **Scroll Position on Navigation**: Switching pages now scrolls the page body back to the top instead of opening the new page mid-scroll.
- **Number Formatting**: Count KPIs (total/running/paused/stopped services and containers) no longer render as "0.0"; deployment success rate uses the same `%` prefix style as the rest of the UI; disk usage KPI shows whole GB like its total.
- **Retention Setting Selection**: When `retention_days` has never been saved, the Settings page now highlights the backend default (30 days) instead of no option.

### Tests
- Added `ContainerLabelResolutionTests` (3 xUnit) and a chart peak regression test (Vitest). Totals: 378 backend + 67 frontend.

## [1.6.18] - 2026-10-24 — Deploy Webhook Brute-Force Lock, OWASP Password Hashing & Sub-300-Line Modular Architecture

### Security
- **Deploy Webhook Brute-Force Protection**:
  - `Corvus.Api/Services/Deployments/DeployWebhookTokenValidator.cs` (new): Token validation for `POST /api/hooks/deploy/{token}` moved out of the endpoint into a dedicated, unit-tested service. After 5 invalid tokens within 1 minute the caller IP is locked out for 1 minute (`429 Too Many Requests`), closing the unlimited token guessing gap from the 2026-10-20 audit (finding 3.1).
  - Token comparison now hashes both values with SHA-256 before `FixedTimeEquals`, so the token length no longer leaks through timing.
- **OWASP-Aligned Password Hashing**:
  - `Corvus.Api/Services/Auth/PasswordHasher.cs` (new): PBKDF2-HMAC-SHA256 iterations raised from 100,000 to 600,000 (OWASP 2023). Existing low-iteration and legacy SHA-256 hashes are transparently upgraded on the next successful login; no password reset is required.
  - Minimum password length raised from 4 to 8 characters for registration, user creation and password changes (backend + all four frontend forms via the shared `utils/passwordPolicy.ts`). Existing accounts with shorter passwords can still sign in.
- **Secret Masking in Notifications**: Dead Man's Snitch "period exceeded" alerts no longer send the full push token to Discord/Telegram/Slack/SMTP/Ntfy/Webhook channels; only the first 4 characters are shown (`SecuritySanitizer.MaskToken`).

### Performance
- `AuthService` is request-scoped and previously ran a full PBKDF2 derivation of the default `CORVUS_AUTH_PASS` in its constructor on every authenticated request. It now keeps only a cheap SHA-256 digest and compares it in constant time, removing that per-request CPU cost (and making the stronger iteration count safe to adopt).

### Changed
- **Backend Clean Modular Architecture (≤ 300 Lines per File)** — all splits are partial classes or extracted services with unchanged public contracts:
  - `AuthService.cs` (684) → `AuthService.cs`, `AuthService.Sessions.cs`, `AuthService.Users.cs`, plus `Services/Auth/PasswordHasher.cs` and `Services/Auth/LoginRateLimiter.cs` (shared singleton `ILoginRateLimiter` used by login, register and deploy webhook).
  - `ServicesRepository.cs` (731) → core, `.Mapping`, `.Mutations`, `.Docker`.
  - `SystemsEndpoints.cs` (636) → core, `.Telemetry`, `.Containers`, `.Systemd`.
  - `DockerContainerClient.cs` (585) → core, `.Lifecycle`, `.Configuration`, `.Telemetry`.
  - `NotificationService.cs` (524) → core, `.ServiceAlerts`, `.ContainerAlerts`, `.MetricAlerts`.
  - `UptimeCheckerService.cs` (509): the 320-line `ExecuteAsync` loop was decomposed into `RefreshSettingsCacheAsync`, `RefreshServicesCacheAsync`, `RunDueServiceChecksAsync`, `ProcessSslInfoAsync`, `ApplyDownResultAsync`, `ApplyUpResultAsync` and `CheckPushMonitorsAsync` across `.StateMachine` and `.Probes` partials.
  - `SystemMetricsCollector.cs` (433) → core + `.HostProbes`; `Corvus.Agent/AgentDockerClient.cs` (513) → core, `.Transport`, `.RpcHandlers`.
  - `ContainersEndpoints.cs` (353) → core + `.PowerState`; `ComposeFileService.cs` → core + `.Deploy`; `OciRegistryClient.cs` → core + `.Auth`; `DeploymentEngine.Scratch.cs` → `.Scratch` + `.ScratchPipeline`.
  - `Models/DockerModels.cs` (754) split by domain into `DockerModels.cs`, `DockerInspectModels.cs`, `DockerContainerRequestModels.cs`, `DockerPruneModels.cs` and `DockerImageComposeModels.cs`.
- **Frontend Types**: `src/types/index.ts` (504) split into `services.ts`, `telemetry.ts`, `platform.ts`, `docker.ts` and `alerts.ts`; `index.ts` remains a barrel so all imports are unchanged.
- **Frontend Clean Modular Decomposition (12 largest components)** — pure structural refactor; props, exports, i18n keys and API calls unchanged. State and side effects moved to co-located `use*` hooks, pure helpers to `*.utils.ts`, and UI sections to their own components:
  - `ContainerResourcesTab.tsx` 528 → 156, `SystemPruneModal.tsx` 502 → 164, `ComposeConfigModal.tsx` 450 → 140, `ContainerTerminalModal.tsx` 409 → 94 (new `prune/`, `compose/`, `terminal/` sub-folders).
  - `EditServiceModal.tsx` 451 → 139, `Services/index.tsx` 426 → 253, `SystemdUnitsTab.tsx` 400 → 152, `Settings/UsersTab.tsx` 418 → 115.
  - `SystemsTable.tsx` 446 → 58, `ContainerDetail/index.tsx` 398 → 215, `ContainerResourceLimitsModal.tsx` 395 → 131, `NewDeploymentModal.tsx` 392 → 137.
- Test count badges in `README.md` / `README.tr.md` updated to 441 (375 backend xUnit + 66 frontend Vitest).

### Tests
- Added `AuthSecurityHardeningTests.cs` (rate limiter, PBKDF2 iteration upgrade, deploy webhook validator: valid/invalid/empty/unconfigured tokens and per-IP lockout).

## [1.6.17] - 2026-10-20 — Comprehensive Security Hardening, Clean Modular Architecture & Full Zero-Warning Oxlint Cleansing

### Security
- **Strict Role-Based Access Control & Least Privilege Principle**:
  - `Corvus.Api/Services/AuthService.cs`: Patched `GetUserRoleAsync` where unknown/unregistered users previously defaulted to `"admin"` role (`user?.Role ?? "admin"`). Strictly enforced least privilege: unknown users now safely receive `"viewer"` role, eliminating privilege escalation risks when reverse proxy headers or external SSO are enabled. Added unit test `GetUserRoleAsync_EnforcesLeastPrivilege_ForUnknownUser`.
  - `Corvus.Api/Endpoints/BackupEndpoints.cs`: Sanitized `/api/backup-events` endpoint to mask sensitive push `Token` values as `"***"` for non-admin callers, preventing secret token leakage to read-only viewers.
  - `Corvus.Api/Endpoints/SystemsEndpoints.cs`: Added `.RequireAdmin()` authorization to host `journalctl` unit log endpoints (`/api/v1/systems/systemd/{unitName}/logs` and `/{id}/systemd/{unitName}/logs`), ensuring low-privileged users cannot view host system service logs or leaked credentials.
  - `Corvus.Api/Utils/SsrfGuard.cs`: Hardened SSRF defense engine to explicitly block all loopback addresses (`127.0.0.0/8`, `::1`, `localhost`), and any-addresses (`0.0.0.0`, `::`). Added comprehensive unit test assertions across IPv4, IPv6, and DNS hostname resolutions.
  - `Corvus.Api/Program.cs` & `Endpoints/AuthEndpoints.cs`: Configured `ForwardedHeadersOptions` (`X-Forwarded-For` and `X-Forwarded-Proto`) and activated `app.UseForwardedHeaders()`. Refined login brute-force rate-limiting to key on combined `clientIp:username` rather than locking down global proxy IPs, preventing reverse proxy Account Lockout Denial-of-Service attacks.

### Changed
- **Backend Clean Modular Architecture (< 400 Lines per File)**:
  - `DockerService.cs` (originally 900+ lines): Partitioned without changing public contracts into modular partial classes: `DockerService.cs` (244 lines), `DockerService.Maintenance.cs` (182 lines), `DockerService.Mapping.cs` (285 lines), `DockerService.Stats.cs` (78 lines), `DockerService.Updates.cs` (218 lines), and `IDockerService.cs` (37 lines).
  - `DeploymentEngine.cs` (originally 832+ lines): Partitioned into `DeploymentEngine.cs` (278 lines), `DeploymentEngine.Pipeline.cs` (308 lines), `DeploymentEngine.Scratch.cs` (377 lines), and `IDeploymentEngine.cs` (24 lines).
  - `ContainersEndpoints.cs` (originally 796+ lines): Partitioned into `ContainersEndpoints.cs` (353 lines), `ContainersEndpoints.MetricsAndLogs.cs` (219 lines), `ContainersEndpoints.Terminal.cs` (230 lines), and `ContainersEndpoints.Updates.cs` (132 lines).
- **Frontend Containers Page Modular Decomposition**:
  - `Corvus.Web/src/pages/Containers/index.tsx`: Extracted 11 embedded modal dialogs and action sheets into a dedicated `ContainersModals.tsx` component, reducing `Containers/index.tsx` from 551 lines down to 240 lines in full compliance with the workspace Clean Architecture rule.

### Fixed
- **Complete Oxlint Zero-Warning Cleansing**:
  - Resolved all 61 oxlint warnings across 247 frontend files without adding a single `oxlint-disable` or `eslint-disable` comment.
  - Decoupled `only-export-components` violations in `ToastContext.ts`, `useToast.ts`, `useAnimatedNumber.ts`, `containerTags.ts`, and split `i18n` into `I18nProvider.tsx`, `context.ts`, and `index.ts`.
  - Replaced synchronous `set-state-in-effect` patterns with `useLoadEffect` and derived state across 20+ page and modal components.
  - Resolved all missing hooks dependencies, impure renders, and immutability warnings.
  - Synchronized test count badges in `README.md` and `README.tr.md` to reflect 435 passing tests (369 backend xUnit + 66 frontend Vitest).

## [1.6.16] - 2026-10-18 — Live Container Resource Limits Quota & Restart Policy Dynamic Editor

### Added
- **Dynamic Container Resource Limits & Restart Policy Live Editor**:
  - `Corvus.Api/Models/DockerModels.cs`: Extended `DockerHostConfig` with `MemorySwap`, `MemoryReservation`, `CpuLimitCores`, and `MemoryLimitMb`. Extended `DockerContainerUpdateRequest` with `MemorySwap`. Added strongly-typed `ContainerResourceUpdateRequest` (`cpuCores`, `memoryMb`, `memorySwapMb`, `restartPolicy`, `maximumRetryCount`).
  - `Corvus.Api/Models/CorvusJsonSerializerContext.cs`: Added `ContainerResourcesUpdatedEventPayload` record and registered it along with `ContainerResourceUpdateRequest` in `[JsonSerializable]` for Native AOT reflection-free serialization.
  - `Corvus.Api/Services/Docker/DockerContainerClient.cs` & `DockerService.cs`: Implemented `UpdateContainerConfigAsync` utilizing the Docker Engine API `POST /containers/{id}/update`. Added input validation (non-negative CPU, minimum 6 MB memory if non-zero, valid restart policies `no`/`always`/`unless-stopped`/`on-failure`, non-negative retry count), automatic unit conversion (cores -> NanoCPUs, MB -> bytes, automatic `MemorySwap = -1` handling to prevent Docker's "MemorySwap limit should be greater or equal to Memory limit" error), multi-tier fallback retry mechanism (retrying `Memory * 2` and omitting swap on kernels lacking swap accounting), container cache invalidation, and `_statsCache` eviction.
  - `Corvus.Api/Endpoints/ContainersEndpoints.cs`: Exposed `PATCH /api/containers/{id}/resources` (`.RequireAdmin()`), plus aliases `POST /{id}/resources` and `POST /{id}/update-config`. Integrated structured audit logging (`container.update_resources`), cache invalidation, and real-time Server-Sent Events (SSE) broadcast (`container_resources_updated`).
  - `Corvus.Web/src/types/index.ts` & `src/api/containers.ts`: Added frontend interfaces and `updateContainerResources(id, req)` API method with automatic inspect and container list cache invalidation.
  - `Corvus.Web/src/pages/Containers/detail/inspectHelpers.ts`: Hardened `getInspectHostConfig` to normalize properties across both PascalCase (returned by Docker Engine API) and camelCase, ensuring `nanoCpus`, `memory`, `restartPolicy`, `cpuLimitCores`, and `memoryLimitMb` are always correctly parsed.
  - `Corvus.Web/src/pages/Containers/detail/ContainerResourceLimitsModal.tsx`: Created standalone, modular modal component allowing live adjustment of CPU quotas and RAM limits with quick preset chips (`0.5c`, `1.0c`, `2.0c`, `4.0c`, `256MB`, `512MB`, `1GB`, `2GB`, `4GB`, `8GB`), restart policy radio selection, on-failure retry counts, dynamic validation, and active configuration cards.
  - `Corvus.Web/src/pages/ContainerDetail/` & `Containers/detail/`: Integrated the limits modal across `ContainerDetailHeader`, `ContainerOverviewTab`, `ContainerResourcesTab`, and `ContainerDetailModal`, with reactive SSE inspect cache invalidation in `App.tsx`.
  - `i18n/en.ts` & `i18n/tr.ts`: Synchronized all bilingual keys with zero hardcoded strings.
  - `tests`: Added 21 comprehensive backend tests (`ContainerResourceLimitsTests.cs`) and 9 frontend unit tests (`ContainerResourceLimitsModal.test.tsx`), verifying all conversions, Docker API boundary conditions, swap fallbacks, PascalCase normalization, AOT serialization, UI presets, and validations.

## [1.6.15] - 2026-10-18 — Deployment Center Document Title & Navigation i18n Resolution

### Fixed
- **Browser Tab Document Title Resolution for Deployments Page & Architecture Modularization**:
  - `utils/pageTitle.ts`: Created centralized, strongly-typed `getPageTitle` and `formatDocumentTitle` utilities to serve as the single source of truth across `App.tsx` and `Header.tsx`, conforming to GEMINI.md modular separation rules. Hardened `formatDocumentTitle` against `"Corvus - Corvus"`, `"undefined - Corvus"`, and empty fallbacks.
  - `App.tsx`: Refactored `useEffect` dynamic `document.title` resolution to use `formatDocumentTitle(getPageTitle(...))`, removing duplicate switch-cases and preventing title regressions.
  - `Header.tsx`: Replaced duplicated `pageTitleMap` dictionary with `getPageTitle(currentPage, t) || 'Corvus'`.
  - `i18n/en.ts` & `i18n/tr.ts`: Added symmetrical `deployments` key under `nav` (`'Deployments'` and `'Dağıtımlar'`).
  - `Sidebar.tsx` & `BottomNav.tsx`: Standardized deployments item label to `t('nav.deployments')`.
  - `Deployments/index.tsx`: Replaced hardcoded `aria-label="Yenile"` with `{t('common.refresh')}`.
  - `commandItems.ts`: Added `page-deployments` item with Rocket icon to the global Command Palette.
  - `i18n/index.tsx`: Added optional `initialLanguage` prop support to `I18nProvider` for deterministic localized unit tests.
  - `pageTitles.test.tsx`: Expanded test suite to 7 comprehensive tests asserting `getPageTitle`, `formatDocumentTitle`, `Header` rendering for all `VALID_PAGES`, and Command Palette integration.

## [1.6.14] - 2026-10-17 — Manual Stop Auto-Heal Guard, End-to-End Container Deletion & Container UI / i18n Hardening

### Added
- **End-to-End Container Deletion (Host & Remote Agent)**:
  - `IDockerService.cs` & `DockerService.cs`: Added `RemoveContainerAsync(string containerId, bool force = false, bool removeVolumes = false, CancellationToken ct = default)` with manual-stop registry cleanup and Docker API `ContainerRemoveParameters` support.
  - `ContainersEndpoints.cs`: Added `DELETE /api/containers/{id}` (`.RequireAdmin()`) supporting `force` and `removeVolumes` query parameters, audit logging (`container.delete`), and real-time event broadcasting.
  - `SystemsEndpoints.cs` & `AgentDockerClient.cs`: Added `"delete"` action support for remote agent container management (`docker rm -f`).
  - `ConfirmModal.tsx`: Created a reusable confirmation modal component with customizable danger/primary variants, loading state, and optional child controls.
  - `Containers` & `ContainerDetail` UI: Integrated container deletion across row actions, mobile action sheet, and container detail header with confirmation dialog and options for force removal and anonymous volume cleanup.

### Fixed
- **Prevent Unintended Auto-Restart After Manual Container Stop**:
  - `DockerService.cs`: Added thread-safe manual stop tracking (`MarkContainerManuallyStopped`, `ClearContainerManualStop`, `IsContainerManuallyStopped`) matching both full 64-character and 12-character short container IDs. `StopContainerAsync` and `RestartContainerAsync` mark the container before stopping so in-flight discovery cycles cannot misclassify intentional stops as crashes, while `StartContainerAsync` and `RestartContainerAsync` clear the flag upon completion.
  - `ContainerDiscoveryService.cs` & `AutoHealingService.cs`: Guarded crash alerts and auto-healing restarts against manually stopped containers, graceful `SIGTERM` exits (`ExitCode == 143`), and `SIGKILL` stops (`ExitCode == 137`) where `OOMKilled == false` and `Error` is empty. Also added stale container ID pruning for `_previousStates`.
- **Duplicate Action Buttons & Inconsistent Labels in Container Detail**:
  - `ContainerOverviewTab.tsx` & `ContainerDetail/index.tsx`: Added `showActionsToolbar` prop (default `true` for standalone modal usage, `false` on `ContainerDetail` page) to eliminate duplicate Start/Stop/Restart/Pause/Terminal/Logs buttons when `ContainerDetailHeader` is already rendered.
  - `ContainerDetailHeader.tsx`: Standardized action button labels to imperative translation keys (`containers.stop`, `containers.start`, `containers.restart`, `containers.pause`, `containers.resume`).
- **Comprehensive i18n Localization & Fallback Elimination Across Web UI**:
  - `en.ts` & `tr.ts`: Synchronized translation keys across `CommandPalette`, `ActivityTimeline`, `AuthPage`, `Containers`, `ContainerDetail`, `Dashboard`, `Services`, `Settings`, `Systems`, `Profile`, `PublicStatus`, `ObsidianAreaChart`, and shared UI components (including `Sheet` close button, `AttentionAlerts` check type, and backup curl snippet message).
  - Eliminated all remaining hardcoded Turkish fallback literals (`t('...') || '...'`), including `PublicStatusServiceCard` uptime rate template literals, in favor of direct type-safe translation keys.
  - Hardened `useI18n` with a graceful default context, ensuring isolated component testing and standalone usage resolve translations without provider dependency crashes.

## [1.6.13] - 2026-10-16 — Strict React Rules of Hooks Compliance & Linter Hardening

### Fixed
- **React Rules of Hooks Compliance in Container Historical Charts**:
  - `src/Corvus.Web/src/pages/ContainerDetail/ContainerHistoricalCharts.tsx`: Moved `useMemo` hooks before the conditional early return (`if (!isRunning || data.length === 0)`), guaranteeing consistent hook execution order across all renders.
- **CI/CD Webhook Wizard Template String Escape**:
  - `src/Corvus.Web/src/pages/Containers/deployments/DeployWebhookWizardModal.tsx`: Fixed unnecessary escape on `$CORVUS_DEPLOY_TOKEN` inside the GitHub Actions workflow snippet.
- **Unused Error Parameter in Telemetry Catch Block**:
  - `src/Corvus.Web/src/pages/Containers/detail/ContainerResourcesTab.tsx`: Refactored background telemetry polling to use ES2019 optional catch binding (`catch`), eliminating unused error variable warnings.
- **ANSI Escape Sequence Regular Expression Clarification**:
  - `src/Corvus.Web/src/utils/ansi.ts`: Added targeted ESLint control-character ignore comments on ANSI stripping and tokenizing regular expressions.

## [1.6.12] - 2026-10-16 — Dedicated Deployment Center, Deploy from Scratch Wizard & 502 Self-Preservation Guard

### Added
- **Dedicated Deployment Center Page (`/deployments`)**:
  - `src/Corvus.Web/src/pages/Deployments/`: Promoted deployments from container detail sub-tabs to a first-class, standalone navigation page accessible via the main sidebar and mobile bottom navigation with the `Rocket` icon.
  - `DeploymentsOverview.tsx`: Introduced 4 high-level KPI cards displaying Total Deployments, Success Rate percentage, Active/Queued count, and Average Deployment Duration.
  - `DeploymentsHistoryTable.tsx`: Added comprehensive audit trail table with multi-state filtering (`all`, `success`, `failed`, `pending`), real-time search across container names/images/IDs, duration tracking, and one-click log drawer inspection.
  - `NewDeploymentModal.tsx`: Built dual-tab deployment wizard:
    - **Tab 1: Deploy from Scratch (New Service)**: Direct deployment of unconfigured Docker images (`nginx:alpine`, `ghcr.io/...`, `redis:latest`) with customizable container names, host-to-container port bindings, multiline environment variables, and restart policies (`unless-stopped`, `always`, `on-failure`, `no`).
    - **Tab 2: Connect & Test Existing Containers**: Instant health inspection, internal IP resolution, exposed port validation, quick redeploy trigger, and CI/CD webhook setup.
- **Backend Scratch Container Deployment Engine**:
  - `IDeploymentEngine.cs` & `DeploymentEngine.cs`: Added `StartScratchDeploymentAsync` implementing fail-fast pre-pull validation, port/env parsing, container instantiation (`CreateContainerAsync`), startup verification (`StartContainerAsync`), and real-time ANSI log streaming.
  - `DeploymentsEndpoints.cs`: Exposed `POST /api/deployments/scratch` and `GET /api/deployments/containers/test-connection/{id}` (.RequireAdmin).

### Security & Stability
- **Self-Preservation Guard (502 Bad Gateway Prevention)**:
  - `DeploymentEngine.cs`: Added strict self-container detection (`IsSelfContainer`). Prevents users from attempting to stop/recreate Corvus's own container from inside the panel. Halting Corvus while serving requests caused instant process termination and upstream reverse proxy `502 Bad Gateway` errors. Informative guidance directs users to external CI/CD webhooks or docker compose.
- **Native AOT Contract Hardening**:
  - `CorvusJsonSerializerContext.cs`: Added `ScratchDeploymentRequest` and `ContainerConnectionTestResult` compile-time type definitions.

### Fixed
- **Scratch Deployment Orphan Container Cleanup on Failure**:
  - `DeploymentEngine.cs`: Added automatic container deletion (`DeleteContainerAsync`) when container startup fails due to port allocation collisions (`port is already allocated`) or unexpected crashes, preventing orphaned stopped containers.
  - Automatically detect and purge leftover `created` or `dead` containers on new deployment triggers, preventing "container already exists" blocking errors.
  - `NewDeploymentModal.tsx`, `tr.ts`, `en.ts`: Added format guidance (`HostPort:ContainerPort`, e.g. `3005:3001`) to help users avoid binding busy host ports.
- **Real Deploy Token & URL Integration in CI/CD Webhook Wizard**:
  - `DeploymentsEndpoints.cs` & `deployments.ts`: Added `GET /api/deployments/webhook-token` endpoint with automatic cryptographic token generation (`crd_...`) if none is defined in system settings.
  - `DeployWebhookWizardModal.tsx`: Replaced static `${CORVUS_DEPLOY_TOKEN}` placeholder with a live, copyable Webhook URL, copyable Secret Name (`CORVUS_DEPLOY_TOKEN`), and copyable Secret Value with toggleable visibility.
- **Prevent Infinite SSE Reconnection & Log Pollution**:
  - `useDeploymentStream.ts` & `DeploymentProgressModal.tsx`: Stabilized callback and object dependencies (`onCompleted`, `persistActiveDeployment`) using `useRef` to prevent timer re-renders (`durationMs` ticking every 500ms) from re-triggering the stream subscription effect in an infinite loop.
  - `deployments.ts`: Once a deployment finishes (`success`, `failed`, or `rolled_back`), the browser's built-in `EventSource` auto-reconnect cycle is halted via `eventSource.close()`, permanently stopping duplicate log spam and terminal pollution.
- **Unintended Corvus Deployment Modal on Page Load**:
  - `useDeploymentStream.ts` & `useDeploymentsPageState.ts`: Fixed an issue where stale deployment records in `localStorage` would automatically trigger the live deployment progress modal for `corvus_web` on page mount. `getSavedActiveDeployment()` was hardened with Corvus self-preservation inspection, 10-minute maximum age timeout, and purging completed deployment entries.
- **Corvus Container Exclusion from Deployment Targets**:
  - `NewDeploymentModal.tsx`: Explicitly filtered out all Corvus internal containers (`corvus`, `corvus_web`, `corvus-api`, `corvus_db`) from existing container selection dropdowns. Added validation on scratch deployment forms to reject container names and images containing `corvus`.
- **Startup Sweep for Stale Deployments**:
  - `DeploymentRepository.cs` & `Program.cs`: Implemented `CleanupStaleDeploymentsAsync()` on server startup to mark orphaned or unfinished deployments (`pending`, `in_progress`, `pulling`, `recreating`, `healthcheck`) and Corvus self-deployments as failed, preventing stuck `Active / Queued` counters.
- **ObsidianUI Design System Alignment**:
  - Brought the `/deployments` page into full visual alignment with Corvus ObsidianUI specifications:
    - `index.tsx`: Rebuilt layout using `PageHeader` and `Button variant="cloud"`.
    - `DeploymentsOverview.tsx`: Replaced raw cards with `KpiRow`, `KpiCard` with `StatusDot` and `decimals={0}` formatting.
    - `DeploymentsHistoryTable.tsx`: Integrated `Card`, `CardHeader`, `CardTitle`, `SearchInput`, `FilterChip`, and `EmptyState`.
    - `NewDeploymentModal.tsx`: Migrated to standard `Modal` and tactile `Button` components for cohesive design language.
- **Navigation & Routing Synchronization**:
  - `useAppNavigation.ts` & `AppRouter.tsx`: Registered `deployments` in `VALID_PAGES`, ensuring direct navigation to `/deployments` loads seamlessly without redirecting to `/systems`.
  - Synchronized dual-language translation dictionaries across `tr.ts` and `en.ts`.

---

## [1.6.10] - 2026-10-16 — Native AOT Deployment Center, Zero-Downtime Safe Rollback & Synchronous CI/CD Inbound Webhook

### Added
- **Native AOT Container Deployment Center (Self-Hosted PaaS Engine)**:
  - `019_deployments_sqlite.sql` & `DeploymentRepository.cs`: Introduced persistent `deployments` SQLite schema and Dapper.AOT repository indexing deployment target, trigger types (`manual_ui`, `webhook_github`, `scheduled`), status (`pending`, `in_progress`, `success`, `failed`, `rolled_back`), execution steps, image digest diffs, duration in ms, and ANSI log outputs.
  - `DeploymentEngine.cs`: High-performance background deployment executor featuring dual-path buffering — streaming real-time Docker pull layer progress directly to SSE subscribers via `IEventBroadcaster` in RAM (<1ms) while batching writes to SQLite to eliminate WAL database locks (`SQLITE_BUSY`).
  - `DeploymentLockManager.cs`: Container-level fine-grained asynchronous keyed locking (`ConcurrentDictionary<string, SemaphoreSlim>`). Rejects concurrent duplicate deployment triggers with fail-fast `409 Conflict`, stopping race conditions and duplicate container operations.
  - `DeploymentsEndpoints.cs`: Added minimal API routes `/api/containers/{id}/deploy` (202 Accepted trigger), `/api/deployments` (filtered history list), `/api/deployments/{id}` (execution details & accumulated logs), and `/api/deployments/{id}/stream` (real-time SSE stream).
- **Synchronous CI/CD Webhook & Global Pipeline Status (`&wait=true`)**:
  - `DeployWebhookEndpoints.cs`: Extended `POST /api/hooks/deploy/{token}` with `&wait=true` parameter. Keeps HTTP connection open until deployment passes health checks (returning HTTP 200) or fails/rolls back (returning HTTP 500), enabling GitHub Actions / GitLab CI pipelines to accurately reflect pass/fail status without external tooling.
  - Broadcasts `deployment_started` global WebSocket events to active web sessions, showing floating toast notifications with direct links to live progress modals.
- **Vercel-Grade Modular Frontend Deployment Center**:
  - `DeploymentStepper.tsx`: 5-phase discrete visual progress stepper (`Queued` ➔ `Pulling` ➔ `Recreating` ➔ `Healthcheck` ➔ `Live` / `Rolled Back`) with real-time step timers.
  - `DeploymentTerminalLog.tsx`: High-contrast dark ANSI terminal console with regex log search, auto-scroll lock, one-click clipboard copy, and clean clearing.
  - `DeploymentProgressModal.tsx`: Accessible dialog shell with ESC listener, focus-trap, and background minimize pill. Recovers active deployments from `localStorage` on page refresh/F5 with zero log loss.
  - `DeploymentsTable.tsx` & `ContainerDeploymentsTab.tsx`: Audit trail table displaying status badges, trigger sources, duration, old vs new image digests, and log drawer inspection.
  - `DeployWebhookWizardModal.tsx`: Zero-friction CI/CD onboarding modal generating secure deployment tokens and ready-to-use GitHub Actions workflow YAML snippets.
  - `ansi.ts`: Safe HTML span parser and ANSI escape code sanitizer with zero dependencies.

### Security
- **Fail-Fast Pre-Pull Hard Gate (Zero-Downtime Guarantee)**:
  - `DockerService.cs` & `DockerImageClient.cs`: Enforced pre-flight validation on remote image pulls. If the remote registry returns 401 Unauthorized, 404 Not Found, or times out, the running container is **never stopped or renamed**, preserving 100% production uptime without unnecessary downtime.
- **Deterministic Nano-Unique Rollback**:
  - Renamed backup containers to `${originalName}_corvus_backup_${timestamp}_${guid}` to eliminate name collision vulnerabilities on rapid successive deployments.
  - Guaranteed atomic rollback ordering: terminate and delete failed container, verify name liberation, rename backup container back to original, and restart.
- **Native AOT Compile-Time Event Serialization**:
  - `CorvusJsonSerializerContext.cs`: Registered strongly-typed deployment event records (`DeploymentTriggerResponse`, `DeploymentStepChangedEventPayload`, `DeploymentLogChunkEventPayload`, `DeploymentCompletedEventPayload`, `DeploymentStartedGlobalPayload`, `DeploymentErrorResponse`) preventing reflection runtime crashes in .NET 9 Native AOT.

### Fixed
- **Container Row Quick Actions Integration**:
  - `ContainerRow.tsx` & `ContainerActionSheet.tsx`: Connected "Deploy" button and GitHub Actions wizard seamlessly with container state without layout shifting.
- **i18n Dual-Language Synchronization**:
  - Synchronized comprehensive `deployments` translation keys across `tr.ts` and `en.ts` with zero hardcoded UI strings.

---

## [1.6.9] - 2026-10-16 — Security Hardening, Real-time Telemetry, Concurrency Locks & Services Native AOT Resolution

### Security
- **Open Registration & Privilege Escalation Mitigation (CWE-269 / CWE-284)**:
  - `AuthService.cs` & `AuthEndpoints.cs`: Initial setup creates the first user as an `admin` and immediately closes open registration (`registration_enabled = false`). When users exist and registration is disabled, registration attempts return `403 Forbidden`. When registration is explicitly re-enabled by an admin, newly registered accounts receive the least-privilege `viewer` role by default. Added IP rate limiting on `/api/auth/register`.
- **System Secret & Deploy Token Masking (CWE-200)**:
  - `SettingsEndpoints.cs`: Locked `GET /api/settings` with `.RequireAdmin()`. Masked sensitive secrets (`smtp_pass`, `notification_telegram_bot_token`, Discord/Slack webhook URLs, and `deploy_webhook_token`) as `******`. Prevented overwriting actual stored values with mask placeholders on `PUT`.
  - Added a dedicated `/api/settings/public` (.AllowViewer) endpoint for non-sensitive frontend preferences (`system_language`, `theme`, `refresh_interval`).
- **SSRF & DNS Rebinding Protection (CWE-918)**:
  - `SsrfGuard.cs`: Introduced centralized IP and host validator blocking IPv4 link-local (`169.254.0.0/16`), Cloud Metadata (`169.254.169.254`, `metadata.google.internal`), IPv6 link-local (`fe80::/10`), and `0.0.0.0/8`. Enforced DNS resolution checks to foil `nip.io` / `sslip.io` DNS rebinding attempts.
  - `NotificationClient` & `NotificationSecurity.cs`: Configured notification HTTP handlers with `AllowAutoRedirect = false` to prevent 302 redirects into internal infrastructure. Secured Uptime test connection endpoints with `SsrfGuard`.
- **Agent Path Traversal & Docker Socket CRLF Defense (CWE-22 / CWE-93)**:
  - `AgentDockerClient.cs`: Enforced strict regex constraints on `projectName` and `containerId`. Verified stack working paths stay anchored within the base `stacks/` directory via `Path.GetFullPath`. Guarded Docker Unix domain socket HTTP calls against CRLF injection and URL-encoded container identifiers via `Uri.EscapeDataString`.
- **RBAC Role Sıkılaştırması (CWE-862)**:
  - `ComposeEndpoints.cs`: Required admin permissions (`.RequireAdmin()`) for reading, saving, and deploying Docker Compose configurations.
  - `ContainersEndpoints.cs`: Locked container recreate (`/recreate`) actions to admin users. Masked container environment variables (`KEY=******`) in `/inspect` responses for `viewer` accounts.
  - `PushEndpoints.cs`: Enforced admin authorization for push monitor management. Rejected unrecognized push tokens at `/api/push/{token}` with immediate `404 Not Found` without touching the database to stop disk DoS attacks.
  - Registered strongly-typed `PushReceivedEventPayload` and `ContainerTagsUpdatedEventPayload` in `CorvusJsonSerializerContext` for Native AOT safe JSON serialization without string interpolation vulnerabilities.

### Fixed
- **Services Endpoint HTTP 500 Resolution (Native AOT Safe Data Reader)**:
  - `ServicesRepository.cs`: Resolved `PlatformNotSupportedException: Dynamic code generation is not supported on this platform` when querying `/api/services`. Dynamic SQL string interpolation prevented Dapper.AOT source generator from intercepting queries, causing a runtime fallback to `Reflection.Emit` which is disallowed in Native AOT. Migrated `GetAllAsync`, `GetPublicServicesAsync`, `GetByIdAsync`, and `GetAllContainerTagsAsync` to direct, zero-allocation `DbDataReader` mapping (`MapReaderToService`), ensuring 100% Native AOT compatibility and eliminating runtime reflection errors.
- **Dependency Injection Lifetime Validation**:
  - `Program.cs`: Fixed startup failure `Cannot consume scoped service 'IUserRepository' from singleton 'IAuthService'`. Aligned service lifetimes by registering `IAuthService` and `CorvusAuthFilter` as `Scoped` to match the scoped lifetime of database repositories.
- **NotificationService Constructor Disambiguation**:
  - `NotificationService.cs` & `Program.cs`: Fixed DI activation error `Unable to activate type 'NotificationService'. The following constructors are ambiguous`. Marked the primary production constructor with `[ActivatorUtilitiesConstructor]` and provided an explicit factory resolver in DI registration.
- **Frontend Modular Decomposition & Clean Architecture (`GEMINI.md`)**:
  - `App.tsx`: Extracted `lazyWithRetry` to `utils/lazyWithRetry.ts` and `ChunkErrorBoundary` to `components/common/ChunkErrorBoundary.tsx`, significantly reducing top-level complexity.
  - `SystemdUnitsTab.tsx`: Extracted monolithic inline dialogs into standalone components (`SystemdLogsModal.tsx` and `SystemdConfirmModal.tsx`).
  - `EnableUptimeModal.tsx`: Extracted inline URL port extraction logic to `utils/url.ts`.
  - `ContainerRow.tsx`: Sanitized third-party software references, replacing with standard engineering nomenclature (`Inline Quick Actions`).
- **Real Data Discipline & Null-Safety Guardrails (`GEMINI.md`)**:
  - `ContainerResourcesTab.tsx`: Replaced misleading `0.0%` / `0 B (0%)` fallback representations with clean dashes (`-`) when telemetry is pending or container is offline.
  - Standardized hardcoded hex color codes to semantic ObsidianUI tokens (`var(--text-primary)`, `var(--text-secondary)`, `var(--border-subtle)`).
- **Dual-Language Internationalization (i18n Synchronization)**:
  - Added 20+ strongly-typed translation keys across `tr.ts` and `en.ts`, migrating all hardcoded UI strings in `ContainerResourcesTab`, `SystemPruneModal`, `ComposeConfigModal`, `LogsTab`, and `ContainerDetail` to `t(...)` hooks.
- **Agent Telemetry & Real-Time CPU Delta Math**:
  - `SystemMetricCollector.cs` (Agent): Replaced inaccurate boot cumulative average with delta calculation (`deltaBusy / deltaTotal`) between measurement intervals (incorporating `iowait`, `irq`, `softirq`, `steal`).
  - Purged all fake fallback figures (`5.0f`, `4GB RAM`, `100GB Disk`, `0.1 loadavg`), returning standard `0.0f` and `0` when unsupported.
  - `SystemMetricsCollector.cs` (API): Replaced static `0.1f` load average with `/proc/loadavg` and hooked real-time `/proc/net/dev` for accurate Rx/Tx bytes/sec rates.
- **WebSocket Concurrency & Socket Contention Locks**:
  - `AgentTunnelClient.cs` & `SystemTunnelManager.cs`: Guarded `WebSocket.SendAsync` calls behind `SemaphoreSlim(1, 1)` locks, resolving socket contention race conditions between periodic telemetry pings and incoming RPC command dispatches.
- **Docker HTTP Chunked Decoder & Multiplexed Stream Demuxer**:
  - `AgentDockerClient.cs`: Added robust `Transfer-Encoding: chunked` framing parser and enforced `Connection: close`. Implemented 8-byte multiplexed stream header demuxer (`[stream_type, size...]`) to clean corrupted binary headers from container logs in the UI.
- **Multi-Node Service & Container Isolation**:
  - `ServicesRepository.cs`: Added `system_id` parameter and isolation checks to `SyncDockerBatchAsync` queries to prevent cross-node service overwrites.
  - `SystemRepository.cs`: Evicted deleted containers from `system_containers_cache` in `UpsertContainersCacheAsync` (`DELETE ... WHERE container_id NOT IN @ActiveIds`).
- **Audit Log Actor Attribution**:
  - `CorvusAuthFilter.cs` & `ContainersEndpoints.cs`: Injected authenticated `ClaimsPrincipal` on `HttpContext.User`, resolving the issue where container actions were consistently attributed to `"admin"` in logs.
- **Async Scope Lifetime Safeguard**:
  - `AuthService.cs` & `ContainerDiscoveryService.cs`: Properly awaited background database tasks to prevent DbContext and DI scope disposal races.

---

## [1.6.8] - 2026-10-15 — Fleet-Wide Services, Uptime & Activity Log Node Isolation & Sidebar Hierarchy Refactor

### Fixed
- **Sidebar Hierarchy Separation (Management & Global Scope)**:
  - `Sidebar.tsx`: Extracted `Settings` out of the node-scoped navigation list into a dedicated `Management (Yönetim)` section at the bottom of the sidebar. Prevents confusion between node-level resources (Containers, Services, Metrics, Uptime, Activity) and global system-wide administration (Users, Notifications, Database Backups, Global Settings).
- **Services Node Isolation & System Scope**:
  - `018_services_and_activity_system_scope_sqlite.sql` & `018_services_and_activity_system_scope_postgres.sql`: Added `system_id` column with index to `services` and `activity_logs` tables (defaulting to `'local-host'`).
  - `ServicesRepository.cs`: Updated `ServiceDbRow` to class mapping with parameterless constructor for seamless Dapper type coercion, mapped `SystemId`, and added `systemId` filtering in `GetAllAsync`.
  - `ServicesEndpoints.cs`: Partitioned `GET /api/services` and `POST /api/services` using `X-System-Id` header and query parameter, isolating services between Host and edge nodes.
- **Uptime Monitoring Node Scope Synchronization**:
  - `Uptime/index.tsx`: Bound `corvus_active_system_changed` event listener to re-fetch and re-sync services when switching nodes. Added contextual node status badge in the Uptime page header.
- **Activity & Audit Log Scope Filtering (Active Node vs All Fleet)**:
  - `ActivityLogEndpoints.cs` & `ActivityLogRepository.cs`: Added `systemId` filtering support across audit records.
  - `ActivityTimeline/index.tsx` & `ActivityTimelineFilter.tsx`: Added an interactive scope switch (`[ Active Node | All Fleet ]`) allowing operators to inspect either node-specific actions or fleet-wide activity.
  - Synchronized type-safe i18n keys for Activity Timeline in both `en.ts` and `tr.ts`.
- **Test Coverage & Flakiness Prevention**:
  - Added node isolation tests `ServicesRepository_SystemId_Isolation_WorksCorrectly` and `GetPagedAsync_WithSystemId_FiltersCorrectly` (294/294 tests passing).
  - Fixed a flaky midnight boundary condition in `UptimeRepository_SmartRetentionAndRollup_WorksCorrectly` where executing tests near 23:40 UTC rolled over into the next calendar day, normalizing timestamps to midday.

---

## [1.6.7] - 2026-10-15 — ObsidianUI Standardization for System Management Modals & Node Scope Isolation

### Fixed
- **Node Scope Isolation & Multi-Node Partitioning**:
  - `DashboardEndpoints.cs`: Enhanced `/api/dashboard/summary` to respect the `X-System-Id` request header. When inspecting an edge node (e.g. `Deneme`), metrics and container counts are pulled from `ITelemetryRingBuffer` instead of falling back to the local host Docker daemon.
  - Per-System Concurrency-Safe Caching: Migrated from a single static cache entry to a thread-safe `ConcurrentDictionary<string, ...>` cache keyed by `systemId`, preventing telemetry pollution between host and edge nodes.
  - `ContainersEndpoints.cs`: Partitioned `GET /api/containers` and `/stats-summary` with `X-System-Id` filtering. Containers page now cleanly displays edge node containers for remote hosts. Container lifecycle operations (`restart`, `start`, `stop`, `pause`, `unpause`) are routed through `ISystemTunnelManager` via WebSocket JSON-RPC.
  - Frontend Synchronous Reactivity: Hooked `corvus_active_system_changed` event listeners in `Dashboard` and `Containers` pages, automatically reloading scoped data on node switch and rendering contextual node badges in headers.
- **Containers Screen Crash Fix & Remote Schema Mapping**:
  - `ContainersEndpoints.cs`: Resolved UI freeze and render exceptions on edge nodes (`TypeError: undefined.replace / undefined.toLowerCase / undefined.slice`) by strictly mapping `SystemContainerCacheEntity` to full `DockerContainerInfo` schema (`Id`, `Names`, `Image`, `State`, `Status`, `Ports`, `Labels`, `Tags`).
  - Edge Node Container Stats: Populated `GET /api/containers/stats-summary` and `GET /{id}/stats` for remote systems directly from live edge cache, showing real-time CPU% and RAM usage for remote containers.
  - Remote Container Logs via JSON-RPC: Wired `GET /api/containers/{id}/logs` to request remote logs through `ISystemTunnelManager` WebSocket RPC.
  - Bulletproof Frontend Null-Safety: Reinforced `useContainersPageState.ts`, `ContainerRow.tsx`, `ContainersStats.tsx`, and `Containers/index.tsx` with defensive property checks across name, id, state, image, and labels.
- **Fleet-Wide Multi-Node Scope Propagation Across All Views**:
  - `MetricsEndpoints.cs`: Partitioned `/api/metrics/system`, `/api/metrics/latest`, and live SSE `/api/metrics/stream` with `X-System-Id` and `systemId` query parameters, streaming real-time downsampled metrics for any active edge node.
  - `SystemMetrics/index.tsx`: Bound `corvus_active_system_changed` listener, added contextual system scope badge, and routed SSE connection to the active system.
  - `Services`: Scoped `ServicesHeader` with active node badge and propagated `selectedSystemId` into `SystemdUnitsTab`.
  - `ActivityTimeline`: Bound active node badge and dynamic reload on system change.
- **Disk Free Space Float Precision**:
  - `DashboardKpis.tsx`: Fixed IEEE 754 float precision glitch (`939.6999999999999 GB Free`) using `parseFloat(...toFixed(1))` to output clean `939.7 GB`.
- **Agent Host Disk Detection**:
  - `SystemMetricCollector.cs`: Improved disk detection logic to prioritize `/host` mount points and largest physical drives when running inside containerized environments.
- **Purge Legacy Styling and Standardize System Modals**:
  - `AddSystemSheet.tsx`: Refactored to ObsidianUI `Modal` and tactile `Button` components, removing legacy `#1b1d2a` / `#eceef6` hardcoded color palettes. Setup steps, status badges, and code blocks now strictly use standard tokens (`var(--bg-card)`, `input w-full`, etc.).
  - `EditSystemModal.tsx`: Replaced bespoke popup wrapper with standard `Modal`, removing custom inline styles.
  - `DeleteSystemModal.tsx`: Refactored with standard `Modal` and danger-variant `Button` with built-in loading spinners.
  - Replaced hardcoded text in all system dialogs with type-safe i18n keys synchronized across `en.ts` and `tr.ts`.

---

## [1.6.6] - 2026-10-14 — CodeQL Security Hardening & Command Injection Protection

### Fixed
- **Uncontrolled Command Line Hardening (CWE-78 / CWE-88)**:
  - Migrated `SystemdServiceClient` and `AgentDockerClient` process spawning (`systemctl` and `journalctl`) from string concatenation via `ProcessStartInfo.Arguments` to strongly-typed `ProcessStartInfo.ArgumentList`. Each argument is passed as an isolated token directly to the OS kernel without shell expansion or delimiter injection risks.
  - Hardened Docker Compose execution in `ComposeFileService` using `ArgumentList.Add(...)` instead of concatenated argument strings.
- **Log Injection / Forging Sanitization (CWE-117)**:
  - Sanitized tainted parameters across all logging sinks using `SecuritySanitizer.SanitizeLog(...)` to strip carriage return (`\r`) and newline (`\n`) characters:
    - `SystemdServiceClient`: Sanitized `{Unit}` and `{Action}` parameters in error logs.
    - `DockerContainerClient`: Sanitized `{ContainerId}` parameter in `GetContainerLogsAsync` error logging.
    - `DockerService`: Sanitized `{Image}`, `{Name}`, `{NewId}`, and `{OldId}` parameters during container recreate and rollback flows.
    - `ContainersEndpoints`: Sanitized `{Origin}` and `{Host}` parameters in WebSocket CSWSH security violation alerts.
    - `SystemTunnelManager`: Sanitized `{SystemId}` in tunnel connection and disconnection event logging.

---

## [1.6.5] - 2026-10-14 — Persistent Collapsible Node Tree, Progressive Dashboard Loading, CSP & Real Data Discipline

### Added
- **Contextual Collapsible Node Tree & Persistent Corvus Shell**:
  - Eliminated `isNavStandalone` layout condition in `AppLayout.tsx`. The Corvus brand logo, shell frame, and left sidebar now permanently persist across all application views including the full Systems fleet view.
  - Redesigned `Sidebar.tsx` to feature a dual-tier navigation model:
    - Dedicated "Fleet Overview" (`Server` Lucide SVG) at the top level for instant fleet switching.
    - Contextual active node scope section displaying live node status, active system name, quick switcher, and child navigation (Dashboard, Services, Containers, Metrics, Uptime, Activity, Settings).
  - Integrated full Systems navigation into mobile `BottomNav.tsx` with dedicated Lucide `Server` icon.
  - Ensured zero emojis across all navigation elements, strictly adopting Lucide React SVG icons and Obsidian UI typography.

### Fixed
- **Content Security Policy (CSP) Google Fonts Directive**:
  - Updated CSP headers in `src/Corvus.Api/Program.cs` to explicitly permit `https://fonts.googleapis.com` under `style-src` and `https://fonts.gstatic.com` under `font-src` and `connect-src`, resolving stylesheet blockages on application launch.
- **Alert Rules HTTP 500 & Native AOT Serialization Failure**:
  - Materialized query rows in `AlertRuleRepository.GetAllRulesAsync()` and `GetEnabledRulesAsync()` with `.ToList()` returning `Task<List<AlertRule>>` instead of unregistered compiler LINQ iterator types.
  - Registered `IEnumerable<AlertRule>` and `AlertRule[]` in `CorvusJsonSerializerContext` to safeguard source-generated Native AOT compilation.
  - Replaced ad-hoc anonymous response objects in `AlertRulesEndpoints.cs` with standard `GenericApiResponse` and chained `.RequireAdmin()` route extensions.
- **Strict Real Data Discipline & Null-Safety Guardrails**:
  - In `DashboardKpis.tsx`, eliminated dummy default values (calculating with 0% or fake GB when metrics are absent). When metrics are pending or unavailable, displays clean `-` indicators.
  - In `TopResourcesCard.tsx`, fixed falsy check on `item.cpuPercent` and `item.ramPercent` so `0.0%` is accurately displayed as `0.0%` rather than being converted to `-`.
  - In `RecentEventsCard.tsx`, replaced synthetic mock container events with real telemetry activity logs from `activityLogsApi.getActivityLogs()`.
  - In `SystemsTable.tsx`, corrected `loadAvg5m` and `loadAvg15m` null fallbacks to display `-` instead of deceptive `'0.00'`.
  - In `SystemsColumnsMenu.tsx`, pruned unsupported phantom columns (GPU, Wi-Fi, Battery, Temperature, Updates) that have no backend telemetry points.
  - In `Systems/index.tsx`, synchronized `corvus_active_system_name` in localStorage on server selection, eliminating hardcoded `'homelab-01'` fallback.

### Performance
- **Dashboard Progressive Loading & Render Decoupling**:
  - Decoupled the heavy, single-shot `/api/containers/stats-summary` Docker polling from the primary `DashboardPage` load stream. Critical overview KPIs, status banner, services, and container lists render immediately (~100ms) without waiting for kernel-level CPU/RAM delta evaluations.
  - Added 1500ms debounce protection to SSE `corvus_event` listener on the dashboard to eliminate cascading refetch storms.
- **Backend Summary Query Parallelization & In-Memory Role Cache**:
  - Converted the sequential query waterfall in `DashboardEndpoints.cs` to parallel execution using `Task.WhenAll`, reducing dashboard summary latency.
  - Extended dashboard summary cache duration from 2.5s to 15s.
  - Introduced an in-memory 30-second TTL `RoleCache` in `AuthService.cs`, eliminating redundant SQLite database lookups for user roles on every authenticated HTTP request.

### Internationalization
- Synchronized typed translation dictionaries across `tr.ts` and `en.ts` for all newly introduced fleet, node scope, and dashboard resource metric keys.

## [1.6.4] - 2026-10-14 — Automated Semantic Versioning & UI Clutter Elimination

### Added
- **Automated Semantic Tagging & Release Pipeline**:
  - Restored automated semantic version bump action in `.github/workflows/ci.yml`. Any commit pushed to `main` with `fix:` or `feat:` automatically bumps the patch version, creates the git tag (e.g. `v1.6.4`), extracts changelog release notes, publishes the GitHub Release, and builds versioned Docker images for both Corvus Hub and Agent.
  - Eliminated hardcoded version strings across frontend components; Vite dynamically injects `__APP_VERSION__` extracted from `CHANGELOG.md` or build arguments, while `UpdateCheckerService` resolves development versions directly from changelog files.

### Removed
- **Redundant Telemetry Sync Badge in Overview Header**:
  - Removed the unnecessary "Canlı Telemetri · 100ms Senkron" / "Live Telemetry · 100ms Sync" badge from `DashboardHeader.tsx`, streamlining the page header and eliminating arbitrary millisecond sync claims in accordance with true data integrity rules.

## [1.6.3] - 2026-10-14 — UI/UX Modernization, Obsidian Modal Standardization & Layout Refinements

### Added
- **Obsidian Modal Standardization**:
  - Migrated 10 legacy modal dialogs across the application (`AddServiceModal`, `EditServiceModal`, `ContainerDetailModal`, `ContainerTagsModal`, `SystemPruneModal`, `AddUserModal`, `AddAlertRuleModal`, `AddSnitchModal`, `DisableUptimeDialog`, `EnableUptimeModal`, `AddIncidentModal`, `RegistrationPromptModal`) to the centralized, accessible `<Modal>` component with backdrop blur, keyboard navigation, and consistent focus traps.
- **Interactive Action Feedback**:
  - Added instant bottom-right Toast notification on manual telemetry and dashboard refresh (`toast.success`).
- **Profile Navigation & Layout Integration**:
  - Restored standard AppLayout sidebar and mobile bottom navigation on the Profile page, eliminating the user navigation trap and adding a breadcrumb back-link to Dashboard.
- **Repository Version & Release Link in Sidebar**:
  - Upgraded the sidebar version indicator to an interactive GitHub repository link displaying the current version badge alongside the official GitHub SVG icon.

### Fixed
- **Settings Card Flush Padding & Alignment**:
  - Resolved border-flush layout clipping across Settings tabs (`GeneralSettingsTab`, `BackupSettingsTab`, `NotificationSettingsTab`, `UsersTab`, `AlertRulesTab`) by applying standard `p-5 sm:p-7` card padding and clean max-width containment (`max-w-5xl`).
- **Sidebar Typography, Active Pill Contrast & Logo**:
  - Restored high-fidelity transparent brand logo (`/logo_transparent.png`) in the sidebar header.
  - Fixed active pill vertical alignment (`top: 0`) and subtle border contrast (`rgba(255, 255, 255, 0.08)`) with primary text color rendering.
- **Internationalization (i18n) & Hardcoded Text Elimination**:
  - Fully synchronized `en.ts` and `tr.ts` dictionary schemas with type-safe `TranslationDictionary` coverage across alerts, incidents, settings, containers, and services.

### Removed
- **Eliminated Fake/Dummy Telemetry Metrics**:
  - Removed static hardcoded `memoryUsageMb={28}` badge, artificial 22-bar mock latency chart (`Array(22).fill`), and dummy 42ms/480ms ping metrics from service cards and dashboard headers in strict adherence to true data integrity.
- **Redundant & Duplicate UI Buttons**:
  - Cleaned up duplicate refresh and status buttons across Dashboard and Container Detail headers.
- **Purged Orphaned Legacy Code**:
  - Deleted 5 unreferenced dead files in `src/Corvus.Web/src/pages/Systems/` (`SystemRow.tsx`, `SystemsFilterBar.tsx`, `SystemsKpis.tsx`, `SystemsNavbar.tsx`, `SystemDetailModal.tsx`).

## [1.6.2] - 2026-10-14 — Security Hardening, Zero-Alloc Native AOT & Lightweight SVG Charts

### Fixed
- **WebSocket Terminal CSWSH Protection**:
  - Enforced strict `Request.Headers.Origin` validation against `Request.Host` during WebSocket upgrade handshakes in `ContainersEndpoints.cs` (`/{id}/terminal`), blocking Cross-Site WebSocket Hijacking attacks with `403 Forbidden`.
- **Query String Session Token Leakage & Bearer Auth**:
  - Restricted URL `?token=` query parameter validation in `CorvusAuthFilter.cs` exclusively to streaming endpoints (`/terminal`, `/stream`, `/tunnel`) where browser clients cannot inject custom headers.
  - Blocked query string token transmission on standard REST endpoints, eliminating session token leakage into proxy logs, browser history, and `Referer` headers.
  - Added full support for standard RFC 6750 `Authorization: Bearer <token>` authentication headers.
- **Concurrent Database Backup DoS Guard**:
  - Protected `GET /api/backup/download` SQLite `VACUUM INTO` execution with a concurrency lock (`SemaphoreSlim(1, 1)`), preventing disk saturation, process freezing, and database contention from concurrent requests.
- **Container Privilege Escalation Hardening**:
  - Added `security_opt: ["no-new-privileges:true"]` to `docker-compose.yml` to prevent privilege escalation via setuid/setgid binaries inside running containers.
- **Global HTTP Security Headers Middleware**:
  - Added lightweight security headers middleware in `Program.cs` injecting `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: same-origin`, and `Content-Security-Policy` across all HTTP responses.

### Performance
- **Eliminated `recharts` Dependency & Ultra-Lightweight Native SVG Charts**:
  - Replaced the heavy `recharts` charting library with a custom, zero-dependency ObsidianUI SVG chart component (`ObsidianAreaChart.tsx`) across CPU, RAM, and Container historical metrics.
  - Removed 39 npm dependencies and reduced client bundle size by ~353 kB uncompressed (~102 kB gzipped) while adding smooth cursor scrubbing and interactive peak inspection.
- **Zero-Allocation JSON Parsing in Agent Tunnel**:
  - Replaced 64 KB heap buffer allocations and UTF-8 string conversions per telemetry ping in `AgentTunnelEndpoints.cs` with rented buffers (`ArrayPool<byte>.Shared`) and span-based zero-allocation deserialization (`JsonSerializer.Deserialize(ReadOnlySpan<byte>, ...)`).
- **Asynchronous Terminal Socket Pump & Background Session Purging**:
  - Removed unnecessary `Task.Run` ThreadPool dispatch wrappers in `ContainersEndpoints.cs` terminal loops (`PumpDockerToWsAsync`, `PumpWsToDockerAsync`) in favor of direct async execution with `Task.WhenAny`.
  - In `AuthService.cs`, eliminated fire-and-forget `Task.Run` session persistence, and wired periodic in-memory and database expired session cleanup into `MetricsRetentionWorker`.

## [1.6.1] - 2026-10-14 — ObsidianUI Shell, Sidebar & Navbar Layout Fix

### Fixed
- **ObsidianUI Core Shell, Sidebar & Navbar Layout Fix**:
  - Added missing ObsidianUI shell and navigation stylesheet classes into `src/Corvus.Web/src/index.css`: `.shell`, `.sidebar`, `.sidebar-resizer`, `.sidebar-top`, `.brand-row`, `.brand`, `.brand-mark`, `.system-selector`, `.cmd-trigger`, `.kbd`, `.nav-list`, `.nav-hover-pill`, `.nav-active-pill`, `.nav-btn`, `.nav-btn-left`, `.sidebar-footer`, `.footer-link`, `.version-row`, `.workspace`, `.header`, `.header-left`, `.page-title`, `.header-context`, `.header-actions`, and `.page-body`.
  - Resolved visual layout degradation on production deployments where Navbar and Sidebar overlapped and unstyled menu buttons clustered.
  - Added responsive layout breakpoint rules (`@media (max-width: 1023px)`) ensuring clean layout coexistence with the mobile bottom navigation bar.

## [1.6.0] - 2026-10-14 — Multi-Node Systems Cockpit, Edge Agent, RBAC, Visual Compose & Systemd Management

### Added
- **Comprehensive Architecture & Specification Documentation Sync**:
  - Fully updated and synchronized `docs/architecture.md`, `docs/architecture.tr.md`, `docs/specification.md`, `docs/specification.tr.md`, `README.md`, and `README.tr.md` in both English and Turkish for v1.6.0.
  - Documented Multi-Node Edge Agent, 3-tier RBAC (`admin`, `operator`, `viewer`), Linux Systemd unit management, Visual Compose & .env Editor, unmanaged 128-byte struct ring buffer, and 320 automated tests (291 backend + 29 frontend).
- **SSE Telemetry Streaming & 100ms Live Sync**:
  - Replaced browser HTTP polling with real-time Server-Sent Events (`GET /api/v1/systems/{id}/stream` and `/api/v1/metrics/stream`).
  - Added `useSystemMetricsStream` hook with exponential backoff and fallback capability.
- **Graceful Shutdown & Zero-Loss RAM Flush**:
  - Implemented application stopping lifetime hook in `MetricsBatchFlusherBackgroundService` to flush all uncommitted RAM telemetry points directly to disk on `SIGTERM`.
- **Role-Based Access Control (RBAC) & Viewer Role**:
  - Added database migrations `017_users_rbac_sqlite.sql` and `017_users_rbac_postgres.sql` introducing `role` column (`admin`, `operator`, `viewer`).
  - Enforced `CorvusAuthFilter` blocking mutating endpoints (`POST`, `PUT`, `DELETE`) for viewer accounts (`403 Forbidden`).
  - Added `UsersTab.tsx` user and role management interface with modal and safe state updates.
- **Visual Compose & .env Editor**:
  - Implemented `PUT /api/v1/compose/{stackName}` with lexical TAB character detection and automatic `.bak` backup creation.
  - Implemented `POST /api/v1/compose/{stackName}/deploy` executing `docker compose up -d` with streamed execution output.
  - Enhanced `ComposeConfigModal.tsx` with side-by-side YAML and .env tabs and inline feedback buttons.
- **One-Click Image Update (Pull & Recreate)**:
  - Integrated OCI registry digest comparison with container state discovery.
  - Implemented `POST /api/v1/containers/{id}/recreate` preserving host configs, mounts, and network settings with automatic rollback on failure.
  - Added matte amber "Update Available" badges and instant recreate action in Containers UI.
- **Systemd Service & Process Management**:
  - Created `ISystemdServiceClient` & `SystemdServiceClient` with strict command injection protection (`^[a-zA-Z0-9@_.-]+\.service$`) and non-Linux OS guards.
  - Added REST endpoints for listing system units, executing `start`/`stop`/`restart`, and streaming `journalctl` logs.
  - Added `SystemdUnitsTab.tsx` with search, active/failed/inactive filters, journalctl logs modal, and confirm modals.
  - Integrated Systemd tab into both Services and Systems Cockpit views.
- **Command Center & Keyboard Fast Actions (Ctrl+K)**:
  - Transformed Command Palette into an actionable command center:
    - `> restart <container>` with Undo toast support.
    - `> logs <container>` opening instant live SSE container log view.
    - `> switch <system>` seamlessly changing active cluster node.
    - `> check <service>` performing instantaneous HTTP/TCP health probe with latency feedback.
- **Frontend Test Suite (Vitest)**:
  - Configured Vitest and `@testing-library/react` in `Corvus.Web`.
  - Added unit test suites covering HTTP caching, formatting, fuzzy matching, and ObsidianUI primitives (`AnimatedNumber`, `SegmentedTabs`, `ExpandableTable`, `StatusBadge`).
- **Multi-Node Systems Cockpit & Distributed Edge Management (`/systems`)**:
  - Full end-to-end multi-server fleet management connecting disparate VPS nodes, bare-metal servers, and homelabs to a single Corvus Hub without opening inbound ports.
  - Implemented database migrations for SQLite (`016_systems_sqlite.sql`) and PostgreSQL (`016_systems_postgres.sql`) with tables: `systems`, `system_tokens`, `system_metrics_1m`, `system_metrics_1h`, and `system_containers_cache`.
  - Created `SystemTelemetryPoint` (128-byte unmanaged `readonly struct`) and `TelemetryRingBuffer` (`ITelemetryRingBuffer`) storing a 60-point circular telemetry buffer per node in RAM (~7.2 KB/node; ~360 KB total for 50 systems) with zero allocations.
  - Implemented `MetricsBatchFlusherBackgroundService` executing a 60-second transactional batch flush of 1-minute averaged metrics into `system_metrics_1m`.
  - Implemented `MetricsRetentionWorker` rolling up 1-minute metrics older than 7 days into `system_metrics_1h` and pruning hourly records older than 30 days (~2.5 MB/month per system disk footprint).
  - Implemented `SystemRepository` (`ISystemRepository`), `SystemMetricRepository` (`ISystemMetricRepository`), and `SystemStatusService` (`ISystemStatusService`) with compile-time Dapper.AOT and .NET 9 Native AOT source-generated JSON serialization context.
  - Added full test suite `MultiNodePhase1Tests.cs` bringing test count to 252/252 passing.
- **Multi-Node Systems Phase 2: Hub Backend Services & Systems API Endpoints**:
  - Implemented `SystemAuthService` (`ISystemAuthService`) generating cryptographically secure 32-byte node tokens (`crv_node_live_...`), SHA-256 storage, constant-time `FixedTimeEquals` validation, and instant revocation.
  - Implemented `SystemTunnelManager` (`ISystemTunnelManager`) maintaining active WebSocket tunnels, correlation-tracked Docker RPC requests (`docker_req` / `docker_res`), and binary PTY routing.
  - Implemented `SystemWatchdogService` monitoring node heartbeats every 5 seconds (online <=10s, degraded <=30s, offline >30s).
  - Implemented `SystemsEndpoints` mapped under `/api/v1/systems/*` (status, list with RAM telemetry, registration, details, deletion, token rotation, metrics ranges, and remote container start/stop/restart/logs).
  - Implemented `AgentTunnelEndpoints` at `/api/v1/agent/tunnel` handling outbound TLS/WSS handshakes and real-time telemetry frame ingestion.
  - Added comprehensive `MultiNodePhase2Tests.cs` test suite bringing total green tests to 254/254.
- **Multi-Node Systems Phase 3: Corvus Agent Edge Client**:
  - Built standalone, zero-reflection .NET 9 Native AOT edge agent (`src/Corvus.Agent/`) with sub-10 MB RAM footprint.
  - Implemented `SystemMetricCollector` collecting CPU, RAM, Disk, Network I/O and Linux Load Averages directly via `/proc/stat`, `/proc/meminfo`, `/proc/net/dev`, and `/proc/loadavg` with cross-platform fallbacks.
  - Implemented `AgentDockerClient` querying local Docker Engine API over `/var/run/docker.sock` Unix Domain Sockets for container status discovery and executing remote RPC actions (`start`, `stop`, `restart`, `logs`).
  - Implemented `AgentTunnelClient` with outbound TLS/WSS connections, 3-second telemetry streaming, and exponential backoff reconnection with $\pm 500\text{ms}$ jitter ($2\text{s} \to 60\text{s}$).
  - Provided `Dockerfile.agent` creating a minimal distroless container image (`ghcr.io/corvus/agent:latest`).
  - Added unit test suite `MultiNodePhase3Tests.cs` bringing test count to 256/256 passing.
- **Multi-Node Systems Phase 4 & 5: Systems UI Cockpit, Architecture & Verification**:
  - Implemented modular systems frontend under `src/Corvus.Web/src/pages/Systems/`: `SystemsHeader.tsx`, `SystemsKpis.tsx`, `SystemsFilterBar.tsx`, `SystemRow.tsx`, `SystemsEmptyState.tsx`, `SystemsEngineBadge.tsx`, `AddSystemSheet.tsx`, `SystemDetailModal.tsx`, and state hook `useSystemsPageState.ts`.
  - Added dedicated API client module `src/Corvus.Web/src/api/systems.ts` and utility helpers `src/Corvus.Web/src/utils/systemsUtils.ts` (byte formatting, status themes, 1-line agent run script generation).
  - Wired Systems cockpit into `Sidebar.tsx`, `AppRouter.tsx`, and `App.tsx` with code-splitting, zero-lag route transition, and full i18n synchronization (`tr.ts` and `en.ts`).
  - Verified and passed all 256/256 backend xUnit test suites and 100% clean production Vite frontend build.


### Fixed
- **Repository Hygiene & Local Mockups .gitignore**:
  - Excluded `Yeni Tasarımlar/` directory containing local UX mockups and design prototypes from git tracking via `.gitignore` and untracked it from the git index cache to keep remote repository clean while preserving local files.
- Fixed command palette fuzzy scoring ranking exact prefix matches and commands at the top.
- Fixed non-Linux fallback behavior for journalctl log queries.
- **ObsidianUI Design System & Motion Engine Infrastructure (Phases 1-4)**:
  - Implemented ObsidianUI design tokens in `index.css`: Greyish Cloud White (`--cloud-100`..`--cloud-500`), matte obsidian surfaces (`--bg-canvas`..`--bg-active`), 1px hairline borders (`--border-hairline`), and zero-gradient / zero-glow principles.
  - Built motion design system in `src/lib/motion.ts`: Spring physics, stagger tokens, runtime motion scale controller (1x, 0.35x Slow-Mo, Instant), and Dark/Light theme mode manager.
  - Created reusable motion primitives: `MotionStage.tsx` (`<PageStage>`, `<MotionItem staggerIndex={n}>`), `AnimatedNumber.tsx` (`useAnimatedNumber` with cubic-out RAF interpolation), and `AnimatedBar.tsx` (4px spring-filled progress bar).
  - Built modular core UI component library under `src/components/ui/`: `Card.tsx`, `KpiCard.tsx`, `KpiRow.tsx`, `QuietBanner.tsx`, `AlertStrip.tsx`, `SegmentedTabs.tsx`, `Button.tsx` (tactile scale 0.96 & inline spinner morph), `StatusBadge.tsx`, `StatusDot.tsx`, `ExpandableTable.tsx` (accordion drawer rows), `FloatingBulkBar.tsx`, `UptimeStrip.tsx`, and upgraded Sonner-style `Toast.tsx` with 2.8s melting progress bar and undo support.
  - Overhauled application shell with `Sidebar.tsx` (draggable 184px-320px resizer, gliding hover pill & sliding active pill, system switcher) and `Header.tsx` (page context, motion speed tabs, theme toggle, refresh).
- **System Action Dropdown Menu Clipping & Portal Positioning**:
  - Re-architected `SystemActionMenu.tsx` to render via React Portal (`createPortal(..., document.body)`), completely eliminating clipping caused by table `overflow-x-auto` and card container borders.
  - Implemented dynamic boundary detection calculating available screen height below the trigger button: automatically flips menu to open upwards when near the bottom of the table or viewport.
  - Added listeners to automatically dismiss dropdown on scroll, window resize, ESC key, or backdrop click.
- **Modal Entrance Animation & Reusable Modal Architecture**:
  - Implemented subtle, physics-based modal entrance animations in `index.css`: `@keyframes modal-backdrop-in` (180ms fade-in) and `@keyframes modal-card-in` (220ms `cubic-bezier(0.16, 1, 0.3, 1)` scale `0.96 -> 1` and `translateY(8px -> 0)`), resolving abrupt modal popups.
  - Created modular `Modal.tsx` in `src/Corvus.Web/src/components/ui/` featuring backdrop click dismiss, ESC keydown listener, body scroll lock management, and standard ARIA accessibility attributes.
  - Upgraded modal dialogs (`EditSystemModal`, `DeleteSystemModal`, `AddServiceModal`, `EditServiceModal`, `CommandPaletteModal`) with `.animate-modal-backdrop` and `.animate-modal-card`.
  - Maintained accessibility through existing `@media (prefers-reduced-motion: reduce)` overriding animation duration to 0.01ms.
- **Systems Page Layout Expansion & Column View Menu (Mockup Alignment)**:
  - Redesigned the Systems cockpit (`/systems`) to faithfully match the spacious HTML mockup: card wrapper with `bg-[#12131e] border-[#242637] rounded-3xl p-6 sm:p-7`, 30px title with node count badge, unified filter search, and refresh trigger.
  - Implemented modular `SystemsColumnsMenu.tsx` providing a "Görüntüle" / "View" column toggle dropdown enabling users to customize visibility for optional metrics (GPU, Temp, Battery, WiFi, Services, Updates) persisted in `localStorage`.
  - Upgraded table layout with `SystemsTable.tsx` featuring full SVG header icons, sort indicators, monospace meter progress bars (`<b>%{percent}</b> <bar><i /></bar> <em>{used}</em>`), host tags (`#7c7cff`), and non-propagating action menus.
  - Expanded `AppLayout.tsx` standalone container max width to `max-w-[1500px]` matching the 1500px `.wrap` grid specification.
- **System Action Dropdown Menu & Node Lifecycle Management**:
  - Implemented modular `SystemActionMenu.tsx` providing comprehensive node operations: Edit system (name & tags), Pause/Resume monitoring, Copy system name, Copy hostname/IP, and Delete node.
  - Implemented `EditSystemModal.tsx` backed by new `PUT /api/v1/systems/{id}` endpoint and compile-time Native AOT serialization context.
  - Implemented `DeleteSystemModal.tsx` confirmation dialog for securely decommissioning nodes via `DELETE /api/v1/systems/{id}`.
  - Replaced misleading `%0.0` CPU and `0 B` RAM/Disk values on `pending` (awaiting agent) and `paused` systems with dedicated badges (`Awaiting Agent` / `Paused`) and clean `-` placeholders, strictly adhering to real-data zero-dummy integrity rules.
- **Navbar & Sidebar Layout Deconfliction & Single Source of Truth**:
  - Resolved height and position overlapping between `Navbar.tsx` and `Sidebar.tsx`; `Sidebar` now strictly mounts below the persistent header (`top-16`, `h-[calc(100vh-4rem)]`, `z-30`).
  - Removed duplicate brand header and logo from `Sidebar.tsx`; unified the responsive sidebar toggle (`PanelLeftOpen` / `PanelLeftClose`) into `Navbar.tsx`.
  - Consolidated user profile, logout, and language switching exclusively into the persistent top `Navbar.tsx`.
- **Terminology & Button Polish ("Filo" and "+ +" Fixes)**:
  - Completely eradicated the unwanted "Filo" / "Fleet" terminology from UI headers, breadcrumbs, and localization strings, adopting clean industry-standard "Sistemler" / "Systems".
  - Fixed the duplicate `+ + Add System` icon/label bug in `SystemsPage` and i18n files (`tr.ts`, `en.ts`).
- **Responsive Mobile Bottom Bar Viewport Pinning**:
  - Lifted `BottomNav.tsx` out of nested layout flex containers directly into root layout with `fixed inset-x-2.5 bottom-[max(0.75rem,env(safe-area-inset-bottom))] z-50`, ensuring it remains permanently pinned to the bottom of the viewport on mobile devices.
  - Added bottom padding `pb-32` on main layout container to prevent mobile bottom bar overlapping interactive content.
- **System Selection Dashboard Loading & Active Context Cache Partitioning**:
  - Fixed dashboard not loading immediately when entering a node from the systems table by invoking `invalidateCache()` and dispatching `corvus_active_system_changed` on system selection.
  - Added event listener in `DashboardPage` to immediately trigger a fresh fetch when the active node changes.
  - Partitioned `fetchCachedJson` keys in `http.ts` by active system ID (`${activeSystemId}:${url}`) and attached `X-System-Id` request header, preventing cross-host cache contamination.
- **Navbar & Sidebar Layout Deconfliction & Profile Route Isolation**:
  - Eliminated sidebar and mobile nav interference on the Profile page (`/profile`); profile management now renders in full-width standalone layout under the persistent top navbar just like the Fleet view.
  - Removed duplicate profile card and language toggle from the Sidebar footer, keeping user profile, logout, and language switching unified exclusively in the top navigation bar.
- **Persistent Global Navbar & Scaled Corvus Design Hierarchy**:
  - Unified header architecture with a persistent top bar (`Navbar.tsx`) permanently active across all views (both Fleet `/` and intra-node views like Dashboard, Containers, Services).
  - Preserved continuous page flow: The top bar never disappears; entering a node seamlessly mounts the left sidebar (`Sidebar.tsx`) beneath the header.
  - Profile is now rendered as a first-class route (`/profile`) accessible directly from the top navigation bar with clean URL mapping.
  - Scaled up the Systems fleet section to match standard Corvus Midnight v2 proportions (`max-w-[1400px]`, `PageHeader`, `rounded-3xl`, larger row paddings, and higher progress bars).
- **Fleet Welcome Screen Layout Isolation & Return Breadcrumb**:
  - Removed "Systems" from the active node's sidebar (`Sidebar.tsx`) and mobile bottom bar (`BottomNav.tsx`), placing an intuitive breadcrumb return link (`← All Systems [/]`) at the top of the node sidebar to navigate back to the root fleet cockpit.
  - Eradicated synthetic disk alert thresholds (`SystemsAlertBanner.tsx`) that flagged local disk usage without user-configured alarm rules.
- **Direct Corvus Cockpit Transition on Server Selection**:
  - Completely deleted the redundant, separate detail view (`SystemDetailPageView.tsx`) and unnecessary engine badge (`SystemsEngineBadge.tsx`).
  - Clicking any server in the fleet table now smoothly transitions directly into the full, authentic Corvus cockpit (`Dashboard`, `Services`, `Containers`, `Metrics`, `Uptime`, `Settings`) with the primary sidebar active.
  - Added user management / profile shortcut to the fleet top navigation bar (`SystemsNavbar.tsx`), granting direct access to global user settings.
  - Host-specific configurations (Docker daemon, system retention) remain inside the selected server's native Settings page.
- **Systems Fleet Polish, Full i18n & Error Handling**:
  - Eliminated `TypeError: Cannot read properties of undefined (reading 'toFixed')` runtime crash in `SystemDetailPageView.tsx` by introducing complete null-safety guards across all metrics, CPU percentages, and load average calculations.
  - Hardened `ChunkErrorBoundary` in `App.tsx` to strictly distinguish between dynamic chunk loading errors and general React component runtime exceptions, preventing false "New Version Detected" reload loops.
  - Replaced all hardcoded Turkish/English strings across `SystemsNavbar.tsx`, `SystemsTable.tsx`, `SystemsAlertBanner.tsx`, `SystemDetailPageView.tsx`, and `Systems/index.tsx` with unified, strongly-typed i18n keys (`en.ts` and `tr.ts`).
  - Powered the fleet table with real live load averages and network throughput directly from backend `SystemSummaryDto` and `TelemetryRingBuffer`, eliminating all mock/dummy values.
  - Activated real `Ctrl+K` keyboard shortcut autofocus on the systems search input and removed clutter/pulsing animations and non-functional buttons.
  - Removed confusing database buffer badge (`SystemsEngineBadge`) from the fleet view per UX feedback.
- **Systems Cockpit 2-Layer Fleet Navigation & Standalone Landing View**:
  - Implemented the 2-layer fleet architecture inspired by modern minimalist server monitors:
    - **Layer 1 (Landing Fleet Screen):** Rendered completely full-screen without desktop sidebars or bottom navigation (`AppLayout.tsx`). Features `SystemsNavbar.tsx` (Corvus logo, fleet badge, Ctrl+K search, actions, and `+ Sistem ekle`), an active threshold alert banner (`SystemsAlertBanner.tsx`), and a rich horizontal fleet metrics table (`SystemsTable.tsx`) displaying status, CPU %, RAM %, Disk %, Load Averages, Network throughput, and active container tallies.
    - **Layer 2 (Dedicated System Detail View):** Clicking any system in the fleet smoothly transitions to `SystemDetailPageView.tsx` with top system metadata, time range selector (`live`, `1h`, `24h`, `7d`, `30d`), and dedicated tabs (Core/CPU/RAM, Network, Storage, Containers, Security) with a 1-click back button to the fleet.
  - Automatically registered and bridged the Corvus Hub host server (`local-host`) into the circular telemetry ring buffer and database with live CPU, RAM, Disk, and local Docker container caching.
  - Fixed chunk error boundary re-render issue when navigating into node details.
- **React Hook Lifecycle Consistency (`App.tsx`)**:
  - Relocated the command palette `useCommandPalette` / `fetchCommandItems` effect hook to the component top-level before conditional early returns (`authLoading`, `authStatus`). Resolves production React error #310 ("Rendered more hooks than during the previous render") which caused a black screen after user login.

### Security
- **Session Cookie Secure Transport Policy (`AuthEndpoints.cs`)**:
  - Explicitly bound session cookies (`corvus_session`) to `Secure = true` when served over HTTPS or behind TLS-terminating reverse proxies (`X-Forwarded-Proto: https`). Eliminates CWE-319/CWE-614 cleartext token interception vulnerabilities while preserving local HTTP homelab usability.
- **Log Forging & CRLF Injection Prevention (`SecuritySanitizer.cs`)**:
  - Implemented `SecuritySanitizer.SanitizeLog` across all Docker, Compose, and Webhook controller endpoints to strip newline control characters (`\r`, `\n`) from external parameters. Protects log integrity against CWE-117 log injection and audit log poisoning.

### Refactored
- **Clean Dashboard Architecture & Visual Clarity**:
  - Restored the unified, spacious Midnight v2 dashboard layout as the sole and definitive overview, purging experimental nested layout partitions to preserve optimal readability and performance.
  - Zero hardcoded UI strings: 100% internationalized via `useI18n` with synchronized dictionaries in both `tr.ts` and `en.ts`.
- **Backend Model Enrichment (`DockerModels.cs`)**:
  - Exposed `NetworkSettings` (`DockerNetworkSettings`) in `DockerContainerInfo` and `DockerContainerDto` so Docker network names are serialized directly to the web client.

## [1.5.30] - 2026-10-10

### Refactored
- **Docker Client Architecture & Socket Transport Decoupling**:
  - Extracted core Unix Domain Socket and Windows Named Pipe transport into `DockerHttpTransport.cs` (`IDockerHttpTransport`).
  - Modularized specialized sub-clients under `Corvus.Api.Services.Docker`: `DockerContainerClient.cs`, `DockerImageClient.cs`, `DockerVolumeClient.cs`, `DockerSystemClient.cs`, and `DockerExecClient.cs`.
  - Transformed monolithic 865-line `DockerHttpClient.cs` into a clean, lightweight orchestrator facade with zero breaking changes.
- **Containers Page State & Polling Extraction**:
  - Decoupled polling intervals, visibility listeners, SSE event dispatching, optimistic container actions, and complex tag/state filtering from `Containers/index.tsx` into a dedicated `useContainersPageState.ts` custom hook.
- **Multi-Channel Notification Architecture Decoupling**:
  - Extracted individual notification channel senders (`DiscordChannelSender`, `TelegramChannelSender`, `SlackChannelSender`, `SmtpChannelSender`, `NtfyChannelSender`, `WebhookChannelSender`) under `Corvus.Api.Services.Notifications`.
  - Added dedicated SSRF protection validator (`NotificationSecurity.cs`) and bilingual alert template formatter (`NotificationMessageFormatter.cs`).
  - Slimmed down `NotificationService.cs` from ~980 lines to a clean orchestrator facade with 100% backward compatibility for all test suites.
- **Uptime Monitoring Protocol Separation**:
  - Modularized protocol probes into specialized standalone checkers under `Corvus.Api.Services.Uptime.Checkers`: `HttpProtocolChecker`, `TcpProtocolChecker`, `PingProtocolChecker`, and `NetworkAddressResolver`.
  - Decoupled container gateway loopback address translation and TLS certificate extraction from the main scheduler loop in `UptimeCheckerService.cs`.
- **Frontend Core Architecture & Routing Extraction**:
  - Extracted route parsing, history synchronization, and deep-link query navigation into `useAppNavigation.ts` hook.
  - Decoupled page switching and fallback rendering into dedicated `AppRouter.tsx` layout component.

### Added
- **Global Command Palette (`Ctrl+K` / `Cmd+K`) & Keyboard Navigation**:
  - **Fuzzy Search Algorithm (`fuzzySearch.ts`)**: Zero-dependency, lightweight character sequencing and fuzzy matching for fast keyboard filtering.
  - **Modular Command Palette Modal (`CommandPaletteModal.tsx`, `useCommandPalette.ts`, `commandItems.ts`)**: Instant launcher providing keyboard navigation (`↑`/`↓`/`Enter`), quick access to Pages, Container Actions, Live Logs, Interactive Web Terminals, and System Metrics.
  - **Sidebar Quick Search Launcher (`Sidebar.tsx`)**: Prominent search bar in desktop and mobile layouts triggering the command palette with a single click.
- **Micro-Animations & Smooth Layout Transitions**:
  - **Fluid Page Transitions (`PageTransition.tsx`)**: Subtle 150ms opacity and translateY fade transitions on route changes honoring `prefers-reduced-motion`.
  - **Dynamic Number Counter Interpolation (`useAnimatedNumber.ts`)**: Eased numeric counter transitions for live metrics and telemetry gauges.
  - **Skeleton Loading Placeholders (`Skeleton.tsx`)**: Shimmer placeholder states for tables and cards replacing jarring full-page spinners.
- **Proactive Metric Threshold Alerting Engine (Phase 9)**:
  - **SQLite Alert Rules Migration (`014_alert_rules.sql`)**: Persistent storage for user-defined CPU, RAM, and Disk threshold rules with configurable evaluation duration and anti-spam cooldown periods.
  - **Dapper Repository & Native AOT Models (`AlertRuleRepository.cs`, `AlertRule.cs`, `CorvusJsonSerializerContext.cs`)**: High-performance data access layer with zero runtime reflection.
  - **Background Sliding Window Evaluator (`ThresholdEvaluatorService.cs`)**: Continuous background monitor evaluating telemetry metrics, tracking violation durations, and preventing flapping alert fatigue.
  - **Multi-Channel Alert Dispatcher (`NotificationService.cs`)**: Real-time threshold breach and resolved notifications across Discord, Telegram, Slack, SMTP, Ntfy, and generic Webhooks.
  - **REST Management Endpoints (`AlertRulesEndpoints.cs`)**: Full CRUD API (`/api/alerts/rules`) protected by `RequireAdmin`.
  - **Activity Log & Audit Timeline (Phase 10)**:
    - **SQLite Activity Logs Migration (`015_activity_logs.sql`)**: Structured logging of container lifecycle operations, system alerts, and administrative actions with indexed timestamps and categories.
    - **Non-Blocking Channel Pipeline (`ActivityLogService.cs`, `ActivityLogRepository.cs`)**: High-performance buffered write queue using `System.Threading.Channels` ensuring zero latency impact on API requests.
    - **Native AOT DTOs & Serialization (`ActivityLogEntry.cs`, `CorvusJsonSerializerContext.cs`)**: End-to-end reflection-free data structures.
    - **Audit Log Endpoints (`ActivityLogEndpoints.cs`)**: Paginated and filterable REST API (`/api/activity-logs`) with automated retention cleanup.
    - **Activity Timeline Dashboard (`ActivityTimeline/index.tsx`, `ActivityTimelineItem.tsx`, `ActivityTimelineFilter.tsx`)**: Chronological event stream with category badges, actor details, and quick filter chips.
  - **Docker Volume & Image Hygiene Inspection (Phase 11)**:
    - **Dry-Run Two-Stage System Hygiene**: Full disk analysis (`GET /api/containers/system-df`) paired with selective pruning (`POST /api/containers/prune/selective`).
    - **Keyboard Prune Launcher**: Direct invocation of system hygiene via the Command Palette (`action-prune`) and query action routing (`/containers?action=prune`).

## [1.5.28] - 2026-10-10

### Fixed
- **Container Inspect Data Normalization & Field Restoration**:
  - **Case-Insensitive Safe Data Accessor (`inspectHelpers.ts`)**: Resolved Docker daemon PascalCase (`Config`, `NetworkSettings`, `PortBindings`, `Mounts`) vs client-side camelCase (`config`, `networkSettings`, `mounts`) property mapping. Environment variables, published ports, connected Docker networks, and storage volume mounts now display accurately on `/containers/:id`.
  - **Graceful State & Health Mapping**: Added fallback parsers for runtime execution configuration, working directory, entrypoints, and container health probes.
- **Fluid Row-Click Navigation & Quick Actions Toolbar**:
  - **Whole-Row Direct Click Navigation (`ContainerRow.tsx`)**: Replaced 3-dots menu friction with full-row clickability featuring subtle micro-interaction transitions (`hover:bg-white/[0.08] active:scale-[0.998] transition-all`), navigating straight into `/containers/:id`.
  - **In-Row Quick Actions Toolbar (`ContainerQuickActions.tsx`)**: Added compact 1-click icon buttons directly onto container table rows for instant navigation into Live Logs (`FileText`), Container Overview (`Info`), Telemetry & Resource Limits (`Activity`), and Web Terminal (`Terminal`).
  - **Clickable Published Ports (`ContainerRow.tsx`)**: Exposed external published ports (`p.PublicPort ? host:port ↗`) as direct anchor links opening in a new browser tab with event bubbling isolation.
  - **Deep-Linked Tab Query Navigation (`App.tsx`, `Containers/index.tsx`, `ContainerDetail/index.tsx`)**: Enabled `?tab=` query parameter support so clicking Quick Action icons routes straight into the target tab.
- **OCI Registry Image Sentinel & Digest Tracking**:
  - **Zero-Payload Manifest Inspection (`OciRegistryClient.cs`)**: Implemented zero-byte HEAD requests to `/v2/{repo}/manifests/{tag}` against Docker Hub, GitHub Container Registry (GHCR), and Quay without downloading heavy image layers.
  - **Docker Engine Layer Comparison (`DockerHttpClient.cs`, `DockerService.cs`)**: Extracts container RepoDigests and compares SHA256 digests against remote OCI manifests.
  - **One-Click Safe Recreate (`ContainersEndpoints.cs`)**: Added `POST /api/containers/{id}/recreate` (`RequireAdmin`) to automatically pull the upstream image, stop the old container, recreate it with identical configuration, and launch it seamlessly.
  - **Visual Update Indicator (`ImageUpdateModal.tsx`, `ContainerRow.tsx`, `ContainerList.tsx`, `ContainerDetailHeader.tsx`)**: Displays an amber "Update Available" badge across fleet table rows, cards, and detail headers with a dedicated modal showing local vs remote digest hashes and 1-click update.
- **Docker Compose YAML Inspector & Safe In-Place Editor**:
  - **Path-Traversal Protected YAML Service (`ComposeFileService.cs`, `ComposeEndpoints.cs`)**: Securely resolves Compose configuration files (`compose.yaml`, `docker-compose.yml`) via container labels. Strictly blocks directory traversal (`..`) attempts.
  - **Automatic `.bak` Backup Preservation**: Generates an automatic timestamped or `.bak` copy before committing any file updates to disk.
  - **Modular In-Browser Editor (`ComposeConfigModal.tsx`, `ComposeStackGroup.tsx`)**: Lightweight YAML editor with monospace formatting, line count indicator, file size badges, and "Save & Restart Stack" action.
- **Event-Driven Auto-Healing & Inbound Deploy Webhooks**:
  - **Loop-Guarded Container Auto-Recovery (`AutoHealingService.cs`, `ContainerDiscoveryService.cs`)**: Automatically revives crashed containers when abnormal exit codes are detected, guarded by a thread-safe sliding window algorithm (max 2 restarts within 15 minutes) to prevent infinite flapping storms.
  - **Instant Multi-Channel Auto-Heal Alerts (`NotificationService.cs`)**: Dispatches recovery notifications across Discord, Telegram, Slack, SMTP, Ntfy, and Webhooks upon successful auto-restart.
  - **Constant-Time Inbound Deploy Webhook (`DeployWebhookEndpoints.cs`)**: Added `POST /api/hooks/deploy/{token}` with cryptographic constant-time token verification (`CryptographicOperations.FixedTimeEquals`) to prevent timing side-channel attacks for CI/CD pipelines.
  - **Deploy Token Management UI (`GeneralSettingsTab.tsx`)**: Interface for generating, revealing, and managing secure deploy webhook tokens.
- **Container Detail Architecture & Navigation Overhaul**:
  - **Dedicated Full-Page Container Dashboard (`/containers/:id`)**: Replaced the constrained inspect popup dialog (`ContainerDetailModal`) with a full-screen, URL-addressable container diagnostic and telemetry page. Users can now directly bookmark, reload, and share container URLs (`/containers/{id}`).
  - **Historical Telemetry Time-Series Charts (`ContainerHistoricalCharts.tsx`)**: Embedded responsive Area charts rendering real-time CPU % load and memory usage trends with dynamic color degradation, custom tooltips, and memory limit context.
  - **Docker Compose Stack Bulk Actions (`ComposeStackGroup.tsx`, `GroupSection.tsx`)**: Added Restart Stack, Start Stack, and Stop Stack bulk lifecycle buttons directly onto Compose project group headers.
  - **Container Health & Crash-Loop Alerting (`ContainerDiscoveryService.cs`, `NotificationService.cs`)**: Automatic detection of running-to-exited container state transitions with non-zero exit codes (ExitCode != 0, OOMKilled, runtime faults).
- **Container In-Browser Terminal & Stream Interactivity**:
  - **Dynamic Exec Handshake Length (`DockerHttpClient.cs`)**: Replaced hardcoded byte lengths with dynamic UTF-8 calculations for Docker exec upgrade requests.
  - **Immediate Stdin Stream Flushing (`ContainersEndpoints.cs`)**: Added immediate `FlushAsync` calls on stdin streams preventing buffered typing lag.
  - **Universal Shell Prioritization (`ContainersEndpoints.cs`)**: Prioritizes POSIX `/bin/sh` over `/bin/bash` ensuring 100% compatibility across Alpine, BusyBox, and minimal containers.

### Changed
- **Documentation & Open Source Showcase Modernization**:
  - **10-Second Quick Start Promotion**: Elevated the verified single-line `docker run` command and streamlined `compose.yaml` to the immediate top of `README.md` and `README.tr.md`.
  - **The Native AOT Engineering Advantage**: Detailed the zero-CLR, Workstation GC, memory trimming, and embedded SQLite WAL runtime mechanics.
  - **Inspirations & Credits**: Formally credited open-source inspirations adhering to project credit ethics.
  - **Comprehensive Architecture & Specification Documentation Sync**: Fully synchronized `README.md`, `README.tr.md`, `docs/architecture.md`, `docs/architecture.tr.md`, `docs/specification.md`, `docs/specification.tr.md`, `docs/ROADMAP.md`, and `docs/ROADMAP.tr.md` reflecting Phase 6, Phase 7, and Phase 8 roadmap plans.

---

## [1.5.27] - 2026-10-05

### Fixed
- **Container Action Sheet Streamlining**:
  - **Action Menu Simplification (`ContainerActionSheet.tsx`)**: Removed "Container details" and "Resource limits & telemetry" actions from the quick bottom sheet to align 1:1 with the clean HTML reference menu, keeping the sheet focused on logs, terminal, tagging, and container lifecycle operations (start/stop/pause/restart).
- **Architecture Roadmap Alignment**:
  - **Dedicated Container Detail & Telemetry Page (`/containers/:id`)**: Logged Phase 6 (Ticket 6.1) in project architecture roadmaps (`ROADMAP.md`, `ROADMAP.tr.md`) to transition container deep inspection and resource management from pop-up dialogs to a dedicated full-screen dashboard page (`/containers/:id`).

---

## [1.5.26] - 2026-10-05

### Fixed
- **Container Resource Limits & Live Telemetry Enhancement**:
  - **Real-Time Telemetry & Performance Gauges (`ContainerResourcesTab.tsx`)**: Transformed the previously static resource limits tab into an active telemetry dashboard. Integrated real-time CPU utilization (%), memory consumption (MB/GB and %), configured core/RAM limits, dynamic adaptive progress bars (emerald / amber / rose), and live network I/O (Rx/Tx) traffic metrics with a 2.5-second polling cycle.
  - **Host Hardware Context & Docker Compose Persistence Awareness**: Provided real-time comparisons between container cgroup limits and physical host RAM/CPU capacity. Added intelligent Docker Compose stack detection with informative guidance on persistent limits via `deploy.resources.limits`.
  - **Deep-Tab Routing & Sheet Action Decoupling (`ContainerActionSheet.tsx` & `ContainerDetailModal.tsx`)**: Upgraded container action sheet with explicit "Container details" (overview) and "Resource limits & telemetry" actions with seamless `initialTab` deep-linking.

---

## [1.5.25] - 2026-10-05

### Fixed
- **Full Midnight v2 Modernization & Legacy Design System Purge**:
  - **Uptime Monitoring Overhaul**: Modernized Push Monitors (`PushMonitorsTab.tsx`), Add Snitch modal (`AddSnitchModal.tsx`), Incidents / Announcements tab (`IncidentsTab.tsx`), Add Incident dialog (`AddIncidentModal.tsx`), Ping Uptime tab (`PingUptimeTab.tsx`), Recent Checks monitor table (`UptimeRecentChecks.tsx`), and Uptime helper dialogs (`DisableUptimeDialog`, `EnableUptimeModal`, `DiscoveredServicesSection`) to Midnight v2 `sheet-glass` and `surface` design standards.
  - **Services & Modals Modernization**: Upgraded manual service creation (`AddServiceModal.tsx`), advanced health-check configuration (`AdvancedCheckOptions.tsx`), service edit dialog (`EditServiceModal.tsx`), initial registration prompt (`RegistrationPromptModal.tsx`), and empty state card (`ServicesEmptyState.tsx`) with rounded input tokens, active segment controls, and Midnight v2 action buttons.
  - **Settings & Notification Channels Overhaul**: Upgraded Notification channel tabs and all 6 alert channel panels (Discord, Telegram, Slack, Webhook, SMTP Email, Ntfy) along with Flapping Protection card and notification event filters to Midnight v2 aesthetics. Modernized Backup tab (`BackupSettingsTab.tsx`) with dark monospace snippet preview and copy buttons.
  - **Dead Code Purge**: Removed 6 obsolete, unused legacy dashboard widgets (`ActiveContainersWidget`, `AttentionRequiredCard`, `OperationsWidget`, `QuickServicesGrid`, `SystemKpiStrip`, `SystemPulseHero`), eliminating dead code and updating architecture docs.
  - **Zero-Tolerance Legacy Palette Hex Purge**: Cleaned all lingering legacy hex colors (`#1a1d29`, `#0f1117`, `#2a2e3f`, etc.) across `App.tsx`, `LanguageSwitch.tsx`, `TagFilterBar.tsx`, `TagInput.tsx`, `GroupSection.tsx`, and `ContainerActionButtons.tsx`.

---

## [1.5.24] - 2026-10-05

### Fixed
- **1:1 HTML Reference Bottom Sheet Alignment (`Corvus – Konteynerler.html`)**:
  - **Fluid Drawer Physics (`Sheet.tsx`)**: Replaced static Tailwind pop-in fade with the exact `transition: transform 0.5s cubic-bezier(0.22, 1, 0.36, 1)` sliding physics from `translate(-50%, 105%)` to `translate(-50%, 0)`.
  - **Viewport Flush & Compact Width**: Pinned sheet directly to `bottom: 0` with `w-[min(100%, 460px)]` and `rounded-t-[28px]`, eliminating floating gap margins on desktop viewports.
  - **Sleek Single-Column Menu (`ContainerActionSheet.tsx`)**: Replaced bulky 2-column cards and descriptions with the exact `.mi` vertical action list from the HTML prototype (Loglar, Terminal, Kaynak sınırları, Etiket ekle, Yeniden Başlat, Duraklat/Devam ettir, Durdur/Başlat).

---

## [1.5.23] - 2026-10-05

### Fixed
- **Container Action Sheet & Modal Architecture Overhaul**:
  - **True Bottom Action Drawer (`Sheet.tsx` & `ContainerActionSheet.tsx`)**: Replaced the desktop-centered pop-up modal with an elegant, responsive bottom sheet drawer across all viewports. Features a smooth drag handle indicator, container status Pill header with image badge, and cleanly categorized two-tier action cards (*Inspection & Dev Tools* and *Lifecycle Actions*).
  - **Midnight v2 Modal Redesign**: Modernized all container-related dialogs to eliminate legacy hardcoded `#1a1d29` and `slate-*` palettes:
    - **Container Logs Modal (`ContainerLogsModal.tsx`)**: Glass backdrop (`sheet-glass rounded-[28px] border-white/10`), live SSE indicator pulse, modernized search filter, and monospace log viewer.
    - **Container Web Terminal (`ContainerTerminalModal.tsx`)**: Midnight v2 shell selector, connection status pill, and full-screen controls.
    - **Container Tags Modal (`ContainerTagsModal.tsx`)**: Streamlined tag management modal with unified input and action buttons.
    - **Container Detail & Live Config (`ContainerDetailModal.tsx`)**: Elevated 5-tab dialog with active tab indicators, and modernized sub-tabs (`ContainerOverviewTab`, `ContainerEnvTab`, `ContainerNetworkingTab`, `ContainerStorageTab`, `ContainerResourcesTab`).
    - **Safe System Prune Modal (`SystemPruneModal.tsx`)**: Overhauled disk audit dialog, dry-run tables (`PruneContainersTable`, `PruneImagesTable`, `PruneVolumesTable`, `PruneBuildCacheCard`), and selective prune action footer.

---

## [1.5.22] - 2026-10-05

### Fixed
- **Resilient & Privacy-Hardened Deploy Webhook**: Added a 3-attempt exponential retry loop with 10-second sleep intervals and 15-second connect timeout to `ci.yml` and `release.yml`. Response output is directed to `/dev/null` and only the numeric HTTP status is evaluated/logged, preventing server diagnostic bodies or internal paths from leaking into open-source public logs.

---

## [1.5.21] - 2026-10-04

### Added
- **Midnight v2 Unified Frontend Design System**:
  - **Shared Design Tokens & Utilities**: Integrated `#0d0e15` backdrop, `surface` cards (`rgba(27,29,42,0.9)`), single accent `#d5d5dc` indicator, and semantic status colors (`ok`: `#34d399`, `warn`: `#fbbf24`, `err`: `#f87171`, `neutral-bar`: `rgba(213,213,220,0.55)`). Added `@utility surface`, `@utility glass`, `@utility sheet-glass`, and animations (`animate-rv`, `animate-dot-pulse`).
  - **Modular UI Component Library (`src/components/ui/`)**: Built reusable, type-safe components: `Button`, `Pill`, `ProgressBar`, `StatTile`, `SearchInput`, `FilterChip`, `TagChip`, `Segment`, `Sheet`, `Toast` (with `ToastProvider` & `useToast`), `EmptyState`, `SslBadge`, `HistoryBars`.
  - **Unified Collapsible Layout (`AppLayout.tsx`)**: Replaced fragmented inline containers with a centralized layout supporting collapsible sidebar with persistent state in `localStorage`, floating Corvus logo trigger button, and responsive bottom bar.
  - **Dashboard Modernization**: Redesigned KPI cards with `StatTile`, memory badge, `AttentionAlerts` for degraded/critical containers and expiring SSLs, top RAM usage container bars, and 24h event timeline.
  - **Services & Containers Modernization**: Updated service cards, group headers, and container list/stack views with single-color threshold indicators, `SearchInput`, `FilterChip`, and `ContainerActionSheet`.
  - **System Metrics Overhaul**: Converted Recharts area charts to strictly threshold-driven single colors (eliminating arbitrary gradients), added time-range `Segment` control, and modernized storage card with 3-box capacity breakdown.
  - **Uptime & Settings Redesign**: Overhauled Uptime monitoring tabs, service selector, and system settings with Midnight v2 glass tabs and consistent surface cards.
  - **Profile & User Management Modernization**: Redesigned `/profile` security tab, team user management, and `AddUserModal` using `surface` cards and `Button` components.
  - **Auth & Onboarding Overhaul**: Modernized `/auth` (Login & Register) screen with flat Midnight backdrop, centered `surface` card, glass tab selector, and accessible form inputs.
  - **Public Status Page Overhaul**: Upgraded public-facing status page (`/status`), category accordions, service bars, and incident banners to Midnight v2 styling.

### Changed
- **Threshold-Driven Progress & Metrics**: Removed purple/cyan decorative gradients across all progress bars and charts, ensuring colors strictly represent operational health thresholds (<70% ok, 70-89% warning, >=90% critical).
- **Independent Terminology**: Standardized terminology across the entire frontend adhering to Corvus branding ethics.

---

## [1.5.20] - 2026-10-03

### Added
- **Safe System Prune & Dry-Run Disk Audit (Package 3)**:
  - **Dry-Run Analysis Engine:** Added `GET /api/containers/system-df` delegating to Docker Engine `GET /system/df` to inspect reclaimable space across stopped containers, unused images, unattached volumes, and build cache before deletion.
  - **Selective Prune API:** Introduced `POST /api/containers/prune/selective` with `DockerSelectivePruneRequest` enabling targeted cleanup of specific container IDs, image IDs, and volume names.
  - **Modular Dry-Run UI:** Overhauled the prune modal into an itemized 2-stage audit dialog (`SystemPruneModal.tsx`) featuring dedicated modular subcomponents (`PruneContainersTable`, `PruneImagesTable`, `PruneVolumesTable`, `PruneBuildCacheCard`).
  - **Persistent Volume Safeguards:** Implemented persistent volume warnings and selective checkbox controls to prevent accidental loss of database or storage volumes.
- **Container Detail & Live Configuration Management (Package 4)**:
  - **Comprehensive Container Inspect:** Extended `DockerContainerInspectInfo` to deserialize full Docker inspect payload: commands, entrypoint, working directory, process user, timestamps, network endpoints, port bindings, and volume mounts.
  - **Live Resource Updating API:** Added `POST /api/containers/{id}/update` invoking Docker Engine `POST /containers/{id}/update` to adjust CPU limits (`NanoCpus`), memory limits (`Memory`), and restart policies on-the-fly with zero container downtime.
  - **Modular Container Detail Modal:** Created `ContainerDetailModal.tsx` and 5 modular sub-tabs (`ContainerOverviewTab`, `ContainerEnvTab`, `ContainerNetworkingTab`, `ContainerStorageTab`, `ContainerResourcesTab`).
  - **Environment Variables Inspector:** Added searchable environment table with sensitive value masking toggle and single/bulk `.env` clipboard export.
  - **Interactive Container Access:** Made container names clickable across list and stack views to directly open the detail modal, alongside a quick-access sliders action button.
- **Container Tags & Category Management (Package 2)**:
  - **Backend & Native AOT DTO:** Introduced `UpdateContainerTagsRequest` and registered it in `CorvusJsonSerializerContext` for Native AOT source generation.
  - **Database & Repository Layer:** Added `SaveContainerTagsAsync` and `GetAllContainerTagsAsync` to `ServicesRepository`, supporting atomic upsert into `service_overrides` and synchronization with the `services` table.
  - **Docker Service Tag Merging:** Added `Tags` property to `DockerContainerInfo`. Enhanced `DockerService.GetContainersAsync` to aggregate labels (`corvus.tags`, `environment`, `env`, `com.docker.compose.project`) with database overrides, with immediate cache eviction via `InvalidateContainersCache`.
  - **Container Tag API Endpoint:** Added `PUT /api/containers/{id}/tags` (`[RequireAdmin]`) with validation, audit logging, and `container_tags_updated` SSE broadcasting.
  - **Frontend Types & API:** Extended `DockerContainer` with `tags?: string[]` and implemented `containersApi.updateContainerTags`.
  - **Reusable TagFilterBar Component:** Created `src/Corvus.Web/src/components/common/TagFilterBar.tsx` for real-time tag filtering across flat lists and Compose stack groups in `/containers`.
  - **Modular ContainerTagsModal:** Added `src/Corvus.Web/src/pages/Containers/ContainerTagsModal.tsx` utilizing `TagInput` to easily add/edit container tags from cards, rows, or badge buttons.
- **Smart Shell Auto-Detection & Fallback Chain (Package 1)**:
  - Added `auto` shell detection mode (`/bin/bash` -> `/bin/sh` -> `/bin/ash` -> `sh`) in `ContainersEndpoints.cs` and frontend shell dropdown. Missing container shells no longer drop terminal connections, gracefully falling back to available alternatives.
  - Configured `"Env": ["TERM=xterm-256color"]` in Docker exec creation (`DockerHttpClient.cs`) for full readline interactivity, arrow-key navigation, and 256-color support.
  - Added explicit HTTP status checking (`101 UPGRADED` / `200 OK`) in `StartExecStreamAsync` to intercept Docker daemon failures early during shell fallback attempts.
- **Test Suite Expansion:** Added comprehensive unit tests for inspect, update, tags, and selective prune methods in `DockerServiceTests.cs` and `ContainerTagsTests.cs` (all 223 tests passing).

### Fixed
- **Web Terminal Pipe Deadlock Fix (Package 1)**: Removed blocking Win32 `FlushFileBuffers` triggered by `FlushAsync` on NamedPipeClientStream in `ContainersEndpoints.cs`, eliminating keyboard input lockup and lag during container terminal sessions.
- **XTerm Input Stream Consolidation**: Removed redundant `term.onBinary` listener in `ContainerTerminalModal.tsx`, standardizing on unified UTF-8 `term.onData` streaming to eliminate keystroke duplication and conflicts.

---

## [1.5.19] - 2026-10-02

### Added
- **Tags & Category Grouping (Phase 5 - Ticket 5.2)**:
- **Database Schema Migration (`013_service_tags.sql`)**: Added `tags` text column to both `services` and `service_overrides` tables with non-blocking migration support.
- **Native AOT Backend Models & Resilient Parsing**:
  - Extended `Service` and `ServiceOverride` entities with `List<string> Tags`.
  - Added optional `Tags` property to `CreateServiceRequest` and `UpdateServiceRequest` source-generated DTOs.
  - Implemented dual-format tag parser (`ParseTags`) supporting both JSON array string (`["Prod","DB"]`) and comma-separated tokens (`Prod, DB`) with whitespace trimming and case-insensitive deduplication.
  - Preserved Docker service overrides upon automated container rediscovery cycles.
  - Automated tag derivation from Docker container labels (`corvus.tags`, `environment`, `env`, `com.docker.compose.project`).
- **Modular Frontend Tag Architecture**:
  - `TagBadge.tsx`: Reusable deterministic badge component with dark-mode pastel palette hashing (Emerald, Cyan, Indigo, Violet, Amber, Rose, Blue, Teal, Fuchsia) and semantic environment presets.
  - `TagInput.tsx`: Interactive multi-tag input component with chip badges, Enter/comma/Tab creation, Backspace deletion, duplicate prevention, and quick-tag suggestions.
  - `TagFilterBar.tsx`: Dynamic horizontal filter bar computing real-time tag counts, allowing instant single/multi-selection or full reset ("All").
- **Services & Containers Integration**:
  - Embedded `TagInput` inside `AddServiceModal.tsx` and `EditServiceModal.tsx`.
  - Displayed clickable tag pills on `ServiceCard.tsx`, directly triggering filter bar activation.
  - Integrated `TagFilterBar` into `ServicesPage` (`Services/index.tsx`) with combined search + tag predicate filtering.
  - Rendered tag pills in `QuickServicesGrid.tsx` (Dashboard) and `ContainerList.tsx` (mobile and desktop views).
- **Comprehensive Test Coverage**: Added dedicated repository tests validating tag creation, updates, JSON/CSV parsing, and Docker override preservation (213/213 unit tests green).
- **Bilingual Synchronization**: Fully aligned Turkish and English localization strings (`tr.ts`, `en.ts`).

### Telemetry, Downsampling & Metrics Rollup (Phase 5 - Ticket 5.1)
- **Time-Series Metrics Downsampling (Hourly Rollups)**: Built an automated downsampling and compaction pipeline for system metrics, aggregating 15-second raw metrics (`system_metrics`) into hourly summary records (`system_metrics_hourly`).
- **Dual Retention Strategy**: Retains high-resolution 15-second telemetry for 7 days to preserve recent debugging granularity, while maintaining 365 days of hourly rollups. Automatically purges raw records past 7 days and hourly rollups past 365 days in `RetentionCleanupService` alongside SQLite vacuuming.
- **Unified Long-Range Query Engine**: Extended `GetRecentAsync` to support `30d`, `90d`, and `1y` (365d) time horizons. Uses an optimized SQLite CTE to read from indexed hourly rollups while on-the-fly bundling any unaggregated recent hours, delivering instant sub-second chart rendering with zero data gaps.
- **Frontend Time Horizons & Formatting**: Added `30d`, `90d`, and `1y` range filters to the System Metrics page (`SystemMetrics/index.tsx`) with dynamic date formatting and multi-day responsive tooltips.
- **Comprehensive Verification Suite**: Added 5 dedicated unit tests in `MetricsRepositoryTests.cs` verifying hourly aggregation idempotency, dual retention cleanups, and multi-range downsampling queries (all 211 tests green).

### Container Management, Web Terminal & System Prune (Phase 4 - Tickets 4.1 & 4.2)
- **Docker Image, Volume & System Prune (Ticket 4.2)**: Integrated a one-click host disk space reclamation engine communicating directly with Docker daemon prune endpoints (`/containers/prune`, `/images/prune`, `/volumes/prune`, `/networks/prune`, `/build/prune`).
- **Safe Defaults & Volume Data Protection**: Safeguarded against persistent data loss by keeping `Volumes` unselected by default, rendering an amber warning callout when selected. Offers granular image cleanup toggling between "Only dangling images" and "All unused images".
- **Modular Cleanup Interface (`SystemPruneModal.tsx`)**: Engineered an interactive cleanup dialog featuring animated execution progress and an itemized breakdown card grid detailing reclaimed bytes per category (Images, Containers, Volumes, Networks, Build Cache) along with formatted aggregate savings (`1.42 GB reclaimed`).
- **Native AOT & RBAC Endpoint**: Protected `POST /api/containers/prune` under `[RequireAdmin]` filter (403 Forbidden for viewers) and registered source-generated serialization models in `CorvusJsonSerializerContext`.
- **Container Web Terminal (Exec Shell - Ticket 4.1)**: Introduced interactive, browser-based shell access (`/bin/sh`, `/bin/bash`, `/bin/ash`, `/bin/zsh`) directly into running Docker containers without installing external daemons or agents.
- **Zero-Allocation WebSocket Proxy**: Built a high-throughput proxy endpoint `GET /api/containers/{id}/terminal` bridging browser WebSockets and hijacked Docker TTY streams. Employs `ArrayPool<byte>` static 8 KB buffer renting with zero GC allocations; upon terminal closure or tab navigation, the Docker exec PID is immediately killed, rented memory returned, and system RAM restored to baseline (30-50 MB).
- **Dynamic PTY Resizing (Control Frames)**: Automatically synchronizes terminal rows and columns with container pseudo-terminals on window resize and fullscreen toggle via JSON control frames (`{type: "resize", cols, rows}`) routed to Docker's `/exec/{id}/resize` API.
- **RBAC Security Guard**: Locked down container exec operations strictly to authenticated `admin` users via `[RequireAdmin]` endpoint filter (403 Forbidden for viewer accounts).
- **Modular Terminal Component (`ContainerTerminalModal.tsx`)**: Engineered with `@xterm/xterm` and `@xterm/addon-fit`, featuring Corvus dark theme styling, VT100/ANSI color support, fullscreen mode, clear screen, reconnect actions, and live shell switcher.
- **Action Buttons & Log Separation**: Differentiated log viewing with `ScrollText` icon from interactive terminal with `SquareTerminal` icon on `ContainerActionButtons.tsx`, active exclusively for running containers and privileged admins.

### Security & User Management (RBAC)
- **Role-Based Access Control (RBAC)**: Enforced `admin` vs `viewer` role privileges via `CorvusAuthFilter` and `RequireAdminAttribute`. `viewer` users are restricted to read-only access; mutating service/container actions, system settings updates, and backup downloads are guarded with 403 Forbidden.
- **User Management & Password Change**: Introduced SQLite `UserRepository` CRUD endpoints (`/api/users`), self-service password updates (`/api/auth/change-password`), and instant revocation of all active sessions upon user deletion (`DeleteSessionsByUsernameAsync`).
- **Modular Profile & User Management Page**: Replaced the monolithic modal with a dedicated, modular page (`/profile`). Segmented into independent components for self-service password updates (`ProfileSecurityTab.tsx`) and administrator user management (`ProfileUsersTab.tsx`, `AddUserModal.tsx`). Restored design palette consistency by replacing inconsistent purple tones with Corvus's standard Indigo system.

### Network & Monitoring Engine
- **HTTP Response Body (Keyword & Regex) Assertion**: Added payload content verification to ensure services returning HTTP 200 are genuinely healthy by asserting presence of specified keywords (`"status":"healthy"`, `status=ok`, etc.) or regular expression patterns.
- **Zero-Allocation 64 KB Memory Cap**: Instead of reading unbounded HTTP payloads into heap memory, `HttpBodyValidator` scans streams up to a strict 64 KB limit backed by `ArrayPool<byte>` buffers, guarded by a 200ms Regex evaluation timeout against ReDoS vulnerabilities.
- **ICMP Ping Monitor**: Integrated asynchronous non-blocking ICMP echo requests via `System.Net.NetworkInformation.Ping` to track packet latency (RTT) and reachability for bare devices, routers, and gateways without requiring HTTP ports. Added ICMP Ping options to Add/Edit modals, instant connectivity diagnostics on `/api/uptime/test-connection`, and cyan `ICMP PING` badges.
- **Proactive SSL/TLS Expiry Alerts**: Implemented proactive alerting dispatched to Discord (color-coded embed), Telegram, Ntfy (lock/warning priority), and Generic Webhook at 14 days and 7 days prior to certificate expiration.
- **Smart Debounce & Anti-Spam Defense**: Built level-based (14d warning vs 7d critical) daily deduplication memory into `UptimeCheckerService`; automatically resets state upon certificate renewal.
- **Service Card SSL Badges**: Added pulsing red `ShieldAlert` badge for $\le 7$ days and amber badge for $\le 14$ days on Service cards and status views.
- **Notification Event Filter**: Added `notify_ssl_expiry` toggle to Notification Settings.

### Notification Channels & Alert Discipline (Phase 3 - Tickets 3.1 & 3.2)
- **Flapping Suppression & Alert Debounce (Ticket 3.2)**: Built an intelligent alerting filter to protect on-call teams against notification floods and alert fatigue when services oscillate rapidly between UP and DOWN.
- **Sliding-Window State History (`FlappingDetector`)**: Decoupled `IFlappingDetector` service maintaining sliding-window transition timestamps per service with zero redundant allocations. Emits an initial `[FLAPPING DETECTED]` alert and suppresses intermediate notifications until the service reaches stability.
- **Stability Detection & Recovery Notification**: Lifts alert suppression and emits a single `[FLAPPING RESOLVED]` notification once a service maintains steady consecutive checks (default: 3 checks).
- **Modular Settings Card (`FlappingProtectionCard.tsx`)**: Added a dedicated settings card to configure transition threshold, sliding window duration, and recovery check count, complete with `notify_flapping_events` trigger control.
- **Email (SMTP) Notification Channel (Ticket 3.1)**: Built-in alerting engine delivering instant service down, up, and SSL alerts via standard SMTP servers (Gmail, Outlook, Resend, Brevo, AWS SES, cPanel, etc.). Includes custom From Name, port, STARTTLS support, and a responsive dark-mode HTML template.
- **Pills / Tags Multi-Recipient Input (`EmailRecipientInput`)**: Designed a modern interactive chip/pill recipient management component. Features Enter/comma addition, `x` and Backspace deletion, regex email format validation, duplicate prevention, and clipboard multi-paste parsing.
- **Slack Incoming Webhook Channel (Ticket 3.1)**: Integrated direct alerting to Slack channels with attachments layout and color-coded status indicators (Red: Down, Green: Up/Test, Amber: SSL/Flapping Alert).
- **Instant Test Actions & Native AOT Trimming Safety**: Integrated instant "Test Channel" triggers in Settings. Maintained zero external email dependencies using built-in `System.Net.Mail` without heavy third-party packages, preserving strict 30-50 MB RAM footprint and Native AOT source generation (`CorvusJsonSerializerContext`).

### Bug Fixes & UX Alignment
- **HTTP/2 SSE Protocol Error Resolved**: Fixed Chromium `net::ERR_HTTP2_PROTOCOL_ERROR` on `/api/stream/events` by removing the forbidden `Connection: keep-alive` header under HTTP/2 and HTTP/3 (RFC 7540 §8.1.2.2). Added `X-Accel-Buffering: no` and silent handling of client disconnect `IOException`s.
- **Settings Page Alignment & Layout Consistency**: Removed restrictive `max-w-4xl mx-auto` centering from the Settings page, restoring uniform full-width, left-aligned layout matching Dashboard, Services, Containers, and System Metrics pages.

### UI/UX & Responsive Experience
- **Settings Page Streamlining & De-duplication**: Removed the redundant 4-column sticky sidebar (duplicate database metrics, registration status, and static text), consolidating the settings into a modern, unified layout that fits comfortably on screen without vertical bloat. Eliminated dual save buttons and integrated version diagnostics directly into a compact header badge.
- **Resilient 401 Session Interceptor**: Centralized HTTP 401 handling across the frontend via a `corvus_unauthorized` window event; automatically prompts the user back to the authentication screen when sessions expire rather than emitting unhandled rejections.
- **Mobile Layout Streamlining**: Eliminated the redundant top header, hamburger menu, and drawer on mobile screens (`< lg`), maximizing screen estate and routing all navigation exclusively through the floating glass `BottomNav`.
- **Profile Tab in Bottom Bar**: Added dedicated profile navigation directly to mobile bottom bar for quick one-tap account access.
- **Role Label Refinement**: Standardized role terminology in Turkish locale to clean `Yönetici` and `Gözlemci`.
- **Mobile Glass Bottom Navigation Bar**: Designed and implemented a frosted glass bottom navigation bar (`BottomNav.tsx`) for mobile/tablet screens (`< lg`) featuring sliding pill indicator and expanding active tabs with safe-area notch support (`viewport-fit=cover`).
- **Complete TR/EN Bilingual Support**: Defined all new labels, modal titles, and notification strings across both `tr.ts` and `en.ts`.

### Performance & Memory
- **Aggressive Compacting Gen 2 Trimming**: Replaced `GCCollectionMode.Optimized` (which was silently skipped by .NET GC under low memory pressure) with `GCCollectionMode.Aggressive, blocking: true, compacting: true` followed by `GC.WaitForPendingFinalizers()` in `MemoryTrimmerBackgroundService` and `RetentionCleanupService`, eliminating heap fragmentation and returning uncommitted virtual pages directly to Linux kernel via `madvise`.
- **Non-Concurrent Workstation GC**: Switched `ConcurrentGarbageCollection` to `false` and set `DOTNET_gcConcurrent=0` in runtime container, preventing oversized 80MB segment reservations and forcing compact allocation profiles tailored for low-footprint containers.
- **Throttled Docker Container Deserialization**: Extended `DockerService._cachedContainers` TTL from 2.5s to 10s, slashing repetitive 48KB Docker JSON deserializations and high-churn allocations by over 75%.
- **Zero-Allocation Meminfo Streaming**: Converted `/proc/meminfo` parsing in `SystemMetricsCollector` to early-exit `StreamReader` streaming, eliminating intermediary string collections.

### Storage & Database
- **Persistent SQLite Session Store**: Implemented `user_sessions` schema and `ISessionRepository` with a hybrid write-through cache architecture in `AuthService`, ensuring authenticated user sessions survive container restarts and updates while preserving zero-allocation sub-microsecond in-memory validation speed.
- **Automatic SQLite Freelist Reclamation (VACUUM)**: Integrated automated `VACUUM;` into `RetentionCleanupService` post-retention cleanup, forcing SQLite to release orphaned freelist pages directly back to the filesystem and shrinking fragmented database files by up to 60-70%.
- **WAL Truncation Checkpoint**: Upgraded `MemoryTrimmerBackgroundService` SQLite checkpoint from `PASSIVE` to `PRAGMA wal_checkpoint(TRUNCATE);`, ensuring WAL transaction logs are reset to 0 bytes every 3 minutes.
- **Docker Log Rotation Cap**: Configured `json-file` log limits (`max-size: 10m`, `max-file: 3`) in `docker-compose.yml` to prevent runaway host container log growth.

### Tests
- Validated all 206 unit tests across the entire test suite (`Passed: 206, Failed: 0`).

---

## [1.5.18] - 2026-10-02

### Performance
- **Elastic Memory Architecture (OOM Protection)**: Removed rigid `DOTNET_GCHeapHardLimit` and csproj hard limits to prevent sudden process crashes under load spikes, enabling the runtime to dynamically adapt to variable traffic while retaining aggressive page reclamation via `DOTNET_GCConserveMemory=9`.
- **Gen 2 Non-Blocking Soft Trimming**: Upgraded periodic GC sweeps in `MemoryTrimmerBackgroundService` and `RetentionCleanupService` from `GC.Collect(1)` to `GC.Collect(2, GCCollectionMode.Optimized, blocking: false)`, ensuring promoted long-lived objects from background polling cycles are collected and uncommitted pages returned via `malloc_trim(0)`.
- **In-Memory Service & Threshold Caching in UptimeChecker**: Replaced per-tick (5s) database polling with an in-memory cache for monitored services and alert threshold settings, eliminating redundant SQLite query allocations and DI scopes during steady-state.
- **On-Demand Scope Allocation in ContainerDiscovery**: Injected singleton Docker dependencies into `ContainerDiscoveryService` and deferred DI scope instantiation exclusively to moments when a container state or URL fingerprint change is detected.

### UI/UX
- **Modern 2-Column Settings Dashboard**: Redesigned the Settings page to eliminate wide-screen empty space by introducing a responsive 2-column layout with tab pills (General & Security, Notifications, Backup) on the left and a sticky System Overview sidebar on the right featuring version status, SQLite database storage metrics, registration status, and instant quick-save controls.
- **High-Contrast Pure White Branding for Dark Themes**: Replaced dark/black logo and favicon assets with the official high-contrast pure white Hex Sentinel symbol (`corvus-white-512.png`, `corvus-white.svg`) across the Sidebar, Mobile Header, Login/Auth page, Public Status page, and browser tab favicons for maximum clarity on dark layouts.

### Tests
- Validated all 145 unit tests across the entire test suite (`Passed: 145, Failed: 0`).

---

## [1.5.17] - 2026-10-01

### 🚀 Added
- **Dual-Track CI/CD & Controlled Release Pipeline**: Migrated release architecture to the industry-standard Dual-Track model: routine pushes to `main` now continuously build `latest` Docker images and deploy without inflating semantic version tags, while official releases (`release.yml`) are triggered deliberately via Git tags (`v*`) or manual workflow dispatch with automatic `CHANGELOG.md` extraction.
- **Automated GitHub Release Notes Extraction**: Integrated automated release notes extraction that dynamically parses the latest Keep a Changelog section from `CHANGELOG.md` directly into GitHub Releases via `softprops/action-gh-release@v2`.

### ⚡ Performance
- **SQLite In-Memory Buffer Shrink (`PRAGMA shrink_memory`)**: Integrated automated execution of SQLite's native `shrink_memory` pragma into `MemoryTrimmerBackgroundService` every 3 minutes, flushing dormant page caches, B-Tree allocations, and unmanaged C-heap lookaside buffers back to the system.
- **Non-Blocking WAL Checkpoint (`PRAGMA wal_checkpoint(PASSIVE)`)**: Periodic non-blocking passive checkpoints flush uncommitted write-ahead log frames into the main database without locking active readers or background ping writers, preventing WAL and shared memory map growth.
- **Cross-Platform Working Set Trimming**: Extended `NativeMemoryTrimmer` with Windows OS support via `psapi.dll`'s `EmptyWorkingSet`, immediately releasing unreferenced physical RAM pages on Windows environments alongside Linux `malloc_trim(0)`.
- **Idle Socket Pool Eviction**: Configured `PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1)` on `DockerHttpClient`'s `SocketsHttpHandler` to eagerly release dormant Unix domain socket and named pipe read/write buffers.

### 🛡️ Tests
- Elevated test suite to **145/145 Passing** by expanding `MemoryTrimmerTests` with database factory integration verification.

---

## [1.5.13] - 2026-10-01

### 🚀 Added
- **MemoryTrimmerBackgroundService**: Automated background worker running every 3 minutes that flushes pooled SQLite connections (`SqliteConnection.ClearAllPools`), executes an optimized Gen 1 GC pass, and invokes Linux libc `malloc_trim(0)` to eagerly return native memory pages to the host OS.
- **Hex Sentinel Brand Identity Kit**: Professional monochrome brand identity combining the Docker container hexagon, 'C' monogram, and vigilant raven sentinel. Full suite of scalable SVG master files, horizontal/stacked lockups, web icons, and manifest (`docs/branding/`).
- **Observability Domain-Only Quick Filter**: Added `domainOnlyWeb` quick filter toggle to the discovered services pool to isolate containers with routed HTTP/web hostnames with full bilingual i18n support.
- **Latency Badges & Truncation Tooltip**: Color-coded response time latency badges (<200ms emerald green, 200–500ms amber, >500ms rose) and tooltip error message truncation in the recent checks list.
- **xUnit Memory Test Suite**: Unit and integration tests covering the native memory trimmer and GC behavior (`MemoryTrimmerTests.cs`), elevating passing test count to 144/144.

### ⚡ Performance
- **.NET 9 Aggressive Memory Ceiling**: Configured `DOTNET_GCConserveMemory=9` for rapid virtual memory decommit (`madvise`) and enforced a 48 MB GC heap ceiling (`DOTNET_GCHeapHardLimit=0x3000000`).
- **Docker Discovery Inspect Cache (`_inspectCache`)**: Caches container environment variables by container ID and image ID to eliminate redundant Docker socket `inspect` calls on routine discovery loops.
- **State Fingerprinting (`ComputeFingerprint`)**: Hashes active container status and URL strings; skips SQLite write transactions when state remains unchanged, eliminating disk I/O churn and WAL bloat.
- **Streaming Meminfo**: Refactored host memory telemetry in `SystemMetricsCollector` to stream `/proc/meminfo` via `File.ReadLines()`, short-circuiting after `MemTotal` and `MemAvailable` without buffering the entire file.
- **Glibc Tuning**: Constrained glibc multi-threaded arena allocation via `MALLOC_TRIM_THRESHOLD_=65536` and `MALLOC_ARENA_MAX=2` in container environments.

### 🔄 Changed
- Replaced header banner on `README.md` and `README.tr.md` with the newly minted Hex Sentinel corporate identity and high-resolution typography.
- Replaced old raster PNG favicons with pure, ultra-crisp vector `favicon.svg` across web and API static distributions.
- Hardened `.gitignore` rules to prevent temporary presentation slides, test databases, and local artifacts from being tracked.
- Updated passing test badges across documentation to 144 Passing.

---

## [1.5.12] - 2026-09-29

### 🔒 Security & Authentication
- **PBKDF2 Password Hardening**: Implemented 100,000-iteration PBKDF2-HMAC-SHA256 with 16-byte cryptographic random salting and transparent automatic rehash migration for legacy accounts.
- **Brute-Force & DoS Mitigation**: In-memory rate limiting locking client IP and username after 5 failed attempts within 1 minute with temporary lockout (`HTTP 429`).
- **Reverse Proxy Header Hardening**: Added `CORVUS_TRUST_PROXY_HEADERS` with trusted IP subnet verification to prevent header spoofing in Zero-Trust SSO setups.

---

## [1.5.11] - 2026-09-28

### 🛡️ Observability & Resilience
- **Public Status Page Modernization**: 30-check interactive latency status bars, hover response time tooltips, and collapsible category accordions.
- **System Incidents & Scheduled Maintenance**: Operational incident and maintenance announcement engine (`service_incidents`) broadcasting live alert banners on the status page.
- **Intelligent 24-Hour Retention**: Hybrid cleanup engine pruning non-transition pings older than 24 hours (`is_transition = 0`) while preserving transition milestones and populating 365-day lightweight daily summaries (`uptime_daily_stats`).
- **One-Shot Docker Stats**: Consolidated batch container metrics endpoint (`GET /api/containers/stats-summary`) eliminating N+1 socket reads and delivering sub-100ms stats.

---

## [1.5.0] - 2026-09-26

### 🚀 Bilingual i18n & Clean Architecture
- **Compile-Time Typed i18n**: Native React 19 Context with zero external library overhead (~1.2 KB) supporting English and Turkish with dynamic switching.
- **Clean Architecture Refactoring**: Enforced sub-250-line page shells, extracting sub-tabs (`*Tab.tsx`), modals (`*Modal.tsx`), and API client services (`src/api/*`) into isolated modules.
- **Dual-Mode Backup Management**: One-click lock-free SQLite snapshot downloads (`VACUUM INTO`) and external curl push ping integration.
- **Mobile-First Command Center**: 2-column compact KPI strip, full-width disk storage bar, and side-by-side active container cards.
