---
title: Authorization and Data Access Inventory
status: draft
owner: TBD
last_verified: 2026-12-10
code_snapshot:
  api: master 9c9a34e
  builder: master 63993c5
sources:
  - code read on 2026-12-10
  - starting points: ../../status/known-issues.md, platform-core.md, builder-runtime.md (2026-12-08), each claim re-checked
---

# Authorization and Data Access Inventory

Input for the MVP-07 / SL-13..SL-15 design. Read-only code review; nothing was built or run.

**Labels:** [V] verified in code · [I] inferred from code, not run · [U] UNVERIFIED.
**Path prefixes** (all relative to `code/`): `P/` = `Api/UppaFederation.Portal/`, `B/` = `Api/UppaFederation.Builders/`, `C/` = `Clients/AntsoftBuilder/src/app/`. Other paths are written in full.
**Snapshot:** Api HEAD `9c9a34e` (2026-12-09) is newer than the 2026-12-08 notes (`5aa9099`); some line numbers in `known-issues.md` have drifted (e.g. MasterSeed permissions are now at `:16`, not `:12`).

## Summary

- Two separate identity worlds: **Portal users** (Portal JWT, global roles) and **Builders application users** (own table, own login and JWT, app-scoped roles and groups). Users are not synced; only companies are (`B/Services/PortalCompanyTenantSyncHandler.cs:12-35`) [V].
- Data authorization exists only in Builders (`B/Services/BuilderAuthorizationService.cs`): tenant → app/object CRUD grant (user, group or role) → optional per-record grant → field role filter. Default deny for non-admins. There is no organization dimension (company, department, location), no owner rule and no `approve` action.
- Portal permission claims are issued but never enforced. Portal authorization = SystemAdmin vs everyone else, plus tenant match.
- No denied attempt is written to any audit store.
- New High findings: (a) revoked grants and deleted permissions still grant access; (b) Portal role "Tenant Admin" vs Builders check `IsInRole("TenantAdmin")`; (c) scheduled report CSV runs as SystemAdmin and bypasses record and field rules.

## 1. Portal (`Api/UppaFederation.Portal`)

**Entities** [V] (`Api/UppaFederation.Models/`):
- `User` (`User.cs:5-43`): Username, Email, DisplayName, TelePhone, IsLockedOut, TwoFactorEnabled, IsSystemAccount, ChangePasswordOnFirstLogin, CompanyId (= tenant). **No job title, department, location or manager field.**
- `Role` (`Role.cs:3-11`): Name, Description. Global, **no CompanyId**: all tenants share the same roles.
- `Permission` (`Permission.cs:3-18`): Name, Description, IsSystemPermission, belongs to an `ApplicationModule`. No resource, action or scope.
- `Group` (`Group.cs:3-17`): Name, Path, ParentGroupId (tree), no CompanyId.
- Joins `UserRole`, `RolePermission`, `UserPermission`, `UserGroup`, `GroupRole`, `GroupPermission`: two FKs each. `BaseEntity` adds stamps and `RecordState` (`Base/BaseEntity.cs:8-20`).

**MasterSeed** [V] (`P/DataDbContext/MasterSeed.cs`):
- App "Uppa Portal Builder", module "System", permissions `Dashboard.View` and `Security.Manage` only (`:12-16,100-119`).
- Roles (`:121-128`): SystemAdmin (both), Admin (Dashboard.View), Tenant Admin / Portal User / Integrator / User filtered on `Tenant.Admin` / `Portal.View`, which are not seeded → zero permissions; Designer none. "Portal Developer" is defined in `RoleNames` but not seeded.
- `sysadmin` user with a hard-coded default password, `ChangePasswordOnFirstLogin = false`, role SystemAdmin (`:130-159`; KI-03).
- Each new company gets a Tenant Admin user with role "Tenant Admin" and must-change-password (`P/Services/CompanyService.cs:155,187-202`).

**Token** (`P/Security/TokenService.cs`) [V]: HMAC-SHA256, 15 min default, clamped 5-60 (`:44-47`). Claims: `nameidentifier`, `name`, `auth_time` (`:48-53`); one role claim per role (`:54`); `must_change_password` (`:55`); `company_id`, `tenant_id`, `companyId`, `tenantId` = CompanyId (`:57-63`); `permission` per role or user permission (`:27-35,65`). Group roles and group permissions are not included [V].

