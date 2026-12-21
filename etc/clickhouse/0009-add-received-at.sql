ALTER TABLE events ADD COLUMN IF NOT EXISTS received_at DateTime DEFAULT now();
