INSERT INTO identity.permissions(id) VALUES ('rules.evaluate'), ('integrations.execute'), ('workflows.execute'), ('workflows.read') ON CONFLICT DO NOTHING;
INSERT INTO identity.role_permissions(tenant_id, role_id, permission_id)
SELECT tenant_id, id, p FROM identity.roles CROSS JOIN
    (VALUES ('rules.evaluate'), ('integrations.execute'), ('workflows.execute'), ('workflows.read')) AS permissions(p)
WHERE is_tenant_admin ON CONFLICT DO NOTHING;