**Endpoint authorization** [V]:
- `IAppEndPoints` are mapped under `RequireAuthorization()` unless the type name or namespace contains "auth" or "public" (`Api/UppaFederation.Shared/EndPoints/EndPointExtensions.cs:27,38-56`; KI-08).
- One named policy, `SystemAdmin` (`P/ApplicationServiceExtensions.cs:148-152`). Inline checks use `RoleNames.IsSuperAdmin` (`P/Services/RoleNames.cs:21`), e.g. companies (`P/EndPoints/CompanyEndpoints.cs:68,97,129,156`) and dashboard (`P/Program.cs:85`).
- `EntityEndpointBuilder.MapCrud` (`P/EndPoints/EntityEndpointBuilder.cs`): entities with `CompanyId` are filtered by the tenant claim (`:14,21,30,97-115`); entities without it are readable by every authenticated user and writable only by SystemAdmin (`:16,49,62,77`); User, Role, Permission, Group, all joins, UserSession, UserDataGridProperty are "privileged" = SystemAdmin only, reads included (`:133-137`); User POST/PUT/DELETE return 405 (`:36-43`).
- Consequence: a Tenant Admin cannot list or manage users, roles or groups in Portal. `RoleNames.IsTenantAdmin`, `IsAdmin`, `CanAssignRole` are never called [V].
- Permission handler: `PermissionRequirement`/`PermissionHandler` exist twice (`P/Security/PermissionAuthorization.cs`; `P/Services/PermissionAuthorization.cs` in namespace `HotelSystem.Api.Security`); neither is registered or used (KI-07) [V].

**Deactivation and lock** [V]: login rejects locked, non-Active, 2FA-enabled, role-less users and inactive companies (`P/EndPoints/Auths/AuthEndpoints.cs:39-49`); refresh repeats it (`:129`). Every Portal request re-checks user Active/locked, company Active, and password changed after `auth_time` (`P/ApplicationServiceExtensions.cs:105-145`). Nothing ever sets `IsLockedOut` (no failed-login counter). Login rate limit 30 per 5 min per IP (`:153-165`).

## 2. Builders (`Api/UppaFederation.Builders`)

**Authentication** (`B/Bootstraping/ApplicationServiceExtensions.cs`) [V]:

| Scheme | Default iss / aud | Extra validation on each request |
|---|---|---|
| Bearer (Portal token, also SSO cookie) | `uppa.portal` / `uppa` (`:155-178`) | **none**: no user-active, lock, company or password-change check |
| BuilderAppUser | `sorte.builder.users` / `sorte.builder.apps` (`:180-227`) | tenant Active, user Active, `SecurityVersion` match |
| BuilderWorkspace | `sorte.builder.workspace` / `antsoft.builder.workspace` (`:229-272`) | tenant Active, access row Active + `SecurityVersion`, user Active |

Default policy = Bearer + BuilderWorkspace (`:276-279`); policy `BuilderAppUser` requires `builder_user=true` (`:288-293`). App-user tokens work only where `PublishedApplicationRuntimeAuthorization.Policy` (`B/Endpoints/PublishedApplicationRuntimeAuthorization.cs:12-15`) or `RuntimeUserPolicy` (`B/Endpoints/PublishedApplicationAiEndpoints.cs:8-10`) is added. → [I] A locked or deactivated Portal user keeps Builders access until the token expires (up to 60 min).

**`TenantAccessEndpointFilter`** (`B/Services/TenantAccessEndpointFilter.cs`) [V], on the `/api/v1` group (`B/Program.cs:261-267`):
- Workspace tokens may not POST/PUT/PATCH/DELETE outside designer paths, except connector execute (`:17-20`) → workspace users cannot write records.
- Designer writes (applications, objects, fields, forms, workflows, rules, reports, dashboards, permissions, scheduled jobs, connectors, …; `:64-85`) need SystemAdmin, `BuilderRoleNames.IsTenantAdmin` (accepts "TenantAdmin" and "Tenant Admin"), role `Developer`, or workspace BuilderAdmin/Editor (`:21-25`). Governance paths: `:27-32,92-95`.
- Otherwise a non-SystemAdmin request needs `tenantId` (query or body `TenantId`) equal to the token tenant claim; missing → 403 (`:55-59,97-107`). SystemAdmin bypasses (`:47`); GET `/templates` is global (`:51-53`).
- Routes mapped outside the group do their own checks: app-user and workspace endpoints, `/tenant-access`, system dashboard, published AI, MCP, webhooks (`B/Program.cs:268-279`).

