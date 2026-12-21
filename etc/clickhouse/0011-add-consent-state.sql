ALTER TABLE events ADD COLUMN IF NOT EXISTS consent_state LowCardinality(String) DEFAULT 'unknown';
