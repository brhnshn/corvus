# Install and upgrade Corvus 2.0

Download [docker-compose.yml](../docker-compose.yml) into an empty directory on the Docker host. Use `ghcr.io/brhnshn/corvus:2.0.0` to pin this release. For monitoring with Docker writes blocked at the socket proxy, review [the monitoring profile](../docker-compose.monitor.yml).

```sh
docker compose config -q
docker compose up -d --wait
docker compose exec corvus ./Corvus.Api --setup-code
```

Open [the local Hub](http://127.0.0.1:8090). For a remote server run `ssh -N -L 8090:127.0.0.1:8090 user@server` on your computer first. Use HTTPS for shared access. Keep the default loopback binding until access controls are ready.

## Five steps

1. **Claim the Hub.** Enter the single-use code, a name of at least three characters and a unique password of at least eight characters. Codes last ten minutes. Five wrong attempts invalidate the code. Run the last command again to rotate it. Wait if rate limited. Claiming the Hub closes registration.
2. **Check the system.** Verify the Hub time, version, writable SQLite store and Docker connection. A configured SSH profile still needs a working login. See [optional Linux access](host-access.md) and recheck after installing it.
3. **Choose local permissions.** Docker management, systemd, SSH and managed files start off. Monitoring works without enabling them. Process termination also requires systemd permission and an explicit process allowlist. Even a read-only socket bind can grant extensive Docker control. Remote agents retain their own settings.
4. **Optionally connect an assistant.** Select Memory only, Full access or Custom access. Skip to the summary to proceed without issuing a key. See [MCP](mcp.md).
5. **Review and open the dashboard.** Sign back in to resume an interrupted setup. Revisit Settings → Hub setup to change permissions. A stale revision returns 409. Refresh before retrying. Enabling an unavailable feature returns 422.

Changing local permissions revokes keys covering the Hub host or future systems. Recreate the connections you need. Disabling Docker management pauses local automations. In-flight requests receive cancellation signals. Completed changes persist.

## Upgrade and recovery

Record your image digest, Compose project name, port mapping and data volume. Stop the Hub and back up the entire data volume. Test restoring it to an isolated location. Preserve the volume and run only one Hub against it. Check your existing proxy route before changing the bind address.

Existing databases with users skip first run and retain prior permissions. If you only used environment credentials or have no stored users, set `CORVUS_AUTH_ENABLED=true` before starting 2.0. Authentication cannot be disabled for a wizard-managed Hub. `CORVUS_AUTH_USER` and `CORVUS_AUTH_PASS` no longer provision an administrator. Claim the Hub after the upgrade. Check `/api/ready`, sign in and verify the expected targets.

To roll back, stop the new Hub, restore the pre-upgrade snapshot and run the previous image against that restored volume. Never open a migrated database with the old image.

[Illustrated steps](../README.md#first-run) · [AI assistant setup](ai-setup.md) · [Türkçe](first-run.tr.md)
