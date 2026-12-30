# LinkStorage

[![License](https://img.shields.io/github/license/LyuVV/LinkStorage.svg?branch=master)](https://github.com/LyuVV/LinkStorage/blob/master/LICENSE)

<img src="icon.png" alt="icon.png" width="128">

A minimal self-hosted link-storage web app for saving links with tags, people, topics, link types and reading lists. The backend is ASP.NET Core 10 with EF Core and SQLite FTS5; the UI is dependency-free HTML, CSS and JavaScript.

## Overview

LinkStorage ranks search results with BM25 (titles weighted higher), converts `#hashtags` into tags, and offers optional link language badges and cover images. People have fixed biographical fields plus schema-driven professions, and the Settings page checks GitHub Releases through AppUp and AppUp.GitHub to download and install updates with a clean restart.

## Features

- Links with tags, people, topics, link types, optional language and images from a file, URL or clipboard.
- Automatic tag creation from `#hashtags` in titles and descriptions, with clickable tag filters.
- SQLite FTS5 full-text search with BM25 ranking, faceted filters and AND semantics for multiple selected tags.
- People with fixed biographical fields, flexible JSON professions, dynamic attribute filters and card/list views.
- Reading lists with read/unread progress, bulk mark-all-read and reset actions.
- Settings page with configurable update checks, browser notifications, a download folder, a top-bar new-version notice and a separate Backup section for DistributedVault settings, validation, masked secrets and restore with confirmation and reconnect after restart.
- Optional distributed backups of the SQLite database and uploads to GitHub, Yandex Disk and/or a local folder through DistributedVault, with throttled change-triggered backups, startup restore into empty storage and manual restore with restart.
- Server connection status indicator in the top-right corner of the top bar (green when connected, red when unavailable).
- Icon-first controls with `title`/`aria-label` labels, a dark Material-style theme and a Windows application icon.

## Requirements

- .NET 10 SDK for building from source.
- Windows x64 for the published self-contained release and update installer.
- `dotnet-ef` 10.x (optional) to create or apply migrations manually: `dotnet tool install --global dotnet-ef --version 10.0.7`.

Third-party packages: `Microsoft.EntityFrameworkCore.Sqlite`, `SQLitePCLRaw.bundle_e_sqlite3`, `AppUp`, `AppUp.GitHub`, `System.CommandLine`, `DistributedVault.Engine`, `DistributedVault.Providers.GitHub`, `DistributedVault.Providers.Yandex`, `DistributedVault.Providers.LocalFileSystem`; tests use `xunit`, `Microsoft.AspNetCore.Mvc.Testing`, `coverlet.collector`, `Microsoft.NET.Test.Sdk` and `DistributedVault.Providers.InMemory`.

## Installation

Download `LinkStorage-<version>-win-x64.zip` from [GitHub Releases](https://github.com/LyuVV/LinkStorage/releases), extract it and run `LinkStorage.Web.exe`. The archive is self-contained and does not require a separate .NET runtime.

When the repository is private, set a GitHub token with `Contents: Read` access before starting the app so update checks can list releases:

```powershell
$env:APPUP_GITHUB_TOKEN = "<token>"
.\LinkStorage.Web.exe
```

## Usage

Run the web app from source:

```bash
dotnet run --project src/LinkStorage.Web
```

Open <http://localhost:5000> (or the URL printed in the console). Migrations run automatically on startup; create links, people, lists and taxonomy entries from the navigation bar. Set `ASPNETCORE_ENVIRONMENT=Development` to seed sample data into an empty database. Update checks, downloads and installation are described in [Updates and Releases](docs/updates.md).

## Configuration

Settings live in `src/LinkStorage.Web/appsettings.json`, and profession validation rules live in `src/LinkStorage.Web/profession-schemas.json`. See [Configuration](docs/configuration.md) for all keys, user update and backup settings and schema rules. Endpoint and filter references are in [API](docs/api.md), and backup setup and restore behavior are in [Backups](docs/backup.md).

## Build & run

```bash
dotnet restore LinkStorage.sln
dotnet build LinkStorage.sln
dotnet test LinkStorage.sln --collect:"XPlat Code Coverage"
dotnet run --project src/LinkStorage.Web
```

Publishing a Windows x64 release archive is automated by `.github/workflows/publish-release.yml` on `LinkStorage-*` tags or manual dispatch.

## Repository layout

```text
src/LinkStorage.Web/      ASP.NET Core web app, endpoints, services, wwwroot UI and migrations
src/LinkStorage.Updater/  Update install helper packaged under updater/
tests/LinkStorage.Tests/  xUnit unit and integration tests
docs/                     Configuration, API and update guides
.github/workflows/        Release publishing workflow
```

## Notes & limitations

- The web UI is plain HTML, CSS and JavaScript and needs no Node.js build step.
- Update installation targets Windows x64 and replaces files in the application folder; keep it in a writable directory.
- No secrets are stored in `appsettings.json`; provide the optional GitHub update token through `APPUP_GITHUB_TOKEN`. Backup provider tokens and encryption keys are stored in the gitignored `backup-settings.json` file managed by the Settings API, or supplied through provider environment variables.

## Documentation

- [Configuration](docs/configuration.md)
- [API](docs/api.md)
- [Updates and Releases](docs/updates.md)
- [Backups](docs/backup.md)

## License

MIT. See [LICENSE](LICENSE).
