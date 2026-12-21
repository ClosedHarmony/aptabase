ALTER TABLE events ADD COLUMN IF NOT EXISTS platform LowCardinality(String) DEFAULT '';
