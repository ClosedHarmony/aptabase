# Product analytics capability contract

## Self-hosted ClickHouse query bounds

The dashboard metrics, periodic and `top-*` endpoints under `/api/_stats/`
require both `startDate` and `endDate` or one UTC `period` preset. For example,
use `period=7d` or `startDate=2026-01-01&endDate=2026-01-31T23:59:59Z`.
The error list, error types and `/api/_export/download` require both dates.
Invalid, equal, reversed, incomplete and over-365-day ranges return HTTP 400.
Dates must fit ClickHouse DateTime (unsigned Unix seconds). These legacy
queries include both endpoints at second precision. Product reports retain
their exclusive end. Previously saved dashboard `all` selections now display
the last 365 days. REST and MCP reject `period=all` even on unlimited plans.
OAuth stats without date arguments retain their explicit 24-hour server
preset. Historical OAuth sessions require a range or preset. Plan limits and
the seven-day OAuth hourly limit continue to apply.

| Query | Time and maximum result |
| --- | --- |
| Metrics and periodic | One row per comparison interval and up to 8,761 hourly buckets including both endpoints |
| Top dimensions and properties | 100 dimensions and 1,000 property combinations. OAuth breakdown defaults to 10 and accepts 1–100 |
| Live sessions and geography | Last hour, 6 sessions and 1,000 regions |
| Historical sessions | 10 sessions per page. Dashboard cursors paginate within the last 365 days. OAuth cursors stay within the requested range. Counts and duration reflect events inside the window |
| Session details | Last 365 days, one session. `eventsCount` covers all matching events. Timeline arrays contain at most 1,000 events and may be incomplete |
| Errors | 1–100 rows, default 50, offset 0–10,000. Count returns one row and types return up to 50. ID lookup covers the last 365 days and returns at most one row |
| Audiences and product reports | 1–365 days. Membership checks read 1,001 identities to detect overflow above 1,000. Reports return at most 100 rows |
| Raw CSV and Parquet | 1,000,000 events per download. The preflight reads up to 1,000,001 matches and returns HTTP 413 on overflow. Split large downloads by time. The download query independently caps rows. Concurrent ingestion can change the data between these reads |
| Monthly usage | Current and preceding 59 months, up to 60 rows. Dashboard Debug displays 5 and OAuth displays 12 per mode |
| Billing | Current month total, 7 months of history, or one month per notification job. The job refuses partial billing results above 100,000 apps |

Limits bound returned rows and event time. They do not impose a universal
byte or CPU budget on intermediate aggregates. No schema or configuration
change is needed. Deploy the templates, API and dashboard together. Restore
the previous image to roll back, which restores the former unbounded queries.
Hosted Tinybird pipes have separate deployment and validation requirements.

## Dashboard reports

Open **Product reports** from either Dashboard (`/:id/reports`). The page
uses the existing signed-in session and selected build mode. Switching modes
resets the report filters and selects a separate cache. Report filters are
independent of the Dashboard filters. Dates cover whole UTC calendar days,
including the selected end date. The API receives the next midnight as its
exclusive end. The default covers 60 days including today, with a maximum of
365 days and 100 output rows. Download JSON uses the same filters and limits.

Retention uses the first active day in the range. The table hides counts for
incomplete follow-up days. Conversion rates use all active identities in the
group. Funnel rates compare consecutive steps. Choose Users or Sessions to
set the identity used for those calculations.

Owners can save a conversion or a funnel of 2–10 ordered events. Choose
**Current audience** under Group by to create an audience with event and
property conditions or refresh its membership. Saving a definition does not
calculate membership. Refresh updates the shared snapshot used by all readers,
including reports about past dates. If more than 1,000 identities match,
the previous snapshot remains in place. Shared readers can view reports.

Release retains `/api/_apps/{appId}`. For Debug, use `/api/_apps/{appId}/debug`
before `/conversions`, `/funnels`, `/retention`, `/revenue-estimate` and
`/audiences`, including all subroutes. For example, use
`GET /api/_apps/{appId}/debug/retention?from=2026-01-01&to=2026-02-01`.
Use the original app ID for both. Permissions are shared. Definitions,
membership and event data are separate. A definition ID from another mode
returns 404 on report or snapshot lookup. Debug downloads use
`product-report-debug.json`.

