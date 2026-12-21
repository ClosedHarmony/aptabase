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
| Audiences | Planned |
| Conversions, funnels, retention | Planned |
| Attribution | Planned |
| Revenue and LTV | Planned |
| Export integration | Existing export path, product analytics export extensions planned |
| Remote Config and A/B Testing | Planned |
| Push-touch linkage | Planned |
