ALTER TABLE identity.tenants ADD COLUMN account_kind text NOT NULL DEFAULT 'Enterprise' CHECK(account_kind IN ('Enterprise','Individual','Platform'));
ALTER TABLE identity.tenants ADD COLUMN owner_user_id uuid NULL REFERENCES identity.users(id) DEFERRABLE INITIALLY DEFERRED;
CREATE UNIQUE INDEX individual_owner_unique ON identity.tenants(owner_user_id) WHERE account_kind='Individual';
CREATE UNIQUE INDEX platform_scope_unique ON identity.tenants(account_kind) WHERE account_kind='Platform';
-- Read-only directory access is activated only in the SystemAdmin endpoint transaction.
CREATE POLICY system_directory ON identity.tenants FOR SELECT USING (current_setting('app.system_directory',true)='true');
CREATE POLICY system_directory ON identity.workspaces FOR SELECT USING (current_setting('app.system_directory',true)='true');
CREATE FUNCTION identity.check_individual_member() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
 IF NEW.tenant_id IS NOT NULL AND EXISTS(SELECT 1 FROM identity.tenants WHERE id=NEW.tenant_id AND account_kind='Individual' AND owner_user_id<>NEW.id) THEN
  RAISE EXCEPTION 'Individual accounts cannot contain additional users' USING ERRCODE='23514';
 END IF;
 RETURN NEW;
END $$;
CREATE TRIGGER individual_user_guard BEFORE INSERT OR UPDATE OF tenant_id ON identity.users FOR EACH ROW EXECUTE FUNCTION identity.check_individual_member();
