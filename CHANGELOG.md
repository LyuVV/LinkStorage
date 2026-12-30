# Changelog

All notable changes to this project are documented here. Versions follow Semantic Versioning.

## [Unreleased]

### Added

- DistributedVault backups for `linkstorage.db` (full consistent SQLite snapshots) and `wwwroot/uploads` (incremental add/change/delete synchronization) to GitHub, Yandex Disk and a local folder provider, with throttled change-triggered backups and pending changes included in the next allowed backup.
- Backup settings API (`GET /api/backup`, `PUT /api/backup/settings`, `POST /api/backup/restore`) with validation, masked secrets in responses and gitignored `backup-settings.json` persistence.
- Startup restore of the database and uploads when backups are configured and local storage is empty, plus manual restore with atomic overwrite and restart using the original command-line arguments and working directory.
- Backup configuration and restore guide in `docs/backup.md`.
- Backup settings section in the Settings page with controls for copies, throttle interval, vault paths, encryption secrets and provider enable/root/token/settings; inline validation errors; masked secrets; status summary with the latest backup/restore results; and a **Restore backup** button with confirmation that waits for the restart and reconnects.
- `restartScheduled` flag in backup status so the UI can detect the post-restore restart like the update install flow; automated backend tests assert the flag and `docs/backup.md` documents manual checks for save, validation and restore flows.

### Fixed

- Manual restore now starts the replacement instance through a helper that waits for the old process to exit, reports restart failures distinctly from restore failures, and leaves restored data intact when restart scheduling fails.
- Failed backups retry automatically after the throttle interval while pending changes remain.
- Local backup provider validation rejects roots that overlap the application content root or uploads directory, and null provider entries return `400` instead of `500`.
- Backup and restore error messages in status and logs redact configured secrets and environment tokens, and the backup worker drains cleanly on shutdown.

## [0.9.0] - 2026-12-26

### Changed

- New LinkStorage icon: a blue document with a folded corner, a white person circle and a magenta tag square connected in a triangle on a dark navy background.
- UI palette aligned with the icon: background `#171b25`, elevation surfaces and the blue `#7aa2ff` link accent were retuned, and `#e91e8c` is now the brand accent for primary buttons, focus rings, checked controls, active navigation, selected filters and toasts.

## [0.8.4] - 2026-12-26

### Changed

- On narrow screens, the server status indicator and update message now stay on the same top-bar row as the LinkStorage logo and name, with navigation wrapped below.

### Fixed

- Number inputs, including the `Interval (minutes)` field in Settings, now use the same dark form-field styling as the other inputs.
- The README license badge URL now targets the `master` branch explicitly, bypassing the stale cached "repo not found" response.

## [0.8.3] - 2026-12-26

### Fixed

- UI icons now render as inline SVG instead of emoji glyphs, fixing emoji showing as empty squares on systems without an emoji font.

## [0.8.2] - 2026-12-26

### Fixed

- Updating now restarts `LinkStorage.Web` with the original command-line arguments and working directory, so apps started with custom `--urls` (for example port `5098`) keep listening on the same address instead of falling back to port `5000`.
- Private GitHub repository update downloads now use GitHub API asset URLs with `Accept: application/octet-stream` and the bearer token instead of `browser_download_url`, which returned `404 Not Found` for private releases.

## [0.8.1] - 2026-12-26

### Added

- Server connection status indicator in the top-right corner of the top bar (green when connected, red when unavailable), backed by `GET /api/health`.
- `LICENSE` (MIT), `icon.png` and `docs/` guides for configuration, API and updates.

### Changed

- Update settings and update-check controls use the `⬆️` and `🔄` icons respectively.
- README formatted with the standard header, badge, icon and section structure.

## [0.8.0] - 2026-12-25

### Added

- Settings page with a separate **Updates** section: check mode (manual, on startup or at a configurable interval), browser notifications while the app is open, and an update download folder setting saved in a local JSON file.
- GitHub Releases update checking, downloading and installing through `AppUp` and `AppUp.GitHub`, with `GET /api/updates`, `PUT /api/updates/settings`, `POST /api/updates/check`, `POST /api/updates/download` and `POST /api/updates/install`.
- Top-bar new-version message next to the main navigation, plus browser notifications when an update is available.
- `src/LinkStorage.Updater` helper published under `updater/` that waits for the web app to exit, applies the downloaded update and restarts it cleanly; the browser reloads once the server is back.
- GitHub Actions workflow `.github/workflows/publish-release.yml` that publishes the self-contained Windows x64 archive `LinkStorage-<version>-win-x64.zip` to GitHub Releases on `LinkStorage-*` tags or manual dispatch.

## [0.7.4] - 2026-11-24

### Added

- Every checkbox list (tags, people, link types and topics in search forms and the link editor) now starts with a live filter field. When the typed name is not in the list, a "+" button creates it without losing unsaved form data.
- The Taxonomy page now has live filters for link types, tags and topics; the existing add field creates entries that are missing from the filtered list.
- New people can be created directly from the People checklist using `First Last` or `Last, First` names (details default to `unspecified` gender and can be edited later).