**Further tenant layers** [V]: `TenantRuntimeContextFactory.CreateAsync` re-checks the token tenant (`B/Services/TenantRuntimeContextFactory.cs:9-16`); EF query filters by tenant claim on every `BuilderEntity` (`B/Data/BuilderDbContext.cs:461-472,488-495`) and on runtime tables (`B/Data/TenantRuntimeDbContext.cs:22-31`). One shared database, no RLS (`TenantRuntimeContextFactory.cs:6,25`).

**`ApplicationEditingPolicy`** (`B/Services/ApplicationEditingPolicy.cs`) [V]: `CanEdit` = SystemAdmin, or same tenant and (`IsInRole("TenantAdmin")` or workspace BuilderAdmin/Editor or app creator) (`:7-15`); `CanView` adds BuilderViewer (`:17-25`). Enforced on non-admin metadata writes in `SaveChanges` (`B/Data/BuilderDbContext.cs:526-588`); the app list shows non-admins only Published apps or their own (`:474-477`).

**`BuilderAuthorizationService`** (`B/Services/BuilderAuthorizationService.cs`) [V]. Every method returns early for a "tenant administrator" = SystemAdmin, or `IsInRole("TenantAdmin")` with matching tenant claim (`:163-166`).

| Method | What it checks |
|---|---|
| `ObjectCapabilities` (`:19-30`) | app- or object-wide permissions (RecordId null) with a grant → read/create/update/delete flags; ignores record grants |
| `HasMenuPermission` (`:32-46`) | tenant; app-user token bound to app; any Active permission whose `Key` = menu key, with a grant |
| `EnsureRecordAccess` (`:48-61`) | object/app permission for the action with a grant, else a permission scoped to that RecordId with a grant; no permission rows → deny |
| `EnsureObjectAccess` (`:63-79`) | table-wide grant, or at least one record-scoped grant (caller must then filter) |
| `FilterRecords` (`:81-102`) / `RecordGrantIds` (`:105-121`) | in-memory filter / id list (null = table-wide) of granted records |
| `ResolveApplicationId` (`:123-135`) | tenant match; object in tenant; app-user token's `builder_application_id` = object's app |
| `HasGrant` / `SubjectKeys` (`:137-159`) | subject `user` = NameIdentifier/sub; `group` = `builder_group_id`; `role` = `builder_app_role` + `role` claims (Portal roles included) |

Legacy `BuilderMetadataService.HasPermission` (`B/Services/BuilderMetadataService.cs:1238-1254`) also accepts a `permission`/`builder_permission` claim `resource:action` or `*`: the only place a Portal permission claim has an effect (used by `/applications/{id}/permissions/check`, `B/Endpoints/AuthorizationEndpoints.cs:10-14`, and connector execute).

**Model** [V]:
- `BuilderPermission` (`B/Data/Entities/BuilderPermission.cs:5-13`): ApplicationId, Key, Name, ResourceType, Action, optional ObjectId, optional RecordId. The admin API accepts only resource `object|application` and action `read|create|update|delete` (`B/Endpoints/TenantAccessEndpoints.cs:258-259`), so `approve`, `export` or `connector/execute` permissions cannot be created. The legacy create/grant endpoints are not mapped (`B/Endpoints/PermissionsEndpoints.cs:8,10-14`) → [I] non-admins can never execute connectors.
- `BuilderPermissionGrant` (`BuilderPermissionGrant.cs:5-7`): PermissionId, SubjectType `user|group|role`, SubjectId. The grant API requires an active `BuilderApplicationUser` id, an active `BuilderUserGroup` id, or an active `BuilderApplicationRole.Key` (`TenantAccessEndpoints.cs:306-323`).
- App users (`B/Data/Domain/BuilderApplicationUser.cs:4-14`): Email, DisplayName, IsActive, MustChangePassword, SecurityVersion. **No job title, department, company or location.** Memberships (`BuilderApplicationMembership.cs:4-10`): ApplicationId, UserId, free-text `Role`, not validated against roles (`B/Services/BuilderApplicationUserService.cs:78,107,182-199`). Roles (`BuilderApplicationRole.cs:3-9`): Key, Name, IsSystemRole, IsActive, tenant-wide. Groups and group memberships (`BuilderUserGroup.cs`, `BuilderUserGroupMembership.cs`); group → role per app (`BuilderGroupRoleAssignment.cs:4-11`).
- App-user token (`BuilderApplicationUserService.cs:20-70`): needs membership in the app or a group role for it (`:43`); claims `sub`, `tenant_id`, `builder_user`, `security_version`, `builder_application_id`, `builder_app_membership`, `builder_app_role` (membership roles + group role keys), `builder_group_id` (`:51-64`); 45 min. Changes bump `SecurityVersion` → immediate revocation (`:109,204,217,230`).
- Workspace access (`B/Data/Domain/BuilderWorkspaceAccess.cs:4-10`, roles BuilderAdmin/Editor/Viewer). Token claims `builder_workspace_user`, `builder_workspace_role`, plus role `Developer` for Admin/Editor else `BuilderViewer` (`B/Services/BuilderWorkspaceAuthService.cs:114-125`).
- Administration: `/tenant-access/*` (users, groups, members, roles, group-roles, permissions, grants) only for SystemAdmin or `IsInRole("TenantAdmin")` (`TenantAccessEndpoints.cs:8-12,335`); `/application-users` the same (`B/Endpoints/BuilderApplicationUserEndpoints.cs:16-25,72-76,95`).
- **Field level**: `BuilderField.ConfigurationJson.permissions.readRoles|writeRoles`, matched case-insensitively to `role`/`builder_app_role` claims; no config or empty list = allowed (`B/Services/FormRuntimeService.cs:191-221`). Read filter `FilterReadableAsync` (`:98-112`); write protection `PreserveUnwritableFieldsAsync` (`B/Services/TenantRecordService.cs:199`). `builder_field_read` claims are read (`FormRuntimeService.cs:29-33,103-110`; `DynamicQueryService.cs:46`; `PublishedApplicationAiService.cs:207`) but **no token issuer emits them** (repo grep): dead path.
- **Menu `PermissionKey`** (`B/Data/Entities/BuilderApplicationMenuItem.cs:14`): menus without a key are shown to all; with a key → `HasMenuPermission` (`B/Endpoints/PublishedApplicationEndpoints.cs:56-63`). Screens have no permission of their own; their data calls are checked.

