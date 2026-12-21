# Product analytics capability contract

## Ingestion recovery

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

## Recommended events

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
| Revenue and LTV | Partial. Unverified window estimates. Verified lifetime cohorts still needed |
| BigQuery or equivalent export | Partial. Raw export and aggregate JSON downloads. No scheduled replication |
| Remote Config | Needs implementation |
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

The report corrections require no new schema or environment variables. Deploy
the server and `product_report__v1.liquid` together. Revert both using the
previous image to roll back. Before removing `0022_ProductAnalysisDefinitions`,
restore a compatible server, back up definitions and roll down later migrations
in reverse order. Removing `0022` deletes definitions and leaves events intact.