Postgres migration 0025 assigns existing definitions to Release. Migration
0026 installs the compatibility views and seeds the presets. For active
apps named `Luotopia` (case insensitive, trimmed), it adds the following
defaults. New apps with that name receive them on creation. Renaming an app
does not change saved reports. Matching goals, serialized steps and audience
names are preserved. Audiences use the first event of each pair over 30 days
and need an owner refresh before use. Each second event is a conversion.

| Mode | Ordered funnel events | Default dashboard charts |
| --- | --- | --- |
| Release | `course_view` → `review_submit`, `friend_link_create` → `friend_link_share` | Course activity including `schedule_view`, Friend links |
| Debug | `app_open` → `screen_view`, `app_background` → `app_foreground` | App lifecycle, Navigation and identity |

Funnel steps must occur in different seconds. Missing events produce no
observations. Custom layouts remain browser-local. Existing layouts take
precedence in Release. Debug uses its own layout per app. No new environment
variables or ClickHouse migrations are required.

### Image rollback across report modes

Back up Postgres before deploying. Use the normal single-service Compose
rollout. Migration 0026 renames the three definition tables with a `_by_mode`
suffix. The original names become writable Release-only views with a check
option. Existing foreign keys and membership snapshots keep their IDs. The
new application uses the underlying tables for partitioned reports. These
views provide compatibility for older application queries, not database role
isolation. The flags API deliberately uses the Release views.

On failure let `deploy/rollout.sh` restore the previous image **without
downgrading Postgres**. The pre-partition image (`40d0556`) continues to
read and edit Release definitions. Debug definitions and snapshots remain
stored until re-upgrade. Release presets remain visible. If 0026 fails on a
fresh upgrade from 0024, version 0025 has added only default-false columns.
No Debug presets are committed until the views are ready.

The intermediate development image `df66a41` uses the old names for Debug
and cannot serve Debug on schema 0026. Upgrade any existing development
database at 0025 to 0026 before testing image fallback. Never leave a
pre-partition image running on 0025 with Debug rows. An explicit database
downgrade requires stopping the service and backing up first. Reverting 0026
removes the views. Reverting 0025 deletes Debug snapshots and definitions.

To verify a release, use a disposable Compose project with its own Postgres,
ClickHouse, MailCatcher and HTTPS proxy. Never inject failures on a live host.

1. Start `40d0556`, create Luotopia, ingest `course_view`, `review_submit`
   in Release and `app_open`, `screen_view` in Debug with distinct event IDs.
   Refresh a Release audience and retain the full members response.
2. In the isolated project only, configure the candidate with email and OIDC
   enabled. The rollout check requires OIDC alone. While the candidate is
   serving, refresh a Debug audience and save its members and definition IDs.
3. Require a failed rollout exit, restored image pin, healthy previous image
   with email disabled, and an unchanged Release snapshot. Check all three
   definition lists and request Debug IDs through the old Release routes.
   Reads, refresh and delete must return 404. Create a Release conversion
   and refresh the Release audience through the previous image.
4. Recreate the candidate with the same databases. Compare both snapshots,
   all four historical event IDs, Debug definition IDs and the newly created
   Release conversion. Run `docker compose down -v` only for that test project.

## Remote config by audience

Feature flags are the remote config values. Owners create them with
`POST /api/_flags` (`appId`, `key`, `value`, `environment`, optional
`audienceId`), list them with `GET /api/_flags/{appId}`,
change them with `PUT /api/_flags/{flagId}` and remove them with
`DELETE /api/_flags/{flagId}`. `audienceId` must name an audience of the same
app in Release. Debug audiences are rejected. `environment` is required and stored; delivery does not filter by it.
There is no dashboard page for flags yet; use the API.

Clients call `POST /api/v0/feature-flags` with the `App-Key` header and a JSON
body holding `installationId` and, when signed in, `accountId`. The response is
a list of `key` and `value` pairs and is never cached. `GET` on the same route
and `/api/v0/feature-flags/{key}` accept the same body for clients that can
send one; a request without a body receives only values without an audience.
Browsers must use `POST` because the CORS policy allows only `POST`.

- A value without an audience applies to every caller.
- A value with an audience applies only to active members of the audience's
  latest snapshot. Membership is keyed by the account when `accountId` is
  present, otherwise by the installation, as in events.
