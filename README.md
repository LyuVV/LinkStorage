# LinkStorage

A minimal link-storage web app: save links with tags, people, topics and types, organize them into reading lists, and search with SQLite FTS5 (bm25 ranking, higher weight on titles). The backend is ASP.NET Core 10 with EF Core (Code First, migrations); the UI is plain HTML, CSS and JavaScript using `fetch`.

Links have an optional language field (for example `en`) shown as a badge on each link and an optional image shown as a thumbnail on each link card. Hashtags such as `#database` in a link title or description are converted into tags automatically. Tag badges can be clicked to filter the search results. Link images and person avatars can be uploaded from a file, pasted from the clipboard, or loaded from an image URL.

The Settings page checks GitHub Releases through AppUp/AppUp.GitHub, downloads the `LinkStorage-<version>-win-x64.zip` release asset and installs it with a clean restart. Checking can be manual, on startup or at a configurable interval; browser notifications, the download folder and an in-app top-bar reminder about a new version are also available.

People have fixed biographical fields (last/first/middle name, required gender, birth/death dates and places, nationality, citizenship, photo and bio) plus flexible, schema-driven profession attributes stored as JSON. A person can have several professions at once, each with its own attribute set. New professions and attributes are added by editing `src/LinkStorage.Web/profession-schemas.json` at runtime — no rebuild or migration needed.

The People page shows rich person cards with an avatar, professions, gender, age and linked-item count; clicking the avatar or name opens the person detail view, and a "Show links" toggle reveals the related links inline. Bio appears only on the person detail page. The compact **List** mode shows each person in one row: avatar, name with metadata, links toggle, edit and delete buttons. The person create/edit form edits the avatar in the same dialog (file, URL, clipboard paste or remove) and offers a two-mode profession editor: form mode with a profession dropdown, non-removable required fields and an "Add field" button, or raw JSON mode. The People filter always shows a Query field and a multi-select tag checklist (same control as Search links), supports several repeatable attribute filters at once, and has a "+" button to add any other filter field on demand. Selecting several tags keeps only items that have all of them.

UI controls are icon-first (emoji rendered as monochrome glyphs) with `title` and `aria-label` text for hover and screen readers. `icon.ico` is used as the favicon, the Windows icon of `LinkStorage.Web.exe`, and the header mark in place of text.

Every multi-select list (tags, people, link types and topics) has a text field on its first row that filters the entries as you type. If the typed name is absent, the "+" button (or Enter) creates it in place and automatically selects it; search and editing forms keep all other unsaved values. For people, enter `First Last` or `Last, First`; quick-created profiles use `unspecified` gender and can be edited later. The Taxonomy page uses the same live filtering, with its existing add field for missing entries.

## Requirements

- .NET 10 SDK
- `dotnet-ef` 10.x (only needed to create/apply migrations manually): `dotnet tool install --global dotnet-ef --version 10.0.7`

Third-party packages: `Microsoft.EntityFrameworkCore.Sqlite`, `SQLitePCLRaw.bundle_e_sqlite3`, `AppUp`, `AppUp.GitHub`, `System.CommandLine` (updater helper), and for tests `xunit`, `Microsoft.AspNetCore.Mvc.Testing`, `coverlet.collector`, `Microsoft.NET.Test.Sdk`.

## Run

```bash
dotnet restore LinkStorage.sln
dotnet build LinkStorage.sln
dotnet run --project src/LinkStorage.Web
```

Open <http://localhost:5000> (or the URL printed in the console). Migrations are applied automatically at startup, including the raw SQL that creates the FTS5 table and its triggers. To apply them manually instead:

```bash
dotnet ef database update --project src/LinkStorage.Web --startup-project src/LinkStorage.Web
```

Set `ASPNETCORE_ENVIRONMENT=Development` to load sample data on an empty database (development settings set `SeedSampleData` to `true`).

## Configuration

`src/LinkStorage.Web/appsettings.json`:

| Setting | Purpose |
| --- | --- |
| `ConnectionStrings:Default` | SQLite connection string (default: `Data Source=linkstorage.db`) |
| `SeedSampleData` | Seeds sample links/people/lists when the database is empty |
| `Uploads:Directory` | Upload folder relative to the content root (`wwwroot/uploads`) |
| `Uploads:MaxBytes` | Maximum image upload size for link images and person avatars (default 5 MiB) |
| `Uploads:AllowedExtensions` | Allowed image file extensions |
| `Updater:CurrentVersion` | Installed application version compared with GitHub Releases |
| `Updater:Source` | GitHub source (`Owner: LyuVV`, `Repository: LinkStorage`); optional token is read from `APPUP_GITHUB_TOKEN` |
| `UpdateSettings:FilePath` | JSON file storing user update settings (default `update-settings.json`, ignored by Git) |
| `UpdateSettings:RestartDelayMilliseconds` | Delay before the web app exits so the HTTP response can flush (default 1000) |

Update settings are saved from the Settings page and are not edited in `appsettings.json`: check mode (`manual`, `startup`, `interval`), check interval in minutes (1–10080), browser notifications, and the update download folder (empty uses `%TEMP%\LinkStorage\Updates`).

Profession validation rules live in `src/LinkStorage.Web/profession-schemas.json` (loaded with change tracking):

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

Attribute filters combine `profession` + `attr` with either `value` (case-insensitive substring match, works for comma-separated values) or `min`/`max` (inclusive numeric range). Several filters can be passed as a JSON array in `filters`; every filter must match:

