-- NULL prior state distinguishes historical records from recoverable handoffs.
ALTER TABLE deployments ADD COLUMN was_running INTEGER;
ALTER TABLE deployments ADD COLUMN replacement_id TEXT;