- For one key an audience value replaces the default. When several audiences
  apply, the most recently modified value wins.
- At most 50 keys are returned per app. Values are strings of at most 4,000
  characters.
- Identifiers must be opaque. Values that look like email addresses, phone
  numbers or credentials return 400.
- Requests are limited to 10 per second per address.

The App-Key is public, so anyone holding it can ask which values apply to an
identity they name. Never put secrets in flag values. The response reveals only
the values that apply to that identity.

Migration `0024` adds a nullable `audience_id` to `feature_flags` with a
cascading foreign key. Deleting an audience deletes its values, so a value meant
for a few never falls back to everyone. Flags without an audience behave as
before, which leaves the capability off until an audience is assigned. There are
no new environment variables.

Before rolling back the image or running migration `0024` down, back up and
delete all targeted rows. Check that `SELECT count(*) FROM feature_flags WHERE
audience_id IS NOT NULL` returns zero. Clearing `audienceId` would publish the
override to everyone. Older images ignore targeting, and the down migration
removes the foreign key and the column.

## Ingestion recovery

ClickHouse migration `0017` uses Unix second zero for an unknown `received_at`.
Parts written before `0009` can lack this column. ClickHouse evaluates its
default on read, so the old `now()` could make historical rows appear newly
received on every query. Filter on `toUnixTimestamp(received_at) > 0` for
receipt latency and use `timestamp` for event-time reports. Previously stored
values remain intact, including defaults already materialized by merges.
Both writers supply server receipt time explicitly. Leave the new default in
place on image rollback. Restoring `DEFAULT now()` reintroduces the drift.

Both v0 endpoints acknowledge admission to a volatile 10,000-event queue.
Admission failure returns 503. Keep the original IDs on retries. The writer
retains the current block (up to 1,000 events) inside that limit until the
database acknowledges the whole block. A failed attempt schedules another
after 1, 2, 4 and 8 seconds. After five failures the block is discarded and
its ID reservations released. Shutdown allows a 20-second cancellation budget
for draining. A crash, exhausted retries or an interrupted drain can lose data.
This queue does not provide durable or exactly-once delivery.

`Aptabase.Ingestion` exposes .NET counters `aptabase.ingestion.retries`
(scheduled retries), `aptabase.ingestion.recovered` (events) and
`aptabase.ingestion.dropped` (unconfirmed events tagged with `reason=exhausted`
or `shutdown`). Investigate any drop or sustained retry increase. Writer logs
include counts, queue depth and exception type without event payloads.

ClickHouse migration `0016-deduplicate-retried-blocks.sql` enables a 1,024-block
deduplication window on the self-hosted MergeTree table. The writer reuses the
same ordered rows after an ambiguous response. Legacy events receive a new ID
on admission to distinguish otherwise identical occurrences. Duplicate legacy
HTTP submissions without IDs cannot be recognized. To roll back, drain first,
deploy the previous image and restore the previous table setting (default
`ALTER TABLE events MODIFY SETTING non_replicated_deduplication_window = 0`).
The migration runner reapplies SQL at startup. No event data is removed.

## Property privacy

Ingestion checks event parameters (including stringified JSON and nested
values), user properties and account IDs. Restricted values include strings
containing `@`, mainland mobile numbers, international numbers with a `+`
prefix, 11–13 digit numbers beginning with `20`, bearer credentials, typical
JWTs and cookie or token assignments. Numeric properties are also checked.
This conservative policy can reject legitimate measurements matching those
patterns. Use controlled categories. Arbitrary usernames, unlabelled secrets
and other identifier formats cannot be detected reliably.

Single-event v0 requests and service batches return 400 on validation failure.
Public v0 batches omit invalid events. No schema changes or historical data
rewrite are involved. Reverting the image removes the additional checks.

## Quotas and service ingestion

Public `POST /api/v0/event` and `/api/v0/events` keep the 20 requests per
second limit per App-Key and resolved address. They accept `manual` and
`automatic` as client labels and store other sources as `legacy`. The
`luotopia_` event prefix is reserved. Prior rows with a claimed server label
are unverified. Do not use a source string alone to authorize business actions.

