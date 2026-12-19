# Corvus MCP connections

[Optional Linux host setup / İsteğe bağlı Linux sunucu erişimi](host-access.md)

Corvus Hub serves Streamable HTTP at `/mcp`. No grants exist initially. Enable authentication and sign in as an administrator. No additional listener is needed on remote agents.

![MCP connections with sample data](screenshots/mcp.png)

Select the local target to check the SSH profile, service manager and file directory. A configured profile still needs a working SSH connection. A full grant never provisions the host. [Linux](host-access.md)

| Task | Tool | Limits |
|---|---|---|
| RAM | `memory_read` | Target only. No shell needed. |
| systemd | `systemd_list`, `systemd_logs`, `journal_read` | `CORVUS_SYSTEMD_ENABLED=true` |
| Files | `files_list` | `{"systemId":"local-host","body":{"directory":""}}` |
| SSH | `host_terminal_status`, `host_terminal_open` | Interactive account. Close with `terminal_close` |

## Connect during setup

In step four, **Memory only** preselects `local-host` and `memory_read`. **Custom access** lets you select individual targets and operations. **Full access** requires an additional confirmation. Choosing a preset does not issue a key. Name the client, review the expiration and scope, then create the token.

Local permissions limit every grant. On `setup_denied`, stop and ask the administrator to review Settings → Hub setup. Changing local permissions revokes existing connections covering this host or future systems. Issue a new key and update the client.

[Setup and first call](ai-setup.md) · [First run](first-run.md)

## Connect

1. Use HTTPS for remote access and forward the original scheme through a trusted proxy. Plain HTTP is limited to loopback.
2. Under Settings → MCP connections, choose a name, expiry and system. Start with just `memory_read`. Full access and automatic inclusion of future tools or systems default to off.
3. Store the one-time key in the client's secret environment as `CORVUS_MCP_TOKEN`. Copy the Codex or Claude Code configuration from the panel. Keep the actual key out of shell history, configuration files and chat. Restart the client.
4. Ask for the RAM sample and timestamp on `local-host` or the exact remote system ID. No shell or process permission is needed. Check the stale and offline flags.
5. Review the audit log. Editing rotates the key. Revocation is final. Database restore invalidates saved access.

## Permissions and approvals

Use one grant per client. Select Hub, system and supported resource scopes separately. Container restrictions require a full 64-character ID. Aggregate actions require all current systems. The owner must remain an administrator. Read-only Docker and remote agent opt-ins still apply.

Full access covers the selected scope at grant time. Future operations and systems have separate opt-ins. Terminal, privileged deployments, file writes and automation can confer indirect access. Do not rely on file restrictions once a general shell is allowed.

Account, settings, credential and backup operations may require mandatory approval. Additional actions may be gated. Match the `approval_required` ID with the pending panel request, review the details, then retry the identical ordered arguments with `approvalId` added. Approval lasts up to five minutes and can be used once. Reconnects or grant changes require fresh approval. Clients cannot issue their own keys or approve requests.

## Runtime

- Supply an MCP-specific Bearer key. Browser cookies are not accepted as MCP credentials. Automatic OAuth discovery and browser-based authorization are not implemented.
- Poll `job_status` and use `job_cancel` to request cancellation. Confirm the target state after interruption. Cancellation cannot undo a completed mutation. Job handles do not survive a Hub restart.
- Use `job_download` with byte offset zero for approved backups. Advance by the decoded chunk length and close the temporary copy with `job_cancel`. Download retention is 15 minutes. Treat snapshots as secrets.
- Terminal sessions support `terminal_read`, `terminal_write` and `terminal_close` for five minutes. Other jobs are limited to 15 minutes. Each connection can run four concurrent jobs. Running jobs are checked for revocation every two seconds.
- Event streams return snapshots limited to three seconds or 64 KiB. Requests are limited to 2 MiB and regular responses to 8 MiB. Treat terminal and log content as untrusted.

## Verification

After a Release build run `python3 -B tests/Mcp/acceptance.py` to exercise a disposable Hub. Pass an absolute native binary path for AOT. The two-engine test in `tests/DockerLab/tunnel.py` covers remote isolation and terminal interaction. Use only the isolated Docker lab for that test.