```text
GET /api/people?profession=driver&attr=driving_license&value=A2
GET /api/people?filters=[{"profession":"driver","attribute":"driving_license","value":"A2"},{"profession":"actor","attribute":"genres","value":"comedy"},{"profession":"actor","attribute":"height","min":170,"max":175}]
```

The same parameters work on `GET /api/people/search`. In the UI, use **Add filter** in the People filter to create as many profession/attribute blocks as needed; profession suggestions come from `GET /api/professions`, and attribute suggestions update when a profession is entered. An attribute filter requires a profession. The legacy `profession`/`attr`/`value`/`min`/`max` parameters remain supported as a single filter.

Selecting several tags in either Search links or People uses AND semantics: an item must carry every selected tag (`tagIds=1,2`).

No secrets are stored in configuration.

## API

| Area | Endpoints |
| --- | --- |
| Links | `GET/POST /api/links`, `GET/PUT/DELETE /api/links/{id}`, `POST /api/links/{id}/image`, `POST /api/links/{id}/image-url`, `DELETE /api/links/{id}/image` |
| People | `GET/POST /api/people`, `GET/PUT/DELETE /api/people/{id}`, `GET /api/people/{id}/links`, `POST/DELETE /api/people/{id}/photo`, `POST /api/people/{id}/photo-url` |
| Taxonomy | `GET/POST /api/link-types`, `/api/tags`, `/api/topics`; `PUT/DELETE /{id}` |
| Reading lists | `GET/POST /api/reading-lists`, `GET/PUT/DELETE /{id}`, `POST /{id}/links`, `DELETE/PATCH /{id}/links/{linkId}`, `POST /{id}/read-all`, `POST /{id}/reset` |
| Search | `GET /api/search?q=...&tagIds=1,2 (all tags)&personIds=...&linkTypeIds=...&topicIds=...&readingListId=...&readStatus=read|unread&page=1&pageSize=20` |
| People search | `GET /api/people/search?q=...&lastName=...&firstName=...&middleName=...&birthPlace=...&nationality=...&citizenship=...&gender=female&birthDateFrom=...&birthDateTo=...&filters=[...]&tagIds=1,2 (all tags)&page=1&pageSize=20` (`q` also matches gender) |
| Profession filter | `GET /api/people?filters=[{"profession":"athlete","attribute":"height","min":180}]` (also accepts the legacy `profession`/`attr`/`value`/`min`/`max` parameters) |
| Profession schemas | `GET /api/professions` (required attributes per profession, read from `profession-schemas.json` at runtime) |
| People import | `POST /api/import/people` (a person object or an array of them; idempotent on last name + first name + birth date) |
| Updates | `GET /api/updates`, `PUT /api/updates/settings`, `POST /api/updates/check`, `POST /api/updates/download`, `POST /api/updates/install` |

Search uses an FTS5 external-content table (`LinkSearch`) over `Links.Title` and `Links.Description`, with `bm25(LinkSearch, 5.0, 1.0)` so title matches rank higher. Triggers keep the index in sync on insert/update/delete. Filters are composed with EF Core queries over the many-to-many tables; for multiple tag IDs the query counts matching tags and keeps only items where the count equals the number of selected tags.

## Updates and releases

The **Settings** view has a separate **Updates** section with the current version, last check result, release notes and actions to check, download and install. When an update is available, a new-version message appears in the top bar next to the navigation; browser notifications can be enabled in the same section. Installing launches `updater\LinkStorage.Updater.exe` (published from `src/LinkStorage.Updater`), which waits for `LinkStorage.Web` to exit, applies the archive and restarts the app while the browser reloads when the server is back.

`.github/workflows/publish-release.yml` publishes a Windows x64 release archive on a `LinkStorage-*` tag push or a manual `workflow_dispatch` run. It publishes `src/LinkStorage.Web` self-contained for `win-x64`, rewrites `Updater:CurrentVersion` in the packaged `appsettings.json` to the requested version, and uploads `LinkStorage-<version>-win-x64.zip` to the GitHub release `LinkStorage-<version>`.

## Tests

```bash
dotnet test LinkStorage.sln --collect:"XPlat Code Coverage"
```

Unit tests cover query/ID/hashtag/URL parsing and update settings validation/persistence; integration tests use `WebApplicationFactory` with an isolated SQLite database and cover search ranking, filters, CRUD/FTS synchronization, hashtag tags, reading-list progress, file/URL avatars, file/URL link images, required gender validation, optional link language, fixed-field and profession/attribute filters, idempotent import, person-to-link lookup, update check/download/install flows and background update scheduling.

## Project layout

```text
src/LinkStorage.Web/
  Data/          DbContext, migrations, sample-data seeder
  Endpoints/     Minimal API endpoint groups
  Models/        Entities and DTOs
  Options/       Upload and profession-schema configuration
  Search/        FTS query and ID parsing helpers
  Services/      Link/person search, mapping, upload and named-entity logic
  Services/Updates/  Update settings, AppUp orchestration, scheduling and installer launcher
  Migrations/    Code First migrations (FTS5 SQL in AddFullTextSearch)
  wwwroot/       index.html, app.js, styles.css, uploads/
src/LinkStorage.Updater/  Update install helper packaged under updater/
tests/LinkStorage.Tests/
.github/workflows/  Release publishing workflow
```
