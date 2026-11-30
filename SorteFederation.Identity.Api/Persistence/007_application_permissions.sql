INSERT INTO identity.permissions(id) VALUES ('applications.publish'),('applications.roles.manage') ON CONFLICT DO NOTHING;
INSERT INTO identity.role_permissions(tenant_id,role_id,permission_id)
SELECT tenant_id,id,p FROM identity.roles CROSS JOIN (VALUES ('applications.publish'),('applications.roles.manage')) AS permissions(p)
WHERE is_tenant_admin ON CONFLICT DO NOTHING;