## 3. Enforcement points

| Point | What is checked | Evidence |
|---|---|---|
| Published app definition | app-user bound to app; **every** object must be readable, else 403 for the whole app | `B/Endpoints/PublishedApplicationEndpoints.cs:9-31` [V] |
| Published menus | Visible + PermissionKey grant | same file `:33-79` [V] |
| Record create | object `create`, field write rules, validation | `B/Services/TenantRecordService.cs:127-141` [V] |
| Record get / list | `EnsureRecordAccess read`; list = `EnsureObjectAccess` + `FilterRecords` over the latest 1000 only + field filter | `TenantRecordService.cs:154-177` [V] |
| Record update / delete | `EnsureRecordAccess update/delete`; unwritable fields preserved | `TenantRecordService.cs:194,199,251` [V] |
| Record links | update on both ends; read on list | `B/Services/TenantRelationshipService.cs:29-30,78-79,95-96` [V] |
| `/records/query` (`DynamicQueryService`) | object read; filter/sort fields searchable and readable; granted ids pushed into SQL; field filter on output | `B/Services/DynamicQueryService.cs:13-22,43-57` [V] |
| Reports | definitions listable by any tenant user (`B/Endpoints/ReportingEndpoints.cs:11-17`); POST run is under `/reports` → designer roles only (filter `:78`), then DynamicQuery; GET `/reports/{objectId}/run` = record list; no report-level permission | `ReportingEndpoints.cs:18-51` [V] |
| Dashboards runtime | `CanView` (TenantAdmin, workspace roles, creator; not app users or plain Portal users), then per-object read, per-field read, record grants | `B/Endpoints/DashboardRuntimeEndpoints.cs:14-78` [V] |
| Excel/CSV/PDF export (UI) | client-side from rows already loaded; no server export endpoint, export permission or audit | `C/shared/sorte-components/data-grid/data-grid.component.ts:764-790` [V] |
| Scheduled report CSV | **runs as a synthetic SystemAdmin** → no record or field filtering; stored as latest.csv, optionally emailed to the address in the job payload; download for `CanEdit` users | `B/Services/ScheduledJobActionDispatcher.cs:292-345`; `B/Endpoints/ScheduledJobsEndpoints.cs:44-57` [V] |
| Workflow task decision | object read; if assigned: assignee (app member), role member or delegate; admins bypass; self-approval blocked only where the step requires it; **unassigned tasks can be decided by anyone with object read** | `B/Services/TenantWorkflowRuntimeService.cs:307-359` [V] |
| Purchase approval | record read; requester cannot approve own; task assignee; approver routed by department head / manager chain and approval limit | `B/Services/PurchaseApprovalRuntimeService.cs:176-190,276-320,461-477` [V] |
| Connector execute | `HasPermission(connector, execute)` | `B/Services/ConnectorExecutionService.cs:42-44` [V] |
| Integration runtime credentials | app user with menu permission `integrations.execute`, or admin + `CanView`; the Portal path checks claim `permissions` (plural), which Portal never issues; returns decrypted secrets (KI-02, still on master) | `B/Endpoints/TenantConfigurationsEndpoints.cs:85-125,315-326` [V] |
| Blob documents | upload: roles SystemAdmin/TenantAdmin/Developer (KI-30); read: tenant match | `Api/UppaFederation.BlobApi/BlobApi.cs:16-31,73-79` [V] |
| Blob app files | SystemAdmin, or app-user token for that tenant and app; no record link | `BlobApi.cs:38-64,81-88` [V] |
| Solution documents | list/search: authenticated + tenant; upload/index: SystemAdmin/TenantAdmin/Developer | `B/Endpoints/SolutionDocumentsEndpoints.cs:12-71` [V] |
| Published assistant + AG-UI | token tenant; app user bound to app, others need `CanView`; catalog = readable objects × readable fields; data via DynamicQuery as the user; output is a read-only UI spec | `B/Services/PublishedApplicationAiService.cs:30-53,180-226`; `B/Endpoints/PublishedApplicationAiEndpoints.cs:14-70` [V] |
| MCP | same service; tools: catalog + bounded read query (≤ 8 fields, ≤ 100 rows); no write tools | `B/Services/PublishedApplicationMcpTools.cs:15-47`; `B/Program.cs:272-274` [V] |
| Designer AI | `CanEdit`; schema metadata only; objects filtered by read; proposals need a human accept | `B/Endpoints/AI/AiDesignerEndpoints.cs:38,81,127,161` [V] |
| Knowledge chat | tenant only; any authenticated tenant user can add, publish, search and ask; no document ACL | `B/Endpoints/KnowledgeEndpoints.cs:12-24`; `B/Services/KnowledgeService.cs:57`; `B/Services/AiGatewayService.cs:21-52` [V] |
| HR module | SystemAdmin or `IsInRole("TenantAdmin")` only | `B/Endpoints/Hr/HrManagementEndpoints.cs:520-526` [V] |
| Automation (workflows, rules, webhooks, scheduled jobs) | runs as a synthetic SystemAdmin principal | e.g. `TenantWorkflowRuntimeService.cs:60`; `B/Services/RuleRecordActionService.cs:35`; `B/Endpoints/Connectors/IntegrationWebhookEndpoints.cs:109` [V] |

