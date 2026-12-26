# Updates and Releases

## Update Checks

The **Settings** page has a separate **Updates** section showing the current version, last check result, release notes and actions to check, download and install. Update checks use `AppUp` and `AppUp.GitHub` against the configured GitHub repository. Save update settings with the `⬆️` button and check for updates with the `🔄` button.

Check frequency is configured on the Settings page: manually, on startup or at a configurable interval. When an update is available, a new-version message appears in the top bar next to the navigation, and browser notifications can be enabled for the app while it is open. The update settings fields are documented in [Configuration](configuration.md).

For a private repository, set `APPUP_GITHUB_TOKEN` to a token with `Contents: Read` access before starting the app. Without a token GitHub returns `404 Not Found` for the private release list. Release metadata and private asset downloads are requested from the GitHub API using that token; private assets are fetched through their API asset URL with `Accept: application/octet-stream`.

## Installing an Update

Downloading stores the release archive `LinkStorage-<version>-win-x64.zip` in the configured download folder, or `%TEMP%\LinkStorage\Updates` when the folder is empty. Installing launches `updater\LinkStorage.Updater.exe`, which is published from `src/LinkStorage.Updater` under `updater/`.

The helper waits for `LinkStorage.Web` to exit, applies the archive and restarts the app with the same command-line arguments and working directory as the previous process (for example `--urls http://127.0.0.1:5098`). After launching the helper, the web app stops after `UpdateSettings:RestartDelayMilliseconds` so the install response can flush. The browser polls the server, watches the top-right connection indicator turn red while the server is unavailable, and reloads the page once the server is back.

## Publishing a Release

The workflow `.github/workflows/publish-release.yml` publishes a release archive on a `LinkStorage-*` tag push or a manual `workflow_dispatch` run with a version input. It performs these steps:

- Publishes `src/LinkStorage.Web` self-contained for `win-x64`, including `updater/LinkStorage.Updater.exe`.
- Rewrites `Updater:CurrentVersion` in the packaged `appsettings.json` to the release version.
- Packages the output as `LinkStorage-<version>-win-x64.zip`.
- Creates or updates the GitHub release `LinkStorage-<version>` and uploads the archive asset.

Use tags such as `LinkStorage-0.8.4` so the tag matches `Updater:TagPrefix` (`LinkStorage-`) and the workflow trigger.
