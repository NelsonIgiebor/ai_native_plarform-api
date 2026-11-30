INSERT INTO identity.permissions(id) VALUES ('payments.subscriptions.manage') ON CONFLICT DO NOTHING;
INSERT INTO identity.role_permissions(tenant_id,role_id,permission_id)
SELECT tenant_id,id,'payments.subscriptions.manage' FROM identity.roles WHERE is_tenant_admin ON CONFLICT DO NOTHING;