## 4. Record visibility

- Decided only by grants [V]: a table-wide grant (app- or object-scoped, RecordId null) shows all records of the object; otherwise only records with a record-scoped permission + grant (`BuilderAuthorizationService.cs:81-121`). Tenant administrators see everything.
- Record grants are assigned manually by a tenant admin: one `BuilderPermission` per record (ObjectId + RecordId, `TenantAccessEndpoints.cs:255-270`), then a grant (`:306-323`). Nothing assigns them automatically; record creation adds no grant (`TenantRecordService.cs:30`) [V] → [I] a user with only `create` cannot read back their own record.
- No owner / created-by rule: `BuilderRecord` holds only ObjectId + DataJson (`B/Data/Entities/BuilderRecord.cs:3-7`); base `CreatedByUserId` is set only for applications (`BuilderDbContext.cs:533-535`) [V].
- No department, company or location filter anywhere in data access [V]. Department and manager data exist only as template records (purchase template `employees`, `departments`, `org-unit`; `B/Data/BuiltInPurchaseTemplate.cs:262-276`) and HR entities (`B/Data/Entities/Hr/Personnel.cs:21-32`), used for approval routing, not visibility.
- Default when a user can read an object: all records, and all fields that have no `readRoles`.
- **Revocation defect** [V code, I runtime]: deleting a permission or grant only sets `RecordState = Deleted` (`TenantAccessEndpoints.cs:291-297,326-332`). The EF filters on these entities check tenant/app only (`BuilderDbContext.cs:488-495`), and `BuilderAuthorizationService` never filters `RecordState` (only `HasMenuPermission` filters the permission row, `:43`; no method filters the grant row). Deleted permissions and revoked grants keep granting access.

## 5. Denied attempts and audit

