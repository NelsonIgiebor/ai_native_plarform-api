ALTER TABLE identity.users ADD COLUMN IF NOT EXISTS is_service_account boolean NOT NULL DEFAULT false;
CREATE TABLE identity.integration_credentials (
    id uuid PRIMARY KEY, user_id uuid NOT NULL, tenant_id uuid NOT NULL,
    name text NOT NULL, username text NOT NULL UNIQUE, secret_hash text NOT NULL,
    expires_at timestamptz NOT NULL, revoked_at timestamptz,
    FOREIGN KEY(tenant_id,user_id) REFERENCES identity.users(tenant_id,id)
);
GRANT SELECT, INSERT, UPDATE ON identity.integration_credentials TO sorte_identity_runtime;
INSERT INTO identity.permissions(id) VALUES ('integrations.manage'), ('api.access'), ('mcp.access') ON CONFLICT DO NOTHING;
INSERT INTO identity.role_permissions(tenant_id, role_id, permission_id)
SELECT tenant_id, id, p FROM identity.roles CROSS JOIN (VALUES ('integrations.manage'), ('api.access'), ('mcp.access')) AS permissions(p)
WHERE is_tenant_admin ON CONFLICT DO NOTHING;
