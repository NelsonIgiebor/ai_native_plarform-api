CREATE TABLE identity.external_logins (
 provider varchar(20) NOT NULL, subject varchar(255) NOT NULL,
 user_id uuid NOT NULL REFERENCES identity.users(id) ON DELETE CASCADE,
 PRIMARY KEY(provider, subject), UNIQUE(user_id, provider)
);
CREATE TABLE identity.external_grants (
 token_hash text PRIMARY KEY, provider varchar(20) NOT NULL, subject varchar(255) NOT NULL,
 expires_at timestamptz NOT NULL, attempts integer NOT NULL DEFAULT 0
);
GRANT SELECT, INSERT, UPDATE, DELETE ON identity.external_logins, identity.external_grants TO sorte_identity_runtime;
CREATE INDEX external_grants_expiry ON identity.external_grants(expires_at);