- Denials are `Results.Forbid()` (filters, endpoints) or `UnauthorizedAccessException` → 403 via the global handler, which calls `LogError` with path and trace id only, no user, tenant or action (`B/Program.cs:55-90`) [V]. `Forbid()` results are not logged by app code; no `OnForbidden`/`OnChallenge`/`OnAuthenticationFailed` hooks in Portal, Builders or the gateway [V]. Portal login failures are not logged (`P/EndPoints/Auths/AuthEndpoints.cs` has no logger) [V]. AG-UI turns a 403 into a `RUN_ERROR` event without logging (`PublishedApplicationAiEndpoints.cs:65-70`) [V].
- **No denied attempt is written to `BuilderAuditEvent`** [V].
- Schema (`B/Data/Entities/BuilderAuditEvent.cs:5-10` + `BuilderEntity.cs:5-12`): TenantId, EventType, ResourceType, ResourceId, ActorId (NameIdentifier or name, `B/Services/AuditService.cs:10`), DataJson, CorrelationId, CreatedAt. No outcome, application id, IP, or before/after values.
- Events written via `AuditService.Record` or `db.AuditEvents.Add` [V]: `record.created|updated|deleted` (`TenantRecordService.cs:37,121,223,262`; `RuleRecordActionService.cs:91`; `WorkflowRecordUpdateService.cs:152`); `workflow.started|task.assigned|task.completed|task.cancelled|task.failed|cancelled|failed|transitioned|action.retry-requested|trigger.retry-requested` (`TenantWorkflowRuntimeService.cs:133-1793`); `workflow.delegation.created|deactivated`, `workflow.approval-policy.created|deleted`, `workflow.task-notification.retry-requested`; `purchase.approval.submitted|cancelled-no-approver|<decision>` (`PurchaseApprovalRuntimeService.cs:101,143,266`); `rule.created|updated|deleted|triggered|invalid|version.restored`, `rules.evaluated`, `rules.actions.queued`; `connector.executed|failed` (`ConnectorExecutionService.cs:136,158`); `ai.request.completed` (knowledge chat only, `AiGatewayService.cs:50`); `knowledge.document.created|published`; `notification.send`; `hr.<operation>`; and PascalCase design events: ApplicationPublished, ApplicationActivated, ApplicationSetPassive, ApplicationDeletionRequested/Approved/Rejected, ApplicationSourceExported, PublishedApplicationDraftCreated/Promoted, StarterTemplateUpdateApplied, Ai{Application,Dashboard,Rule,Workflow,WorkflowEdit}ProposalAccepted, NotificationPreferencesUpdated, PlatformEventRetried.
- Not audited: record reads, report runs, dashboard views, exports, scheduled CSV, logins, and all permission/grant/role/membership/group changes (`TenantAccessEndpoints.cs` has no audit call).
- AI: one `BuilderAiUsage` row per call (UserId, ApplicationId, Feature, Outcome, tokens; `B/Data/Entities/BuilderAiUsage.cs:5-16`, written at `B/Services/AiUsageMeter.cs:102`); MCP calls go to ILogger with user, app, sanitized arguments and a hash (`PublishedApplicationMcpTools.cs:49-56`). Which records the AI read is not recorded.
- Integrity: `POST /audit-events` lets any authenticated tenant user write arbitrary events; `GET /audit-events` returns all tenant events to any tenant user (`B/Endpoints/AuditEndpoints.cs:10-16`) [V].

## 6. Portal roles vs Builders permissions

