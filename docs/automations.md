# Container automations

An authenticated administrator selects one host, a full container ID and either start or restart. Schedules run daily in UTC or every 5 to 10080 minutes. Only one task is allowed per container and at most 100 per host. Replace a task to change its schedule. New tasks are disabled.

Enabling records the administrator responsible for the schedule. Manual runs are possible while disabled and reset the interval. Each run checks permissions, connectivity and target identity. A missed occurrence more than 90 seconds late is skipped. Unconfirmed actions, interrupted runs and revoked access disable the task. Review the audit trail before re-enabling. Restores and automatic rollbacks also disable schedules.

Run one Hub per database. The worker polls every ten seconds and runs up to four scheduled jobs concurrently. The page lists the latest 200 runs across the host with up to 50 retained for each task. Deleting a task removes its run history but leaves its audit events.