The authenticated `POST /api/v1/apps/{appId}/events` endpoint uses Aptabase's
existing OAuth service clients. Set `QUERY_API_ENABLED=true` only after
reviewing the Query API and MCP exposure. The Luotopia Compose variable is
`APTABASE_QUERY_API_ENABLED` (default false). An app owner creates a dedicated
service client using `POST /api/_apps/{appId}/clients` with the JSON body
`{"name":"Analytics writer","scopes":["events:write"]}`. Obtain a bearer token
through the existing OAuth client credentials flow. The write permission is
service-only. The client must still belong to the app owner. Never distribute
its secret or token to an app, browser or analytics payload.

Send a JSON array of 1–25 v0 events with a stable event ID per occurrence,
no debug events and a total request size at most 1 MiB. Example body

```json
[{"eventName":"job_completed","eventId":"job-42-completed","timestamp":"2026-12-21T08:00:00Z","sessionId":"job-42","systemProps":{"sdkVersion":"backend@1"}}]
```

Use a current UTC timestamp. The server assigns `server` to authenticated
service events. Only the service grant selected by `LUOTOPIA_INGESTION_CLIENT_ID`
(`APTABASE_LUOTOPIA_INGESTION_CLIENT_ID` in Compose, empty by default) receives
`luotopia_backend` and can submit `luotopia_` events. The value is the dedicated
client ID. Missing authentication yields 401, denied access 403 and invalid
payloads 400. Event ID deduplication is separate per trust level. This endpoint
does not verify payment records or change the unverified revenue report.

After validation and duplicate removal, per-process UTC minute budgets are
6,000 events per app, 1,500 per address across apps and 300 per app/session.
Each app can introduce 500 distinct event names and parameter or user property
keys combined per minute. Values do not count. A process holds at most 100,000
counter keys and 100,000 vocabulary entries per minute. A refused batch returns
429 with `Retry-After: 60`. Retry with the same IDs. Roll back by revoking
writer grants, clearing the backend client ID and restoring the prior image.
No OAuth database migration is needed.

Trusted service events are durably recorded in PostgreSQL before they enter the
in-memory writer queue. The unique key is `(app_id, source, event_id)`, so a
retry after process loss remains idempotent. Authorized writers may request
replay with `POST /api/v1/apps/{appId}/events/replay` and a JSON array of one to
25 event IDs. Replay loads the original payload, preserves its event ID and
source, and updates replay metadata. A replay is still subject to the normal
buffer and quota admission checks. The new table is migration 0027 and is safe
to roll back only after no replay requests remain in flight.

For bounded replication, `GET /api/_export/incremental` returns a page of raw
event rows and an opaque `nextCursor`. Pass that cursor as `cursor` on the next
request. Ordering is strictly `(timestamp,event_id)` with an exclusive cursor,
so equal-timestamp rows are neither duplicated nor skipped. Each request has a
required bounded date window and a limit from 1 to 10,000. The original
`/api/_export/download` endpoint remains unchanged.

## Recommended events

New wire names must match `^[A-Za-z][A-Za-z0-9_.-]{0,59}$` exactly. Names
are case sensitive. Use lower snake case for new catalog entries. This applies
to every service event (which requires `eventId`) and to public events with
an ID, positive version, source, consent state, account ID, installation ID
or user properties at the top level. The SDK trims surrounding whitespace
before sending. The server does not rename events.

Original v0 requests without these fields (including version zero) retain
display labels such as `Button Clicked` within the existing 60-character,
nonblank, no-control-character limits. The reserved `luotopia_` prefix is
checked case insensitively after leading whitespace, including for legacy
labels. No legacy input gains service permissions. Invalid format yields 400
for single and service requests. A public batch skips malformed names and
keeps valid events. A valid reserved name rejects the entire public batch.
No data migration is required. Reverting the image restores the previous
name validation and leaves stored labels unchanged.

The server publishes the supported event vocabulary at
`GET /api/_stats/recommended-events`. The endpoint uses the same app access
and rate limiting rules as the other statistics endpoints. Custom event names
remain accepted and receive the same validation, privacy filtering, size
limits, deduplication, and buffering as recommended events.