- SystemAdmin / sysAdmin bypasses everything in Builders (`B/Data/Entities/BuilderRoleNames.cs:26-35`) [V].
- **Role-name mismatch** [V code, I runtime]: Portal seeds and assigns "Tenant Admin" (`P/Services/RoleNames.cs:12`; `P/Services/CompanyService.cs:155`). `BuilderRoleNames.IsTenantAdmin` accepts both spellings (`BuilderRoleNames.cs:13-23`), but about 20 checks use `user.IsInRole("TenantAdmin")` (ordinal, no space): `BuilderAuthorizationService.cs:165`, `DynamicQueryService.cs:45`, `FormRuntimeService.cs:192`, `ApplicationEditingPolicy.cs:13,23`, `BuilderDbContext.cs:15`, `TenantAccessEndpoints.cs:335`, `BuilderApplicationUserEndpoints.cs:95`, `TenantConfigurationsEndpoints.cs:314,324,344`, HR, workflow and purchase approval. No claims transformation exists (repo grep). → A Portal "Tenant Admin" passes the designer filter but gets 403 on tenant-access and app-user administration, is not a record/field super-user, and cannot see other users' draft apps. The client normalizes role names (`C/core/services/auth/auth.service.ts:111-121`), so the UI offers admin features the server rejects. Likewise Portal "Portal Developer" is not Builders `Developer` [I].
- Other Portal roles: their names enter `HasGrant` as role subjects (`BuilderAuthorizationService.cs:142`), but the grant API accepts only active app-role keys, normalized to lowercase-hyphen (`TenantAccessEndpoints.cs:316,337`), and the SQL `= ANY` comparison is case-sensitive → [I] a role grant never matches a Portal role ("User" vs "user"). User grants must be `BuilderApplicationUser` ids (`:314`), a different table from Portal users. → A plain Portal user has no data rights in apps; Portal permission claims matter only in `HasPermission` (`BuilderMetadataService.cs:1249`).
- Path to app permissions today: a tenant admin creates a Builders application user (`/application-users` or `/tenant-access/users`), adds membership, groups and roles, creates permissions and grants; the user signs in through the app-user login (`B/Endpoints/BuilderApplicationUserEndpoints.cs:8-14`) with credentials separate from Portal [V]. That login is not in the gateway public list (`Api/UppaFederation.LoadBalancing/Middleware/GatewayTokenValidationMiddleware.cs:37-55`) [I: may work only when Builders is reached directly]. It has no rate limit (`B/Program.cs:276`, no `RequireRateLimiting`) and no lockout [V].

## 7. API access for non-UI clients

- `ApplicationIntegratorKey` (`Api/UppaFederation.Models/ApplicationIntegratorKey.cs:3-17`: ApplicationKey, SecretKey, CompanyId, ApplicationId): CRUD only; nothing authenticates with it (repo grep) [V] → grants nothing.
- Gateway Basic user (`Api/UppaFederation.LoadBalancing/Program.cs:150-155`; identity = `name` + `auth_type=basic`, `Authentication/GatewayBasicAuthenticationHandler.cs:41`) passes the gateway on any route (`GatewayTokenValidationMiddleware.cs:19-34`). Portal and Builders accept only JWTs; IntegrationsApi accepts Bearer and BuilderAppUser (`Api/UppaFederation.IntegrationsApi/Program.cs:13,28`) → [I] Basic reaches no data. Gateway routes carry no `AuthorizationPolicy`; services enforce.
- MCP `/api/v1/published-runtime/mcp`: any Portal, workspace or app-user JWT; read-only catalog and query under the caller's permissions (§3) [V].
- Integration webhooks: HMAC, outside the auth group; records are created as SystemAdmin (`B/Program.cs:268`; `IntegrationWebhookEndpoints.cs:109`) [V].
- Any JWT holder can call the same REST endpoints as the UI; enforcement is server-side (§3). There are no API keys, scopes or client-credential flow [V]. The target `Identity.Api` (permissions claim, RLS) is not in the AppHost manifest (`Api/UppaFederation.AppHost/api-services.json`) [V].

## 8. Client (`Clients/AntsoftBuilder`)

- `PermissionService.has()` returns true for every standard role before checking `permissions` (`C/core/services/auth/permission.service.ts:10-25`), but it is **not used anywhere** (grep) [V]: KI-11's second point is dead code.
- Route guards by role name: `systemAdminGuard`, `tenantAdminGuard`, `tenantConfigurationAdminGuard` (`C/core/services/auth/role.guard.ts:5-21`); `publishedApplicationGuard` = valid app-user session for that tenant and app, or SystemAdmin/TenantAdmin (`published-application.guard.ts:6-20`) [V].
- CRUD buttons follow `GET /objects/{id}/record-capabilities` (`C/shared/components/crud.component.ts:48-54,113`; `C/pages/builders/template-screen/template-screen.component.ts:184-185`). Capabilities ignore record grants (`BuilderAuthorizationService.cs:23-24`) → [I] users with only record grants see no actions.
- The server enforces independently for records, query, dashboards, menus and AI (§3) [V]. Exports are client-side (§3).

## 9. Candidates for known-issues (new on 2026-12-10)

- AUTH-01 High: revoked grants and deleted permissions still grant access (§4).
- AUTH-02 High: "Tenant Admin" vs `IsInRole("TenantAdmin")` (§6).
- AUTH-03 High: scheduled report CSV bypasses record and field rules and can be emailed to any address (§3).
- AUTH-04 Medium: any tenant user can forge and read audit events (§5).
- AUTH-05 Medium: Builders does not re-check Portal user lock or deactivation (§2).
- AUTH-06 Medium: unassigned workflow tasks can be decided by any object reader (§3).
- AUTH-07 Low: knowledge documents have no ACL; any tenant user can add and publish (§3).
- AUTH-08 Low: dead paths: `builder_field_read`, client `PermissionService`, Portal `PermissionHandler`, `ApplicationIntegratorKey`.

