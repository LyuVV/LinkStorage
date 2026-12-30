# API

## Endpoints

| Area | Endpoints |
| --- | --- |
| Health | `GET /api/health` returns `{"status":"ok"}` for the UI server connection indicator |
| Links | `GET/POST /api/links`, `GET/PUT/DELETE /api/links/{id}`, `POST /api/links/{id}/image`, `POST /api/links/{id}/image-url`, `DELETE /api/links/{id}/image` |
| People | `GET/POST /api/people`, `GET/PUT/DELETE /api/people/{id}`, `GET /api/people/{id}/links`, `POST/DELETE /api/people/{id}/photo`, `POST /api/people/{id}/photo-url` |
| Taxonomy | `GET/POST /api/link-types`, `/api/tags`, `/api/topics`; `PUT/DELETE /{id}` |
| Reading lists | `GET/POST /api/reading-lists`, `GET/PUT/DELETE /{id}`, `POST /{id}/links`, `DELETE/PATCH /{id}/links/{linkId}`, `POST /{id}/read-all`, `POST /{id}/reset` |
| Search | `GET /api/search?q=...&tagIds=1,2&personIds=...&linkTypeIds=...&topicIds=...&readingListId=...&readStatus=read\|unread&page=1&pageSize=20` |
| People search | `GET /api/people/search?q=...&lastName=...&firstName=...&middleName=...&birthPlace=...&nationality=...&citizenship=...&gender=female&birthDateFrom=...&birthDateTo=...&filters=[...]&tagIds=1,2&page=1&pageSize=20` (`q` also matches gender) |
| Profession filter | `GET /api/people?filters=[{"profession":"athlete","attribute":"height","min":180}]` (also accepts the legacy `profession`/`attr`/`value`/`min`/`max` parameters) |
| Profession schemas | `GET /api/professions` lists required attributes per profession from `profession-schemas.json` at runtime |
| People import | `POST /api/import/people` accepts a person object or an array; idempotent on last name, first name and birth date |
| Updates | `GET /api/updates`, `PUT /api/updates/settings`, `POST /api/updates/check`, `POST /api/updates/download`, `POST /api/updates/install` |
| Backups | `GET /api/backup`, `PUT /api/backup/settings`, `POST /api/backup/restore` |

## Search

Search uses an FTS5 external-content table (`LinkSearch`) over `Links.Title` and `Links.Description` with `bm25(LinkSearch, 5.0, 1.0)`, so title matches rank higher. Triggers keep the index synchronized on insert, update and delete. Filters are composed with EF Core queries over the many-to-many tables; for multiple tag IDs the query counts matching tags and keeps only items where the count equals the number of selected tags.

Selecting several tags in either Search links or People uses AND semantics: an item must carry every selected tag (`tagIds=1,2`).

## Attribute Filters

Attribute filters combine `profession` and `attr` with either `value` (case-insensitive substring match, works for comma-separated values) or `min`/`max` (inclusive numeric range). Several filters can be passed as a JSON array in `filters`; every filter must match:

```text
GET /api/people?profession=driver&attr=driving_license&value=A2
GET /api/people?filters=[{"profession":"driver","attribute":"driving_license","value":"A2"},{"profession":"actor","attribute":"genres","value":"comedy"},{"profession":"actor","attribute":"height","min":170,"max":175}]
```

The same parameters work on `GET /api/people/search`. In the UI, use **Add filter** on the People page to create as many profession/attribute blocks as needed; profession suggestions come from `GET /api/professions`, and attribute suggestions update when a profession is entered. An attribute filter requires a profession.

## Updates

Update status and settings responses are documented in [Updates and Releases](updates.md). Settings validation accepts check modes `manual`, `startup` and `interval`, an interval from 1 to 10080 minutes, and an optional download folder path.

## Backups

Backup status, settings and restore behavior are documented in [Backups](backup.md). `GET /api/backup` returns the enabled flag, masked settings, `restartScheduled` and the last backup/restore results; `PUT /api/backup/settings` validates and saves settings; `POST /api/backup/restore` restores the latest backup and restarts the app, returning `400` with an error message when restore fails.
