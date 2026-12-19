# Hub database recovery

Enable authentication and set CORVUS_BACKUP_DIR on the Hub to an absolute private directory such as /var/lib/corvus-backups. Persist both data and backups across redeployments. Keep the directory outside the web root and avoid symlinks. Use a single Hub and a trusted local filesystem. The Hub creates corvus-snapshots with mode 0700 on Unix. Set restrictive ACLs yourself on Windows.

Sign in as an admin and select the local Hub. The Backups page can create, verify and download snapshots. Keep a verified independent copy elsewhere. Snapshots contain sensitive account and session data in plaintext. The checksum detects damage but cannot establish authenticity if someone can write to the repository. Docker volumes, external files and environment variables require separate backups.

## Scheduling and retention

Automatic backups default to off. Choose 1 to 720 hours between backups or 0 to stop. Each manual snapshot also resets the interval. Retention applies immediately on save and keeps 1 to 100 snapshots. Up to three recent pre-restore recovery copies are maintained separately. Check free space for both databases and download memory before recovery.

## Restore drill

1. On an isolated Hub, take a snapshot, verify it and add a disposable record.
2. Select the snapshot, type the requested confirmation and acknowledge that newer records will be lost. Cancel the pending request to test cancellation, then stage it again.
3. Restart the Hub manually. The Hub verifies the source, takes a recovery copy of the current database and restores before migrations. Sessions are cleared. Sign in with an administrator account from the snapshot. Verify that the disposable record is absent and that a recovery copy exists.
4. A failed startup before ApplicationStarted leaves a recovery marker. The next boot attempts rollback. After successful startup use the recovery copy for a manual rollback if needed.

If recovery stops, preserve the data and backup directories with the Hub stopped. Check mounts, permissions and integrity. A plus marker in corvus.db.restore is a pending request. A minus marker identifies the rollback copy. Do not discard that marker.