## MVP-07 and SL-13 coverage

| Item | Status | Evidence | What is missing |
|---|---|---|---|
| MVP-07 roles with screen view / create / view / edit / delete | partial | Builders app roles, CRUD permissions, grants (`TenantAccessEndpoints.cs:177-323`); menu PermissionKey (`PublishedApplicationEndpoints.cs:56-63`) | screen-level permission (menus only); Portal roles do not map; role grants cannot target Portal roles; tenant-admin name mismatch |
| AC1 a role limits screens and actions | partial | `EnsureObjectAccess` / `EnsureRecordAccess` on all record paths; UI capabilities | screens not enforced server-side; capabilities ignore record grants; revocation defect (AUTH-01) |
| AC2 tenant A cannot reach tenant B (screen, API) | exists | gateway authn; `TenantAccessEndpointFilter.cs:55-59`; `TenantRuntimeContextFactory.cs:9-16`; EF filters `BuilderDbContext.cs:488-495`; Portal `EntityEndpointBuilder.cs:97-115` | DB-level isolation (RLS); audit of SystemAdmin cross-tenant access; Portal entities without CompanyId are readable by all; KI-02 |
| AC4 same-tenant users blocked from departments / purchasing records | missing (only manual record grants) | `BuilderAuthorizationService.cs:81-121` | department/company/location attributes on users and records; rule-based row filters; automatic grants on create |
| AC6 AI does not query or act on unauthorized records | exists for reads; no AI actions | AI and MCP go through `DynamicQueryService` with the user principal (`PublishedApplicationAiService.cs:100,202-226`) | inherits the AC4 gaps; knowledge chat has no ACL; checks for future AI actions |
| AC7 reports and Excel exports contain no unauthorized records | partial | report run via DynamicQuery; UI export from server-filtered rows | scheduled CSV runs as SystemAdmin (AUTH-03); report definitions visible to all; no export permission or audit |
| AC8 unauthorized attempts blocked and recorded in history | partial (blocked, not recorded) | 403s at every point in §3 | audit record of denials; Forbid not logged; error log lacks user and tenant |
| MVP-07 SaaS and on-premise | partial [U] | same code; one shared DB connection (`TenantRuntimeContextFactory.cs:25`) | no on-premise identity or isolation variant found |
| MVP-07 check order Tenant → role → organization → AI → record | partial | tenant filter → grant (user/group/role) → record grant → field filter | organization step |
| MVP-07 job title on user | missing | none in `User.cs` or `BuilderApplicationUser.cs`; HR `Personnel.JobTitleId` and template `employees.job-title` are business data | link user ↔ job title; use in authorization |
| SL-13 tenant | exists | as AC2 | RLS; audit of SystemAdmin access |
| SL-13 company / business unit | missing | Portal Company = tenant | intra-tenant company/BU dimension |
| SL-13 location | missing | nothing found | whole dimension |
| SL-13 department | missing | only approval routing (`PurchaseApprovalRuntimeService.cs:276-320`) | department-based visibility |
| SL-13 role and permission | partial | Builders model (§2); Portal claims unenforced | Portal ↔ Builders link; tenant-admin name; revocation; approve/export/execute actions |
| SL-13 application | exists | permissions per ApplicationId; app-user token bound to app (`BuilderAuthorizationService.cs:130-133`) | Portal users see all published apps of their tenant |
| SL-13 record | partial | record-scoped grants | manual, one permission row per record; no owner rule; list cut at 1000 |
| SL-13 field (cost, price, salary) | partial | `readRoles` / `writeRoles` (`FormRuntimeService.cs:191-221`), applied to records, query, dashboards, AI | default open; role names only; no masking; `builder_field_read` never issued |
| SL-13 action (create, update, delete, approve) | partial | CRUD enforced; approval by task assignment | `approve` permission; unassigned tasks open (AUTH-06) |
| SL-14 enforcement by the platform, not by AI | exists | AI reads via `DynamicQueryService`; MCP is read-only | keep the same path for future AI actions |
| SL-15 AI queries and actions auditable | partial | `BuilderAiUsage`; MCP ILogger line; proposal-accept audit events | DB audit of what data the AI read; published assistant not in `BuilderAuditEvent` |
