# Managed files

The Files page is disabled by default. It requires a signed-in Corvus administrator and a supported Linux x64 or arm64 target with procfs, statx mount IDs and libc renameat2. Set `CORVUS_FILE_ROOT` on each participating Hub or Agent to the absolute path of an existing dedicated directory such as `/srv/corvus-files`. For a container, mount just that directory at the configured path. A remote request always uses the selected agent’s configuration.

## Directory requirements

Use a private directory owned by the Corvus service account with mode 0700, trusted ancestors and a single writer. Keep service configuration, executables, application data, secrets and system directories outside this tree. Administrators with access can read, replace and delete its contents. Never let another program automatically execute uploaded files.

Corvus opens path components relative to directory descriptors, rejects links and special files, and checks mount IDs below the root. Group or world writable directories are rejected at and below the root. Concurrent Corvus operations are serialized per process. Revisions check mount, inode, metadata change time and size. External writers can still race a check and a rename or deletion. Do not share the directory with another writer or another Corvus process.

## Usage and limits

- Select a system and open Files. The displayed slash represents the configured directory. Up to 512 entries are examined per folder. Names are limited to 128 UTF-16 units and 255 UTF-8 bytes, paths to 32 components and 1024 UTF-16 units.
- Upload and download binary files up to 256 KiB. Uploads and renames never overwrite an existing name. Renames stay within the current directory. Only empty folders can be deleted.
- Create or edit UTF-8 text up to 64 KiB. Saving replaces the inode atomically with a private file owned by the service account, mode 0600 subject to umask. Original ownership, executable permissions, ACLs and extended attributes are not preserved. New directories use mode 0700. The text editor may normalize line endings.
- A conflict leaves the editor open. Copy any unsaved text, cancel and refresh before retrying. After a connection failure, verify the target state before repeating a change.
- The API accepts JSON POST requests to `/api/v1/systems/{id}/files` with matching `X-System-Id`. Operations are `list`, `read`, `upload`, `save`, `mkdir`, `rename` and `delete`. Audit records for reads and changes include relative names and outcomes. File contents are excluded.