The current catalog contains `sign_up`, `login`, `search`, `share`,
`content_view`, `item_select`, `notification_open`, `course_view`,
`schedule_view`, `review_submit`, `friend_link_create`, and
`friend_link_share`. Each definition includes version 1 and its parameter
dictionary. Missing recommended parameters are reported by the client or
analysis layer and do not reject an otherwise safe custom payload.

## DebugView

Debug events are sent with `systemProps.isDebug=true`. Aptabase stores them in
the app id suffixed with `_DEBUG`. The existing dashboard Debug mode reads
`live-sessions` and `live-session-details` from that partition, which gives a
bounded recent-event view without mixing debug traffic into release metrics.

## Data and rollback

This stage adds no ClickHouse columns or migrations. The event name and
parameter dictionaries are application metadata. Rolling back the server
binary removes the catalog endpoint while already ingested events remain
readable through existing queries. The debug partition remains compatible
with the existing build-mode selector.

## Capability matrix

| Capability | Current state |
| --- | --- |
| Unified event envelope | Supported |
| Manual SDK events | Supported |
| Consent and user properties | Supported |
| Lifecycle collection | Partial, platform lifecycle coverage remains to be expanded |
| Recommended event vocabulary | Supported in server catalog |
| DebugView | Supported through existing live session queries |
| Audiences | Partial. On-demand snapshots, entry and exit, up to 1,000 active members |
| Conversions | Supported through event definitions and bounded reports |
| Funnels | Supported through ordered steps, conversion and drop-off rates |
| Retention | Supported for first activity in window and UTC days 1, 7 and 30 |
| Attribution | Partial. First observed channel within the requested range |
| Ecommerce | Partial. Purchase and refund totals without item or transaction verification |
| Revenue and LTV | Supported for trusted service revenue with bounded verified LTV reports. Public revenue remains an unverified estimate |
| Experiment analysis | Partial. 50/50 SDK exposure events and bounded two-proportion significance reports are supported. Allocation management and sequential testing remain future work |
| Audience refresh | Supported. Manual refresh remains available and a bounded hourly background refresh updates release and debug snapshots |
| BigQuery or equivalent export | Partial. Raw export and aggregate JSON downloads. No scheduled replication |
| Remote Config | Partial. Runtime and management reads support explicit environment filtering, while rollout history and a richer management UI remain future work |
| A/B Testing | Needs implementation |
| Push targeting | Needs implementation |

## Audiences

Audience definitions are stored in the existing Postgres metadata database.
Event matching reads the existing ClickHouse `events` table and uses the
opaque account id, falling back to the anonymous installation id when an
account id is absent. The API is:

- `GET /api/_apps/{appId}/audiences`
- `POST /api/_apps/{appId}/audiences`
- `GET /api/_apps/{appId}/audiences/{audienceId}/members`
- `POST /api/_apps/{appId}/audiences/{audienceId}/refresh`
- `DELETE /api/_apps/{appId}/audiences/{audienceId}`

Creation requires app ownership. Reading members allows an owner, admin,
superadmin, or existing app share. Conditions use `all`, `any`, and `none`
groups for AND, OR, and NOT. Each group accepts at most ten leaves and at
most one user-property leaf. Windows are bounded to 1 through 365 days and
member responses are capped at 1,000 users. Run refresh after creating a definition.

The migration is `0021_ProductAudiences`. Rolling back removes only audience
definitions and leaves event data intact. Existing event ingestion and
dashboard queries continue to work without this table.

Migration `0023_AudienceMemberSnapshots` adds persisted member state. Refresh
serializes updates per audience. Entry and exit are UTC observation times at
refresh. Continuing members keep their entry time. Re-entry starts a new period
and clears the previous exit. `lastSeen` comes from events. Conditions match
across the window, including historical user property values. The `any` group
accepts either a matching event or property. Above 1,000 active matches refresh
returns HTTP 409 and leaves the previous complete snapshot intact. Narrow the
window or conditions before retrying. GET returns up to 1,000 members ordered by
entry and identity. `count` includes all matching snapshot rows, including
inactive rows when `includeExited=true`. Deletion removes the snapshot in the
same transaction. Rolling back `0023` removes snapshots while retaining
audience definitions and event data.

## Conversions, funnels, and retention

Definitions are stored in Postgres by migration `0022_ProductAnalysisDefinitions`.
The endpoints are:

