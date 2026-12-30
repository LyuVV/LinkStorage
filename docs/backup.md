# Backups

LinkStorage can back up `linkstorage.db` and uploaded files to a DistributedVault vault replicated across GitHub, Yandex Disk and/or a local folder. Backups are disabled by default (`copies = 0`).

## Configuration

Backup settings are stored in `backup-settings.json` (ignored by Git, path configured by `Backup:SettingsFilePath`) and managed through `GET /api/backup` and `PUT /api/backup/settings`.

Secrets are masked as `********` in API responses: `encryptionKey`, `encryptionPassphrase`, `encryptionSalt` and each provider `token`. Sending `********` or omitting a secret keeps the stored value; sending an empty string clears it. Secrets are never written to application logs. The settings file stores tokens and encryption keys in plain text, so keep it outside version control and restrict access to the application directory.

| Setting | Purpose |
| --- | --- |
| `copies` | Number of vault copies, `0` disables backups; a value from 1 to 10 may not exceed the number of enabled providers |
| `throttleIntervalMinutes` | Minimum interval between backups (`1`-`10080`, default `10`) |
| `vaultId` | DistributedVault identifier shared by all devices backing up to the same vault |
| `statePath`, `pendingWritesPath`, `stagingPath` | DistributedVault local state, outbox and staging paths relative to the content root (defaults under `.vault/`, ignored by Git) |
| `encryptionKey` | Base64-encoded 32-byte vault master key |
| `encryptionPassphrase`, `encryptionSalt` | Alternative to `encryptionKey`; `encryptionSalt` is base64 random bytes (for example 16 bytes) used with PBKDF2-SHA512 |
| `providers` | Enabled storage providers and their settings |

Supported providers:

- `github`: `root` is the folder inside the repository, `token` is a personal access token with repository `Contents` read/write access, and `settings` contains `Owner`, `Repo` and optional `Branch` (default `main`).
- `yandex`: `root` is the folder on Yandex Disk (for example `/LinkStorage`), and `token` is a Yandex OAuth token.
- `local`: `root` is a dedicated writable folder on the local file system, absolute (`R:\Temp\LSback`) or relative to the application content root (default `.vault/local`, ignored by Git). It cannot be a drive root, the application content root or one of its parents, and it must not contain or be contained by the uploads directory because the vault would then include its own files in upload backups. It stores encrypted vault objects in that folder, recursively lists everything under it, and is useful for tests or local backups; no token is needed.

When a provider `token` is empty, the matching environment variable is used instead: `DV_PROVIDER_GITHUB_TOKEN` or `DV_PROVIDER_YANDEX_TOKEN`. A 32-byte master key can be generated with:

```powershell
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
```

DistributedVault writes use asynchronous replication with last-write-wins conflict resolution; each backup syncs vault metadata before writing so the newest local change wins and waits for pending writes to replicate before reporting success.

## What is backed up

- `linkstorage.db` is uploaded as a full consistent SQLite snapshot to the vault path `linkstorage.db` on every backup.
- `wwwroot/uploads` is synchronized incrementally to the vault path `wwwroot/uploads/<relative path>`. A manifest at `wwwroot/uploads.manifest.json` stores SHA-256 hashes, so unchanged files are skipped, added or changed files are uploaded, and deleted files are removed from the vault.

## Backup triggers and throttling

Data changes saved through the API and image or photo uploads and deletions mark pending changes. The first pending change triggers a backup immediately; later backups are throttled to at most one per `throttleIntervalMinutes`. Changes made while a backup is waiting or running are included in the next allowed backup. If a backup fails, pending changes remain queued and the backup retries automatically after the throttle interval until it succeeds or backups are disabled. There is no periodic remote pull: the vault is read during startup restore and manual restore (and vault metadata is synced before each backup).

## Startup restore

When backups are enabled and the local SQLite database is missing or has no content rows (for example a fresh release database with only migration history), the application restores `linkstorage.db` and `wwwroot/uploads` from the vault before running migrations and normal startup. If the restore fails, local files are left untouched, the failure is logged, and the application continues startup; the error is exposed in the backup status as `lastRestoreError`.

## Manual restore

`POST /api/backup/restore` downloads the latest `linkstorage.db` snapshot and uploads from the vault into temporary staging locations, then replaces the local database and uploads folder. Files are swapped with rollback on failure so a failed restore keeps the existing local data intact. After a successful restore, the application schedules shutdown after `Backup:RestartDelayMilliseconds` and starts a restart helper with the same executable, command-line arguments and working directory. The helper waits (up to `Backup:RestartWaitTimeoutMilliseconds`, default `60000`) for the old process to exit before starting the new instance, avoiding a port and file lock race. A failed restore returns `400` with an error message and does not restart the app. If the data was restored but the restart helper could not be scheduled, the response is `400` with a distinct "backup was restored, but the application could not be restarted" error, `lastRestoreSucceeded` is `true` and `lastRestoreError` reports the restart failure.

The vault tracks the latest state of each path; manual restore replaces the entire local uploads folder with the vault contents, so local changes made after the last successful backup are lost.

## Status

`GET /api/backup` returns whether backups are enabled, the masked settings, `backupInProgress`, `pendingChanges`, the last backup result (`lastBackupAt`, `lastBackupSucceeded`, `lastBackupError`) and the last restore result (`restoreInProgress`, `restartScheduled`, `lastRestoreAt`, `lastRestoreSucceeded`, `lastRestoreError`). The `settings.enabled` flag is true only when `copies > 0`, at least one provider is enabled, encryption is configured, `vaultId` is set and `statePath`, `pendingWritesPath` and `stagingPath` are non-empty.

## Settings UI

The Settings page has a separate Backup section with:

- Timing and vault settings: copies (`0` disables backups), throttle interval (default 10 minutes), vault ID, and the state, pending writes and staging paths.
- Encryption secrets: encryption key, or passphrase with salt. Secrets are returned as `********` and accepted back unchanged to keep the stored value; clearing a field removes the saved secret.
- One card per provider (GitHub, Yandex Disk, local folder) with an enable toggle, root folder, access token and provider-specific settings (GitHub `Owner`, `Repo`, `Branch`).
- A status summary showing whether backups are enabled, the copies and enabled-provider count, pending changes, in-progress operations and the latest backup and restore results.
- A **Restore backup** button that asks for confirmation, restores the latest snapshot, restarts the app and reloads the page once the new instance responds. Errors are shown inside the Backup section without clearing the form.

Validation errors from the browser and the API are listed in the Backup section; the backend validation rules in [Configuration](#configuration) remain authoritative.

### Manual checks

1. Save: open **Settings**, change backup settings, click the save button, confirm the toast, reload the page and verify the values persisted in `backup-settings.json`; secrets must show `********` in the form and in `GET /api/backup`.
2. Validation: set copies to `2` with only one provider enabled, set the throttle interval to `0`, or provide a passphrase without a salt while no encryption key is set, then save; each case must show an actionable error and keep the entered values. Fix the values and save successfully.
3. Restore: configure a valid backup, trigger a data change and wait for a successful backup, then click **Restore backup**. Cancel the confirmation first and verify nothing changes; confirm and verify the page shows the restarting state, the app restarts, the page reloads and the restored data matches the backup. With an unavailable or corrupted backup, verify the restore error is displayed in the Backup section while the page and form state remain intact.

## Limitations

- One storage per provider type; provider priority and multiple storages per provider are not supported.
- Encryption key rotation is not supported.
- The application serializes backup and restore operations; a restore waits for an in-flight backup to finish.
