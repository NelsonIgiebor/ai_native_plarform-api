INSERT INTO identity.permissions(id) VALUES ('notifications.send') ON CONFLICT DO NOTHING;
INSERT INTO identity.role_permissions(tenant_id,role_id,permission_id)
SELECT tenant_id,id,'notifications.send' FROM identity.roles WHERE is_tenant_admin ON CONFLICT DO NOTHING;
