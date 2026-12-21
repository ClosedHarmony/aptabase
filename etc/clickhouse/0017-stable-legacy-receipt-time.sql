-- Old parts have no receipt time. A volatile default changes on every read.
-- Ingestion supplies received_at explicitly for both v0 and service events.
ALTER TABLE events MODIFY COLUMN received_at DateTime DEFAULT toDateTime(0);
