CREATE TABLE IF NOT EXISTS execution.designer_publications (
 tenant_id uuid NOT NULL, kind text NOT NULL, id uuid NOT NULL, revision integer NOT NULL CHECK(revision>0),
 workspace_id uuid NOT NULL, published_by uuid NOT NULL, published_at timestamptz NOT NULL DEFAULT now(), definition jsonb NOT NULL,
 PRIMARY KEY(tenant_id,kind,id,revision)
);
CREATE TABLE IF NOT EXISTS execution.process_instances (
 tenant_id uuid NOT NULL,id uuid NOT NULL,definition_id uuid NOT NULL,definition_revision integer NOT NULL,
 started_by uuid NOT NULL,revision integer NOT NULL,state text NOT NULL,node_id text NOT NULL,
 input jsonb NOT NULL,history jsonb NOT NULL,updated_at timestamptz NOT NULL DEFAULT now(),PRIMARY KEY(tenant_id,id)
);
CREATE INDEX IF NOT EXISTS process_instances_waiting ON execution.process_instances(tenant_id,state,updated_at);
ALTER TABLE execution.designer_publications ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.designer_publications FORCE ROW LEVEL SECURITY;
ALTER TABLE execution.process_instances ENABLE ROW LEVEL SECURITY;
ALTER TABLE execution.process_instances FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS tenant_isolation ON execution.designer_publications;
CREATE POLICY tenant_isolation ON execution.designer_publications USING (tenant_id=nullif(current_setting('app.tenant_id',true),'')::uuid) WITH CHECK (tenant_id=nullif(current_setting('app.tenant_id',true),'')::uuid);
DROP POLICY IF EXISTS tenant_isolation ON execution.process_instances;
CREATE POLICY tenant_isolation ON execution.process_instances USING (tenant_id=nullif(current_setting('app.tenant_id',true),'')::uuid) WITH CHECK (tenant_id=nullif(current_setting('app.tenant_id',true),'')::uuid);
GRANT SELECT,INSERT ON execution.designer_publications TO sorte_workflow_runtime;
REVOKE UPDATE,DELETE ON execution.designer_publications FROM sorte_workflow_runtime;
GRANT SELECT,INSERT,UPDATE ON execution.process_instances TO sorte_workflow_runtime;
-- Private dispatcher state, like Hangfire's shared queue. No public read endpoint.
CREATE TABLE IF NOT EXISTS execution.process_dispatches (
 id text PRIMARY KEY,tenant_id uuid NOT NULL,process_id uuid NOT NULL,node_id text NOT NULL,
 envelope text NOT NULL,state text NOT NULL DEFAULT 'Pending',job_id text,updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS process_dispatches_pending ON execution.process_dispatches(updated_at) WHERE state IN ('Pending','Enqueued');
GRANT SELECT,INSERT,UPDATE ON execution.process_dispatches TO sorte_workflow_runtime;
ALTER TABLE execution.process_dispatches ADD COLUMN IF NOT EXISTS task_type text NOT NULL DEFAULT 'email.send';