- `GET/POST /api/_apps/{appId}/conversions`
- `GET /api/_apps/{appId}/conversions/{conversionId}/report`
- `GET/POST /api/_apps/{appId}/funnels`
- `GET /api/_apps/{appId}/funnels/{funnelId}/report`
- `GET /api/_apps/{appId}/retention`

- `GET /api/_apps/{appId}/revenue-estimate` also requires `currency`, e.g. `CNY`.
- `GET /api/_apps/{appId}/ltv` requires `currency` and reports verified lifetime
  value from trusted service events only.
- `GET /api/_apps/{appId}/experiments/{name}/report` requires
  `conversionEvent` and evaluates the SDK's `ab_<name>_control` and
  `ab_<name>_test` exposure events. It returns variant counts, conversion rates,
  absolute and relative differences, a two-sided normal-approximation p-value,
  and `sufficientSample`. Significance is reported only when both variants have
  at least 30 exposed identities and at least one conversion exists overall.

Audience member snapshots are refreshed automatically once per hour by the
server. The task evaluates the existing `audience_members__v1` query for both
release and debug audiences, preserves member entry and exit timestamps, and
skips a refresh when the result exceeds the existing 1,000-member snapshot
limit. The existing `POST /api/_apps/{appId}/audiences/{audienceId}/refresh`
endpoint remains available for immediate owner-triggered refreshes.

Feature flags are managed with `GET /api/_flags/{appId}` and the existing create,
update, and delete endpoints. Add `?environment=production` or another short
environment label to management reads. Runtime SDK reads send `production` in
Release builds and `development` in Debug/Profile builds. The server returns
only flags for that environment. Requests without an environment remain
compatible and return the existing default set. Labels are limited to 50
characters and cannot contain whitespace. The same environment rule applies to
single-key and all-key runtime reads.

All four reports require `from` inclusive and `to` exclusive, up to 365 days.
Use whole UTC seconds, e.g. `?from=2026-01-01T00:00:00Z&to=2026-02-01T00:00:00Z&mode=user&group_by=channel`.
Add `download=true` for a JSON attachment under the same read permission and
100-row cap. `mode=user` uses account then installation. `mode=session` uses
session ID. Empty identities are excluded. In session mode the existing
`users` and `cohortUsers` fields count sessions. `group_by` accepts `all`
(default), `platform`, `app_version`, `country`, `channel` and `audience`.
Channel uses the first event's `props.channel` per identity in the window,
falling back to `unknown`. Supply a short campaign label without personal data.
Audience requires `audience_id` from the same app and groups by current snapshot
(`member` or `other`). Refresh before reporting. This grouping can change when
the snapshot changes, including for historical dates.

Conversions divide distinct converting identities by all active identities in
each segment. Funnels match 2–10 event names in order within a segment, with
strictly increasing seconds. Equal timestamps cannot establish order. `rate`
and `dropOffRate` use the preceding step as denominator, both zero when empty.
Only complete groups fit in the 100-row response. Retention assigns each identity
to its first observed UTC day and segment in the window. Day counts only include
events before `to`. Allow 30 days of follow-up before interpreting day 30.

Revenue accepts `purchase` and `refund` events with uppercase `props.currency`
and positive integer `props.value_micros` up to 10^12 (one unit is 10^6 micros).
Each request selects one currency. Net value subtracts refunds. Window value
per identity divides net by all active identities, including non-buyers.
Public submissions are unverified even when they claim a server source.
The response carries `verified=false`. Keep these estimates out of accounting,
payment decisions and verified LTV calculations.

The LTV endpoint uses the same bounded date and grouping parameters as the
revenue estimate, but filters events to the trusted `server` and
`luotopia_backend` sources created by the OAuth service ingestion endpoint.
It returns `verified=true`. Net value is gross purchase value minus refunds per
identity, and `windowValuePerIdentityMicros` remains a bounded window metric.
This endpoint does not infer future lifetime revenue from a client event or
claim accounting-grade payment verification.

The report corrections require no new schema or environment variables. Deploy
the server and `product_report__v1.liquid` together. Revert both using the
previous image to roll back. Before removing `0022_ProductAnalysisDefinitions`,
restore a compatible server, back up definitions and roll down later migrations
in reverse order. Removing `0022` deletes definitions and leaves events intact.
