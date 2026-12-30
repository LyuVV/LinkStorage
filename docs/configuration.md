# Configuration

Application settings are read from `src/LinkStorage.Web/appsettings.json`; profession validation rules are loaded from `src/LinkStorage.Web/profession-schemas.json`.

## Application Settings

| Setting | Purpose |
| --- | --- |
| `ConnectionStrings:Default` | SQLite connection string (default: `Data Source=linkstorage.db`) |
| `SeedSampleData` | Seeds sample links, people and lists when the database is empty |
| `Uploads:Directory` | Upload folder relative to the content root (`wwwroot/uploads`) |
| `Uploads:MaxBytes` | Maximum image upload size for link images and person avatars (default 5 MiB) |
| `Uploads:AllowedExtensions` | Allowed image file extensions |
| `Updater:CurrentVersion` | Installed application version compared with GitHub Releases |
| `Updater:Source` | GitHub source (`Owner: LyuVV`, `Repository: LinkStorage`); the token is read from `APPUP_GITHUB_TOKEN` |
| `UpdateSettings:FilePath` | JSON file storing user update settings (default `update-settings.json`, ignored by Git) |
| `UpdateSettings:RestartDelayMilliseconds` | Delay before the web app exits so the HTTP response can flush (default 1000) |
| `Backup:SettingsFilePath` | JSON file storing backup settings and secrets (default `backup-settings.json`, ignored by Git) |
| `Backup:RestartDelayMilliseconds` | Delay before the web app exits after a manual restore so the HTTP response can flush (default 1000) |
| `Backup:RestartWaitTimeoutMilliseconds` | Maximum time the restore restart helper waits for the old web app process to exit before giving up (default 60000) |

No secrets are stored in `appsettings.json`. GitHub update checks read an optional token from the `APPUP_GITHUB_TOKEN` environment variable; a private repository requires a token with `Contents: Read` access. Backup provider tokens and encryption keys are saved by the Settings API in the gitignored `backup-settings.json` file; provider tokens may instead be supplied through `DV_PROVIDER_GITHUB_TOKEN` or `DV_PROVIDER_YANDEX_TOKEN`. See [Updates and Releases](updates.md) for update checks and installation, and [Backups](backup.md) for backup configuration and restore behavior.

## Update Settings

Update settings are saved from the Settings page and are not edited in `appsettings.json`:

- Check mode: `manual`, `startup` or `interval`.
- Check interval in minutes for interval mode (1-10080).
- Browser notifications while the app is open.
- Update download folder; an empty value uses `%TEMP%\LinkStorage\Updates`.

## Backup Settings

Backup settings are saved from the Settings page Backup section and persisted in `backup-settings.json` through `PUT /api/backup/settings`; they are not edited in `appsettings.json`:

- Copies (`0` disables backups) and throttle interval in minutes (default 10, `1`-`10080`).
- Vault ID, state path, pending writes path and staging path.
- Encryption key, or passphrase with salt (masked in the UI and API responses; keep a masked value to keep the stored secret, clear the field to remove it).
- Provider enable/disable, root folder, access token and provider-specific settings for GitHub, Yandex Disk and local folder.

See [Backups](backup.md) for validation rules, provider details and the restore flow.

## Profession Schemas

Profession validation rules live in `src/LinkStorage.Web/profession-schemas.json` and are loaded with change tracking:

```json
{
  "Professions": {
    "athlete": { "required": ["height", "weight", "sport"] },
    "scientist": { "required": ["field"] },
    "actor": { "required": ["known_for"] }
  }
}
```

Only listed attributes are required; any other attribute is accepted. Unknown professions are saved with a warning instead of being rejected, so external tools can introduce new professions on the fly.
