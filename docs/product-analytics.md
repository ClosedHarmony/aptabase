# Product analytics capability contract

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
| Audiences | Initial server-side definition and member query supported |
| Conversions | Initial event configuration and bounded report supported |
| Funnels | Initial step configuration and bounded report supported |
| Retention | Initial 1/7/30 day cohort report supported |
| Attribution | Planned |
| Revenue and LTV | Planned |
| Export integration | Existing export path, product analytics export extensions planned |
| Remote Config and A/B Testing | Planned |
| Push-touch linkage | Planned |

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
member responses are capped at 1,000 users. Each member includes its first
matching event time, last seen time, event count, and session count.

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

Reports accept `from`, `to`, `mode`, and `group_by`. The default window is the
last 30 days, the maximum window is 365 days, and `mode` is `user` or
`session`. Supported groups are `all`, `platform`, `app_version`, and
`country`. Funnel definitions contain 2 through 10 event names. Responses are
capped at 100 groups or rows. Conversion reports calculate the converted
identity count over all identities in the same window. Funnel rates are
calculated against the first step. Retention returns cohort size and the
number of identities active on day 1, day 7, and day 30.

Rolling back migration `0022_ProductAnalysisDefinitions` removes definitions
only. It does not delete event data or affect ingestion. Existing reports
return no configured definitions after rollback.
