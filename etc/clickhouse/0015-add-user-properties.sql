ALTER TABLE events ADD COLUMN IF NOT EXISTS user_properties String DEFAULT '{}';
