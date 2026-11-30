CREATE SCHEMA IF NOT EXISTS identity;
CREATE TABLE IF NOT EXISTS identity.tenants (
    id uuid PRIMARY KEY, name text NOT NULL, created_at timestamptz NOT NULL
);
CREATE TABLE IF NOT EXISTS identity.users (
    id uuid PRIMARY KEY, tenant_id uuid REFERENCES identity.tenants(id), is_system_admin boolean NOT NULL DEFAULT false,
    username text NOT NULL, normalized_username text NOT NULL UNIQUE,
    email text NOT NULL, normalized_email text NOT NULL UNIQUE, display_name text NOT NULL,
    password_hash text NOT NULL, disabled boolean NOT NULL DEFAULT false,
    permission_version integer NOT NULL DEFAULT 1, failed_attempts integer NOT NULL DEFAULT 0, locked_until timestamptz,
    two_factor_enabled boolean NOT NULL DEFAULT false, protected_totp_secret text, pending_protected_totp_secret text,
    last_totp_step bigint NOT NULL DEFAULT -1,
    UNIQUE (tenant_id, id), CHECK((is_system_admin AND tenant_id IS NULL) OR (NOT is_system_admin AND tenant_id IS NOT NULL))
);
CREATE TABLE IF NOT EXISTS identity.workspaces (
    id uuid PRIMARY KEY, tenant_id uuid NOT NULL REFERENCES identity.tenants(id),
    name text NOT NULL, created_at timestamptz NOT NULL, UNIQUE(tenant_id, id)
);
CREATE TABLE IF NOT EXISTS identity.workspace_members (
    tenant_id uuid NOT NULL, workspace_id uuid NOT NULL, user_id uuid NOT NULL,
    PRIMARY KEY(workspace_id, user_id),
    FOREIGN KEY(tenant_id, workspace_id) REFERENCES identity.workspaces(tenant_id, id),
    FOREIGN KEY(tenant_id, user_id) REFERENCES identity.users(tenant_id, id)
);
CREATE TABLE IF NOT EXISTS identity.refresh_tokens (
    token_hash text PRIMARY KEY, family_id uuid NOT NULL, user_id uuid NOT NULL,
    tenant_id uuid, expires_at timestamptz NOT NULL, consumed_at timestamptz, revoked_at timestamptz,
    mfa_verified boolean NOT NULL DEFAULT false,
    FOREIGN KEY(user_id) REFERENCES identity.users(id)
);
CREATE INDEX IF NOT EXISTS ix_refresh_family ON identity.refresh_tokens(family_id);
CREATE TABLE IF NOT EXISTS identity.signing_keys (
    id text PRIMARY KEY, key_id text NOT NULL, protected_private_key text NOT NULL
);
CREATE TABLE IF NOT EXISTS identity.audit_events (
    id uuid PRIMARY KEY, tenant_id uuid NOT NULL REFERENCES identity.tenants(id), user_id uuid NOT NULL,
    action text NOT NULL, created_at timestamptz NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_workspaces_tenant ON identity.workspaces(tenant_id);
CREATE INDEX IF NOT EXISTS ix_members_tenant_user ON identity.workspace_members(tenant_id, user_id);

ALTER TABLE identity.tenants ENABLE ROW LEVEL SECURITY;
ALTER TABLE identity.tenants FORCE ROW LEVEL SECURITY;
ALTER TABLE identity.workspaces ENABLE ROW LEVEL SECURITY;
ALTER TABLE identity.workspaces FORCE ROW LEVEL SECURITY;
ALTER TABLE identity.workspace_members ENABLE ROW LEVEL SECURITY;
ALTER TABLE identity.workspace_members FORCE ROW LEVEL SECURITY;
ALTER TABLE identity.audit_events ENABLE ROW LEVEL SECURITY;
ALTER TABLE identity.audit_events FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON identity.tenants;
CREATE POLICY tenant_isolation ON identity.tenants
    USING (id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (id = nullif(current_setting('app.tenant_id', true), '')::uuid);
DROP POLICY IF EXISTS tenant_isolation ON identity.workspaces;
CREATE POLICY tenant_isolation ON identity.workspaces
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
DROP POLICY IF EXISTS tenant_isolation ON identity.workspace_members;
CREATE POLICY tenant_isolation ON identity.workspace_members
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);
DROP POLICY IF EXISTS tenant_isolation ON identity.audit_events;
CREATE POLICY tenant_isolation ON identity.audit_events
    USING (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid)
    WITH CHECK (tenant_id = nullif(current_setting('app.tenant_id', true), '')::uuid);

GRANT USAGE ON SCHEMA identity TO sorte_identity_runtime;
GRANT SELECT, INSERT, UPDATE ON identity.tenants, identity.users, identity.workspaces,
    identity.workspace_members, identity.refresh_tokens, identity.signing_keys TO sorte_identity_runtime;
GRANT SELECT, INSERT ON identity.audit_events TO sorte_identity_runtime;
REVOKE UPDATE, DELETE ON identity.audit_events FROM sorte_identity_runtime;

CREATE TABLE IF NOT EXISTS identity.permissions (id text PRIMARY KEY);
INSERT INTO identity.permissions(id) VALUES
    ('users.manage'), ('groups.manage'), ('roles.manage'), ('permissions.assign'),
    ('workspaces.read'), ('workspaces.create'), ('workspaces.update'), ('workspaces.members.manage'), ('audit.read')
ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS identity.roles (
    id uuid PRIMARY KEY, tenant_id uuid NOT NULL REFERENCES identity.tenants(id), name text NOT NULL,
    is_system boolean NOT NULL DEFAULT false, is_tenant_admin boolean NOT NULL DEFAULT false,
    UNIQUE(tenant_id, id), UNIQUE(tenant_id, name), CHECK(NOT is_tenant_admin OR is_system)
);
CREATE TABLE IF NOT EXISTS identity.groups (
    id uuid PRIMARY KEY, tenant_id uuid NOT NULL REFERENCES identity.tenants(id), name text NOT NULL,
    UNIQUE(tenant_id, id), UNIQUE(tenant_id, name)
);
CREATE TABLE IF NOT EXISTS identity.user_roles (
    tenant_id uuid NOT NULL, user_id uuid NOT NULL, role_id uuid NOT NULL,
    PRIMARY KEY(tenant_id, user_id, role_id),
    FOREIGN KEY(tenant_id,user_id) REFERENCES identity.users(tenant_id,id),
    FOREIGN KEY(tenant_id,role_id) REFERENCES identity.roles(tenant_id,id)
);
CREATE TABLE IF NOT EXISTS identity.user_groups (
    tenant_id uuid NOT NULL, user_id uuid NOT NULL, group_id uuid NOT NULL,
    PRIMARY KEY(tenant_id,user_id,group_id),
    FOREIGN KEY(tenant_id,user_id) REFERENCES identity.users(tenant_id,id),
    FOREIGN KEY(tenant_id,group_id) REFERENCES identity.groups(tenant_id,id)
);
CREATE TABLE IF NOT EXISTS identity.user_permissions (
    tenant_id uuid NOT NULL, user_id uuid NOT NULL, permission_id text NOT NULL REFERENCES identity.permissions(id),
    PRIMARY KEY(tenant_id,user_id,permission_id), FOREIGN KEY(tenant_id,user_id) REFERENCES identity.users(tenant_id,id)
);
CREATE TABLE IF NOT EXISTS identity.role_permissions (
    tenant_id uuid NOT NULL, role_id uuid NOT NULL, permission_id text NOT NULL REFERENCES identity.permissions(id),
    PRIMARY KEY(tenant_id,role_id,permission_id), FOREIGN KEY(tenant_id,role_id) REFERENCES identity.roles(tenant_id,id)
);
CREATE TABLE IF NOT EXISTS identity.group_roles (
    tenant_id uuid NOT NULL, group_id uuid NOT NULL, role_id uuid NOT NULL,
    PRIMARY KEY(tenant_id,group_id,role_id), FOREIGN KEY(tenant_id,group_id) REFERENCES identity.groups(tenant_id,id),
    FOREIGN KEY(tenant_id,role_id) REFERENCES identity.roles(tenant_id,id)
);
CREATE TABLE IF NOT EXISTS identity.group_permissions (
    tenant_id uuid NOT NULL, group_id uuid NOT NULL, permission_id text NOT NULL REFERENCES identity.permissions(id),
    PRIMARY KEY(tenant_id,group_id,permission_id), FOREIGN KEY(tenant_id,group_id) REFERENCES identity.groups(tenant_id,id)
);
CREATE TABLE IF NOT EXISTS identity.mfa_challenges (
    token_hash text PRIMARY KEY, user_id uuid NOT NULL, tenant_id uuid, expires_at timestamptz NOT NULL,
    attempts integer NOT NULL DEFAULT 0, consumed_at timestamptz,
    FOREIGN KEY(user_id) REFERENCES identity.users(id)
);
CREATE TABLE IF NOT EXISTS identity.recovery_codes (
    user_id uuid NOT NULL REFERENCES identity.users(id), code_hash text NOT NULL, PRIMARY KEY(user_id,code_hash)
);
DO $$ DECLARE tab text; BEGIN
    FOREACH tab IN ARRAY ARRAY['roles','groups','user_roles','user_groups','user_permissions','role_permissions','group_roles','group_permissions'] LOOP
        EXECUTE format('ALTER TABLE identity.%I ENABLE ROW LEVEL SECURITY', tab);
        EXECUTE format('ALTER TABLE identity.%I FORCE ROW LEVEL SECURITY', tab);
        EXECUTE format('DROP POLICY IF EXISTS tenant_isolation ON identity.%I', tab);
        EXECUTE format('CREATE POLICY tenant_isolation ON identity.%I USING (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid) WITH CHECK (tenant_id = nullif(current_setting(''app.tenant_id'', true), '''')::uuid)', tab);
        EXECUTE format('GRANT SELECT, INSERT, UPDATE, DELETE ON identity.%I TO sorte_identity_runtime', tab);
    END LOOP;
END $$;
GRANT SELECT ON identity.permissions TO sorte_identity_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON identity.mfa_challenges, identity.recovery_codes TO sorte_identity_runtime;
GRANT DELETE ON identity.workspace_members TO sorte_identity_runtime;
CREATE TABLE IF NOT EXISTS identity.system_roles (id text PRIMARY KEY);
INSERT INTO identity.system_roles(id) VALUES ('SystemAdmin') ON CONFLICT DO NOTHING;
CREATE TABLE IF NOT EXISTS identity.system_user_roles (
    user_id uuid NOT NULL REFERENCES identity.users(id), role_id text NOT NULL REFERENCES identity.system_roles(id), PRIMARY KEY(user_id,role_id)
);
GRANT SELECT ON identity.system_roles, identity.system_user_roles TO sorte_identity_runtime;
