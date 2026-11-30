ALTER TABLE identity.users ADD COLUMN mobile_number text NULL;
ALTER TABLE identity.users ADD CONSTRAINT users_mobile_format CHECK (mobile_number IS NULL OR mobile_number ~ '^\+[1-9][0-9]{7,14}$');
CREATE UNIQUE INDEX users_mobile_unique ON identity.users(mobile_number) WHERE mobile_number IS NOT NULL;
