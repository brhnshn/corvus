# Linux system tools

Systemd timers require `CORVUS_SYSTEMD_ENABLED=true` on the selected target in addition to the timer allowlist. See [host setup](host-access.md).

Sign in as an administrator and select a system. The Hub or the selected agent inspects its own Linux namespace. Containers only see what their runtime exposes. Update both sides before using the tools. No Docker socket is needed for these calls.

The process view shows up to 1,024 processes. CPU is a lifetime average relative to one core and memory is RSS. Storage lists up to 256 local filesystems using GNU df. Jobs show up to 512 entries from /etc/crontab, /etc/cron.d and loaded systemd timers. Per-user spools, command arguments and next run times are outside the inventory.

## Optional controls

Both lists default to empty. Set them on the target runtime and restart it. Grant only the necessary OS permissions. Avoid allowing shared interpreters or general-purpose executables.

* `CORVUS_TERM_TARGETS=1001:/opt/myapp/bin/worker` authorizes a comma-separated list of exact UID and executable pairs. The UID must be at least 1000 and cannot be 65534. Protected processes remain excluded. The target checks boot ID and start time and requires pidfd support. A successful request means SIGTERM was sent. Refresh to verify exit.
* `CORVUS_MANAGED_TIMERS=backup.timer,cleanup.timer` permits starting and stopping only these timer units. Boot enablement is unchanged.

Mutations require an explicit matching system header. Check the audit log for the outcome of each operation.