## [0.7.3] - 2026-11-24

### Added

- `icon.ico` is now the Windows icon of `LinkStorage.Web.exe`.
- The same icon replaces the `LS` text in the UI header.

### Changed

- Expanded `.gitignore` so build output, test results, databases, uploaded files, local secrets and IDE/OS files stay out of the repository.

## [0.7.2] - 2026-11-23

### Added

- Favicon `icon.ico`.

### Changed

- All control icons and emoji are rendered as monochrome white glyphs.

## [0.7.1] - 2026-11-23

### Changed

- People **List** mode now arranges each card in a single row: avatar, name with metadata, links toggle, edit and delete buttons.
- Removed the long People filter help text.

## [0.7.0] - 2026-11-23

### Added

- Optional images for links: file upload, image URL or clipboard paste in the link form, a thumbnail on link cards, and `POST /api/links/{id}/image`, `POST /api/links/{id}/image-url`, `DELETE /api/links/{id}/image` endpoints. Stored images are removed when replaced or when the link is deleted.
- `AddLinkImage` migration for the `Links.ImagePath` column.
- Icon-first UI controls with `title` and `aria-label` text for hover and screen readers.

### Changed

- People **List** mode is now substantially more compact vertically (smaller avatar, badges, actions and spacing).
- Upload configuration now applies to both link images and person avatars.

## [0.6.0] - 2026-11-23

### Added

- Richer person cards showing avatar, professions, gender, age and linked-item count, with an expandable list of related links.
- Clickable avatar and name on person cards open the person detail page.
- Avatar editing (file upload, image URL, clipboard paste and remove) integrated into the common person create/edit form.
- Two-mode profession editor in the person form: a form mode with a profession dropdown, non-removable required fields and an "Add field" button, plus a raw JSON mode; both modes stay in sync.
- Dynamic People filter: Query and a multi-select tag checklist (same control as Search links) are always shown, and extra filter fields are added/removed with a "+" button. Gender can now be filtered directly.
- Repeatable People attribute filters: several profession/attribute blocks can be combined in one query via the `filters` JSON parameter, with profession and attribute suggestions.
- `GET /api/professions` endpoint exposing each profession's required attributes from `profession-schemas.json` at runtime.
- Attribute value filter (`value=`) with case-insensitive substring matching; combine with `profession` and `attr` for filters such as `driver/driving_license/A2` or `actor/genres/comedy`. `Min`/`Max` cover numeric ranges such as `height` 170–175.

### Changed

- Person cards no longer show Bio; it remains on the person detail page.
- Selecting multiple tags in Search links or People now requires all selected tags (AND instead of OR).

## [0.5.0] - 2026-11-23

### Added

- Required `gender` field on people, validated on create/update/import and included in person search and UI forms/details.
- Optional `language` field on links, persisted through the API and shown as a badge in the UI.
- `AddGenderAndLinkLanguage` migration that backfills existing people with `unspecified`.

### Fixed

- Person detail view no longer fails with `facts.map is not a function`; the pre-rendered facts string is inserted directly.

## [0.4.0] - 2026-11-23

### Added

- Flexible person profiles with multiple professions stored as JSON in an owned `PersonProfile`.
- External `profession-schemas.json` with per-profession required attributes and runtime reload; unknown professions are saved with a warning.
- Fixed person fields: last/first/middle name, birth/death dates, birth place, nationality and citizenship.
- Profession and nested attribute filters (`profession`, `attr`, `min`, `max`) on `GET /api/people` and `GET /api/people/search`.
- Idempotent `POST /api/import/people` for LLM-generated person data.
- `ReplacePersonProfile` migration that preserves names, birth dates and existing measurements in JSON.

### Changed

- People UI now edits fixed fields and professions JSON and filters by profession attributes.

## [0.3.0] - 2026-11-22

### Added

- Extended person profiles: first/last name, date of birth, height, weight, chest, waist, hips, biceps and body fat with validation.
- Dedicated paged people search with text, name, birth-date range, measurement range and tag filters.
- People page display modes: list, small cards and medium cards (saved locally).
- Person detail view with profile facts and all related links.
- `GET /api/people/{id}/links` and `GET /api/people/search` endpoints.
- `AddPersonProfile` migration that preserves existing person names by splitting them into first and last name.

## [0.2.0] - 2026-11-22

### Added

- Person avatars from an image URL or an image pasted from the clipboard, in addition to file upload.
- Automatic tag creation from `#tag` masks in link titles and descriptions.
- Clickable tag badges that apply or remove the corresponding search filter.

## [0.1.0] - 2026-11-22

### Added

- ASP.NET Core 10 backend with EF Core Code First and SQLite migrations.
- Link, LinkType, Tag, Topic, Person and ReadingList models with many-to-many relationships.
- FTS5 full-text search with bm25 title weighting and triggers for index synchronization.
- Search filters for tags, people, types, topics and reading-list read/unread status.
- REST CRUD endpoints, person photo upload, reading-list progress and bulk read/reset operations.
- Vanilla HTML/CSS/JS dark-theme UI.
- xUnit unit and integration tests with coverage collection.
