---
title: Known Issues and Traps
status: draft
owner: TBD
last_verified: 2026-12-10
code_snapshot:
  api: master 5aa9099 (KI-01..50); 9c9a34e (KI-51..70); bb41f9b (KI-71..79; code unchanged since 9c9a34e)
  builder: master 63993c5
  designstudio: master 2f113be
sources:
  - inventory: ../_work/inventory/*.md (2026-12-08)
---

# Known Issues and Traps

Defects and traps found while inventorying the code on 2026-12-08. They come from **reading code and config only**; nothing was built or run. **Confidence:** `verified` = read in code; `inferred` = follows from code, not tested at runtime. Requirement gaps (missing features) are not listed here; they go to the [gap matrix](gap-matrix.md).

Severity: **High** — security exposure or a core flow broken · **Medium** — wrong behaviour or a likely break · **Low** — hygiene, dead code, drift.

## Security

| ID | Sev | Issue | Evidence | Confidence |
|---|---|---|---|---|
| KI-01 | High | Plaintext DB, RabbitMQ, JWT, encryption and third-party credentials are committed in tracked `appsettings.json` files, force-added despite the `**/appsettings.json` ignore rule. Images must stay private for the same reason. Since `61059e9` (2026-12-10) `Api/.gitignore` no longer ignores `appsettings*.json` at all: 19 such files are tracked, and the untracked `UppaFederation.IntegrationsApi/appsettings.Development.json` is no longer ignored. `UppaFederation.AppHost/.env.example` and `Clients/AntsoftBuilder/sort-rest.rest` also hold credential-like values (pattern check only; values not inspected). | `Api/UppaFederation.{AppHost,LoadBalancing,Portal,Builders,DesignerStudio}/appsettings.json`; `git ls-files`; `Api/.gitignore` (`61059e9`); `Api/.github/workflows/deploy-images.yml:10-11` | verified |
| KI-02 | High | Builders returns **decrypted** ERP credentials to published-app users who hold the `integrations.execute` menu permission and to the tenant's TenantAdmin/SystemAdmin. Fixed on branch `feature/logo-b2b-v2` with an internal key. | `Api/UppaFederation.Builders/Endpoints/TenantConfigurationsEndpoints.cs:83-125,315-326` | verified (exposure via gateway inferred) |
| KI-03 | High | Seeded `sysadmin` account has a hard-coded default password and is not forced to change it. | `Api/UppaFederation.Portal/DataDbContext/MasterSeed.cs:6,114-132` | verified |
| KI-04 | Medium | Column encryption is AES-CBC with an all-zero IV and no MAC: deterministic, equal values give equal ciphertext. | `Api/UppaFederation.EncryptEFCoreColumn/GenerateEncryptionProvider.cs:23-29` | verified |
| KI-05 | Medium | All JWT kinds (Portal, BuilderAppUser, BuilderWorkspace) are signed with one HMAC key; only issuer/audience tell them apart. | `Api/UppaFederation.LoadBalancing/Program.cs:69-155` | verified |
| KI-06 | Medium | The gateway strips a client-sent `X-Sorte-Published-Host`, but Builders trusts `X-Uppa-Published-Host`, which the gateway never strips. Fixed on branch `feature/logo-b2b-v2` (gateway strips both and sets `X-Uppa-Published-Host`). | `Api/UppaFederation.LoadBalancing/Program.cs:43-50`; `Api/UppaFederation.Builders/Program.cs:110` | verified |
| KI-07 | Medium | Portal permission claims are issued but never enforced; only 2 permissions are seeded, so most roles get none. Authorization is effectively SystemAdmin vs others. | `Api/UppaFederation.Portal/Services/PermissionAuthorization.cs`; `DataDbContext/MasterSeed.cs:12,105-112` | verified |
| KI-08 | Medium | Portal maps endpoint classes **without authorization** when the type name or namespace contains "auth" or "public". Builders uses the same helper (no exposure found there today). | `Api/UppaFederation.Shared/EndPoints/EndPointExtensions.cs:21-74`; `Api/UppaFederation.Builders/Program.cs:267` | verified |
| KI-09 | Medium | `POST /logging/level` is anonymous in BlobApi and Builders. | `Api/UppaFederation.BlobApi/Program.cs:79`; `Api/UppaFederation.Builders/Program.cs:283` | verified (Builders inferred) |
| KI-10 | Medium | PaymentGateway has no authentication and takes the tenant from a client header `X-Tenant-Id`. Payments live in memory. | `Api/UppaFederation.PaymentGateway/Endpoints.cs:14`; `Interfaces/InMemory.cs` | verified |
| KI-11 | Medium | Builder client: the AG-UI agent uses raw `fetch` (no XSRF header). `PermissionService.has()` returns true for standard roles before checking permissions, but the service is not used anywhere (2026-12-10), so only the AG-UI part has effect. | `Clients/AntsoftBuilder` (see `_work/inventory/clients.md`) | verified |
| KI-12 | Low | IntegrationsApi exposes the Connectors.Json endpoints anonymously. | `Api/UppaFederation.IntegrationsApi/Program.cs:130-145` | verified |

## Broken or likely broken flows

| ID | Sev | Issue | Evidence | Confidence |
|---|---|---|---|---|
| KI-20 | High | Published-app host lookup never resolves. Behind the gateway, the gateway sets `X-Sorte-Published-Host` but Builders reads `X-Uppa-Published-Host`; on the dev server Caddy sends `/config/gateway.json` straight to Builders and nothing sets either header. Gateway side fixed on branch `feature/logo-b2b-v2`. | `Api/UppaFederation.LoadBalancing/Program.cs:48-50`; `Api/UppaFederation.Builders/Program.cs:110`; `Api/DEV-DEPLOYMENT.md` §6 | verified (effect inferred) |
| KI-21 | High | Token issuer/audience drift: gateway and Builders both default the BuilderWorkspace audience to `antsoft.builder.workspace`, but AppHost overrides only Builders (to `sorte.builder.workspace`), so the gateway rejects workspace tokens; BlobApi expects `uppa.builder.*` app-user tokens, Builders issues `sorte.builder.*`. | `Api/UppaFederation.AppHost/api-services.json:80-83`; `Api/UppaFederation.Builders/Services/BuilderWorkspaceAuthService.cs:126-127`; `Api/UppaFederation.LoadBalancing/Program.cs:143`; `Api/UppaFederation.BlobApi/ApplicationServiceExtensions.cs:44-46` | verified config (runtime inferred) |
| KI-22 | High | IntegrationsApi invoke reads the raw `sub` claim: the JWT handler renames `sub` in Builder tokens, and Portal tokens carry no `sub` at all (`nameid`). Every user gets 401. Fixed on branch `feature/logo-b2b-v2`. | `Api/UppaFederation.IntegrationsApi/ConfiguredConnectors.cs:358`; `Api/UppaFederation.ApiDefaults/ApiConventions.cs:35` | verified + branch commit message |
| KI-23 | Medium | Gateway routes `/payment/*` and `/blob/*` rewrite to paths the services do not serve. | `Api/UppaFederation.LoadBalancing/appsettings.json`; `Api/UppaFederation.PaymentGateway/Endpoints.cs`; `Api/UppaFederation.BlobApi/BlobApi.cs` | verified config (runtime inferred) |
| KI-24 | Medium | Gateway `builderservice` route allows GET/POST/PUT/DELETE/OPTIONS, not PATCH; the Builder client sends PATCH for screen rename and job toggle. | `Api/UppaFederation.LoadBalancing/appsettings.json`; `Clients/AntsoftBuilder/…/builders-api.service.ts:510,664` | inferred |
| KI-25 | Medium | Design Studio production build ships `gateway.json` pointing to `http://localhost:11000`. | `Clients/ANTSoftDesignStudio` (see `clients.md`) | verified |
| KI-26 | Medium | DesignerStudio SQLite catalog sits under `/app`, the volume is mounted at `/Contents/Data`: the catalog DB likely resets on container rebuild. | `Api/UppaFederation.DesignerStudio/Program.cs:20-22`; `api-services.json` | inferred |
| KI-27 | Medium | IntegrationsApi `AllowedHosts` (`…;integrations`) does not include the service name `integrations-service`; proxied calls may be rejected. | `Api/UppaFederation.IntegrationsApi/appsettings.json:2` | inferred |
| KI-28 | Low | `/health` is mapped only in Development, but AppHost health-checks every service; PaymentGateway has none. | `Api/UppaFederation.ServiceDefaults/Extensions.cs:106-123` | verified (effect inferred) |
| KI-29 | Low | IntegrationsApi external paths double the segment: `/integrations/integrations/…`. | gateway route + `ConfiguredConnectors.cs` | verified |
| KI-30 | Low | BlobApi requires roles `TenantAdmin`/`Developer`, but the seeded tenant-admin role is named `Tenant Admin`, and `Developer` only appears in Builder workspace tokens. | `Api/UppaFederation.BlobApi/BlobApi.cs`; `Api/UppaFederation.Portal/Services/RoleNames.cs` | inferred |
| KI-31 | Low | `/blob` missing from the Builder dev proxy (`proxy.conf.js`); document downloads break under `ng serve`. | `Clients/AntsoftBuilder/proxy.conf.js` | inferred |
| KI-32 | Low | Realtime pushes nothing: no running publisher marks events user-facing; `portal-api` and `blob-api` queues have no handlers and drop messages. | `Api/UppaFederation.Messaging/*`; `Api/UppaFederation.Realtime/Services/RealtimeEventForwarder.cs:17-19` | verified |
| KI-33 | Low | Users with two-factor enabled cannot log in; `verify-otp` returns 410. | `Api/UppaFederation.Portal/EndPoints/Auths/AuthEndpoints.cs:33-34,96` | verified |

## Drift, quality and scale

| ID | Sev | Issue | Evidence | Confidence |
|---|---|---|---|---|
| KI-40 | Medium | CI builds but runs no tests; there are no tests for Builders, Rules or Workflows. IntegrationsApi tests exist only on a branch. | `Api/.github/workflows/builders-ci.yml` | verified |
| KI-41 | Medium | Four deployment descriptors disagree on DB layout, issuer names and registries; the generated compose is stale. | `aspire-output/docker-compose.yaml`, `compose.yaml`, `sorte_stack.yaml`, `deploy-images.yml` | verified |
| KI-42 | Medium | Published snapshot is incomplete, and runtime validation reads live field and rule rows instead of the snapshot. | `Api/UppaFederation.Builders/Services/BuilderMetadataService.cs:887-918`; `Services/FormRuntimeService.cs:20-45` | verified (impact inferred) |
| KI-43 | Medium | Filtered queries, reports and dashboards load all records of an object into memory. Each returned record also reloads the object's field list from the database to filter readable fields (N+1). | `Api/UppaFederation.Builders/Services/DynamicQueryService.cs:34-40`; `Api/UppaFederation.Builders/Services/FormRuntimeService.cs:98-101` | verified (impact inferred) |
| KI-44 | Low | Modular projects load resources as `sortePlatform.*` and would fail at startup; Workflows' integration step uses Basic auth that IntegrationsApi rejects. | `Api/UppaFederation.Designer.Contracts/DesignerDefinitionValidator.cs:15`; `Api/UppaFederation.Workflows/WorkflowDatabase.cs:57`; `ProcessDispatches.cs:53-66` | verified (unwired code) |
| KI-45 | Low | Template-specific logic is hard-coded in the engine (`purchase-starter`, `"purchaseApproval"`); the HR module is fixed EF entities, not metadata. | `Api/UppaFederation.Builders/Services/PurchaseApprovalRuntimeService.cs`; `Services/PurchaseOrganizationService.cs:16`; `Data/Entities/Hr/*` | verified |
| KI-46 | Low | IntegrationsApi reads the connector base URL from the encrypted `DatabaseName` column; `ClientSecret` reuses `Token`. | `Api/UppaFederation.IntegrationsApi/ConfiguredConnectors.cs:104-108` | verified |
| KI-47 | Low | `Builders/Dockerfile` uses .NET 10 images for a net11.0 project. | `Api/UppaFederation.Builders/Dockerfile` | verified |
| KI-48 | Low | Builder i18n check fails on 11 mismatched keys (en 2805, tr 2798). | `Clients/AntsoftBuilder/tools/check-ui-translations.mjs` | verified (run by inventory) |
| KI-49 | Low | Client default base domain `sortebilisim.com` vs server `uppaplatform.com`; both client apps share `localStorage['accessToken']` and Design Studio logout clears it. | see `clients.md` | verified |
| KI-50 | Low | Unused packages and dead code across services (Mediator, KeyVault, Vault container, Qdrant, Azure OpenAI, Ionic, plugin registry, `PublishedAppTemplate`, `Integrations.Logo`). | inventory notes | verified |

## Authorization (found 2026-12-10, master 9c9a34e)

Details: [design/authorization-and-data-access.md](../design/authorization-and-data-access.md), [`_work/inventory/authorization.md`](../_work/inventory/authorization.md). `B/` = `Api/UppaFederation.Builders/`.

| ID | Sev | Issue | Evidence | Confidence |
|---|---|---|---|---|
| KI-51 | High | Revoked grants and deleted permissions keep granting access: delete only sets `RecordState = Deleted`, and authorization does not filter it (only `HasMenuPermission` filters permission state, not grant state). | `B/Endpoints/TenantAccessEndpoints.cs:291-297,326-332`; `B/Services/BuilderAuthorizationService.cs:23-148`; `B/Services/BuilderMetadataService.cs:1246,1253`; `B/Data/BuilderDbContext.cs:488-495` | verified (runtime inferred) |
| KI-52 | High | Portal assigns role "Tenant Admin"; 29 Builders checks in 21 files use strict `IsInRole("TenantAdmin")` (8 others use the tolerant `BuilderRoleNames.IsTenantAdmin`, so designer writes and app creation work). Tenant admins get 403 on access and app-user administration and are not record or field super-users, while the UI offers those features. | `Api/UppaFederation.Portal/Services/RoleNames.cs:12`; `B/Services/BuilderAuthorizationService.cs:165`; `B/Endpoints/TenantAccessEndpoints.cs:335`; client `auth.service.ts:111-121` | verified (runtime inferred) |
| KI-53 | High | Scheduled report CSV is built as a synthetic SystemAdmin: no record or field rules; the file is downloadable by app editors and can be e-mailed to any address in the job. Today the job always fails before writing: the runtime context factory throws when there is no HTTP user, and there is no run-now endpoint. Scheduled reports are broken, and the exposure goes live once that is fixed. Fix both together. | `B/Services/ScheduledJobActionDispatcher.cs:292-345`; `B/Endpoints/ScheduledJobsEndpoints.cs:44-57`; `B/Services/TenantRuntimeContextFactory.cs:9-18` | verified code |
| KI-54 | Medium | Any tenant user can write arbitrary audit events under their own identity (type, resource and data are caller-controlled) and read all of the tenant's audit events. | `B/Endpoints/AuditEndpoints.cs:10-16` | verified |
| KI-55 | Medium | Builders does not re-check a Portal user's lock or deactivation; access lasts until the token expires (up to 60 min). | `B/Bootstraping/ApplicationServiceExtensions.cs:155-178` | verified (effect inferred) |
| KI-56 | Medium | An unassigned workflow task can be decided by anyone who can read its object — including a user with a read grant on a single record of it. | `B/Services/TenantWorkflowRuntimeService.cs:307-359`; `B/Services/BuilderAuthorizationService.cs:71-78` | verified |
| KI-57 | Low | Knowledge documents have no access control; any tenant user can add, publish and search them, and knowledge chat uses them. | `B/Endpoints/KnowledgeEndpoints.cs:12-24`; `B/Services/AiGatewayService.cs:21-52` | verified |

## Organization and workflow (found 2026-12-10, master 9c9a34e)

Details: [`_work/inventory/organization-workflow.md`](../_work/inventory/organization-workflow.md).

| ID | Sev | Issue | Evidence | Confidence |
|---|---|---|---|---|
| KI-58 | High | Purchase `approval-delegations` records can never be saved: the absence is looked up by the employee's record id instead of by the absence's `employee` field. Substitute routing is unreachable. | `B/Services/PurchaseOrganizationService.cs:43-45` | verified code (runtime inferred) |
| KI-59 | Medium | When a task's due time passes, the whole workflow instance is set to Failed and its other tasks are cancelled — the opposite of a reminder or escalation. | `B/Services/WorkflowExecutionWorker.cs:157-161,573-590` | verified |
| KI-60 | Medium | Any object with key `purchase-requests`, in any app, is forced to `Draft` and its status cannot be edited — a platform-wide hard-code. | `B/Services/TenantRecordService.cs:133,201`; `B/Services/PurchaseApprovalRecordRules.cs:9-32` | verified |
| KI-61 | Medium | Two delegation models: generic delegates see purchase tasks in the inbox but are refused when deciding; purchase decisions do not record the principal. | `B/Services/PurchaseApprovalRuntimeService.cs:111-113,467-475`; `B/Services/TenantWorkflowRuntimeService.cs:1309-1314` | verified code (403 inferred) |
| KI-62 | Low | Escalation reassigns the task without an audit event; the original assignee is lost from the row. | `B/Services/WorkflowExecutionWorker.cs:130-145` | verified |
| KI-63 | Low | The HR org chart includes deleted personnel and ignores the department hierarchy. | `B/Endpoints/Hr/ManagerChildrenEndPoints.cs:11-55` | verified |
| KI-64 | Low | The purchase submit endpoint has no caller in the Builder client; no UI path to submit a purchase request was found. | `Clients/AntsoftBuilder/src/app/core/builders/builders-api.service.ts:632-633` | verified (other runtimes UNVERIFIED) |
| KI-65 | Low | Approval policies are copied into a workflow when applied; later policy edits never reach it. | `Clients/AntsoftBuilder/src/app/pages/builders/workflows/workflows.component.ts:383-394` | verified |
| KI-66 | Medium | The purchase template's `portal-user-id` field becomes the task assignee, but task notifications resolve recipients only through application memberships. With a real Portal user id the approver gets no notification ("The assignee is not an active member of this application."); only a Builders application-user id works end to end, despite the label. | `B/Services/PurchaseApprovalRuntimeService.cs:112,318`; `B/Services/PurchaseApprovalRecordRules.cs:50-51`; `B/Services/WorkflowExecutionWorker.cs:356` | verified code; failure inferred |
| KI-67 | Medium | Publishing a new system vocabulary release silently disables every tenant overlay built on the previous release (the effective vocabulary falls back to system concepts only) until each tenant rebases and republishes. Saving a draft demands the rebase, but the UI gives no warning that the published overlay is stale. | `B/Services/BusinessVocabularyStore.cs:35-47` | verified code |
| KI-68 | Medium | Vocabulary concepts most likely never reach AI prompts: concepts reference canonical keys (`material`, `supplier`), while the authorized-field filter is keyed by app object keys (`products`, `suppliers`), so every concept is dropped unless an app uses canonical keys for its objects and fields. Applies to all three callers. | `B/Services/BusinessVocabularyStore.cs:12-23`; `B/Services/PublishedApplicationAiService.cs:36-37`; `B/Endpoints/AI/AiDashboardProposalEndpoints.cs:83,92-93`; `B/Endpoints/AI/AiDesignerEndpoints.cs:66-69` | verified code; effect inferred |
| KI-69 | Medium | `DynamicQueryService` evaluates `gt`/`gte`/`lt`/`lte` only as decimals, so date filters never match (assistant, MCP, list screens, reports); sorting compares values as text, so numbers sort wrongly (list screens, reports). Dashboards use separate filter code that rejects such filters up front. | `B/Services/DynamicQueryService.cs:36,84-98` | verified code |
| KI-70 | Low | Vocabulary releases (system and tenant) are not written to the audit log; the single draft row is overwritten on every save, so earlier drafts are lost and `CreatedByUserId` is the last saver. | `B/Endpoints/BusinessVocabularyEndpoints.cs` | verified |
| KI-71 | High | Business users who sign in as Builders application users (`BuilderAppUser`) are locked out of most of the runtime. The gateway lets only `/auth`, `/auth/login` and `/auth/logout` through without a token, so `POST /builder/application-users/login` and `/builder/builder-workspace/{login,signup}` get 401 at the gateway. Builders' default policy accepts only Portal (`Bearer`) and `BuilderWorkspace` tokens, so the workflow inbox and decisions, purchase approvals, reports, dashboards and every other plain `RequireAuthorization()` endpoint reject app-user tokens; only published-runtime, record and query endpoints accept them. Blocks Q-AU-1. | `Api/UppaFederation.LoadBalancing/Middleware/GatewayTokenValidationMiddleware.cs:37-55`; `B/Bootstraping/ApplicationServiceExtensions.cs:278-279`; `B/Endpoints/Workflow/WorkflowRuntimeEndpoints.cs:19,47,55`; `B/Endpoints/PublishedApplicationEndpoints.cs` | verified code (runtime inferred) |
| KI-72 | Medium | `TenantAccessEndpointFilter` takes the tenant only from the query string or a request-body property, never from the route. Non-SystemAdmin calls to `/tenant-configurations/tenants/{tenantId}/…`, including IntegrationsApi's `/runtime` call, are refused unless `?tenantId=` is repeated. Reported fixed on branch `feature/logo-b2b-v2`. | `B/Services/TenantAccessEndpointFilter.cs:55-59,97-107` | verified code |
| KI-73 | Medium | Merge trap: branch `feature/logo-b2b-v2` removes `CanonicalModelCatalogProxy` and serves the static v1 catalog at `GET /api/v1/canonical-models` and in the mapping preview. A plain merge undoes master's published-catalog versioning. Merge master into the branch first and keep the proxy. | `git diff master feature/logo-b2b-v2 -- UppaFederation.IntegrationsApi/Program.cs` | verified |
| KI-74 | Medium | Rule-triggered `connector.execute` platform actions call the connector with no user (no HTTP context), so the `connector`/`execute` permission check most likely fails and the action errors. Workflow connector actions, by contrast, run as a synthetic SystemAdmin. | `B/Services/PlatformActionDispatcher.cs:88-94`; `B/Services/ConnectorExecutionService.cs:12-13,20-26,43` | verified code; failure inferred |
| KI-75 | Low | AI cannot be switched off: `AI:Provider: disabled` resolves to local Ollama, and a tenant policy `Disabled` is replaced by local Ollama for designer features (intentional per code comments). Matters for customers who require no AI. | `B/Services/TenantAiPolicyService.cs:40-77` | verified |
| KI-76 | Medium | Portal's DbContext has no global query filters; tenant (`CompanyId`) and soft-delete scoping depend on every query doing it by hand. | `Api/UppaFederation.Portal/DataDbContext/UppaPortalDbContext.cs` (no `HasQueryFilter`) | verified |
| KI-77 | Medium | Trap: Builders' tenant query filters and write guards switch off whenever there is no HTTP context (background workers, Hangfire, startup). Background code must scope by tenant explicitly. | `B/Data/BuilderDbContext.cs:12,475-493,528,601` | verified |
| KI-78 | Medium | Designer Studio serves a static `config/gateway.json` with `http://localhost:11000`, tracked in both repos; a production build points the UI at localhost unless the deployment replaces the file. Builders generates its config at runtime instead. | `Clients/ANTSoftDesignStudio/public/config/gateway.json`; `Api/UppaFederation.DesignerStudio/wwwroot/config/gateway.json`; `B/Program.cs:105` | verified |
| KI-79 | Low | AppHost: the Designer Studio dev UI never starts (it looks up `uppa-designer-studio-ui`; the service is `designer-studio-service`). Seq, a dev-mode Vault with a fixed root token and nginx-proxy-manager have no `ExcludeFromManifest`, so they are part of the publish manifest (MariaDB and Redmine are published on purpose). | `Api/UppaFederation.AppHost/Bootstraping/ApplicationServiceRegistrations.cs:80-129,289,316-325` | verified code |

## Reported by the 2026-12-10 documentation audit, not yet verified

An independent audit (`code/docs/documentation-audit-report.md`) reported these; they are not checked against code yet. Verify before turning any into a KI.

| Audit ref | Claim (short) | Area |
|---|---|---|
| E-03, E-04 | Password change: AntsoftBuilder drops `currentPassword` for Portal users and checks min length 8 (backend 12); Designer Studio omits `currentPassword` (min 6). Forgot-password calls a missing `SendForgetPasswordCode` and routes to a missing page. | Clients |
| E-11, G-06 | Both SPAs share `localStorage['accessToken']`; Designer Studio logout clears the Builder token; no refresh for app-user tokens. | Clients, auth |
| B-02 | Role update or delete bumps `SecurityVersion` only for group members; direct memberships keep valid tokens. | Authorization |
| E-12, C-07 | Vocabulary editor opens a blank draft when none exists (can wipe published concepts on publish); strict `TenantAdmin` on `DELETE /tenant/draft`. | Semantic Layer |
| C-03 | Embeddings are zero-padded from 1024 to 1536 dimensions; no HNSW index on Portal embedding tables. | AI |
| A-06 | BlobApi file URLs miss `/api/v1` and `/blob`; CORS policy names do not match the registered policy. | Files |
| A-10 | Designer Studio writes SQLite to `/app/Contents/Data`, but the volume is mounted at `/Contents/Data`. | Deployment |
| D-14 | Builders sets `FormOptions.MemoryBufferThreshold = int.MaxValue`; connector `PUT`/`DELETE` calls are retried three times. | Runtime |
| D-03 | Nine runtime methods in services built on `BuilderDbContext` read or write the `builders` schema copies of runtime tables, not `builders_runtime`. | Data |
| C-02, F-05 | Undocumented subsystems: Support Desk publishing resolutions into knowledge, Solution Documents RAG without app/role access control, outbox retry APIs, Portal embeddings/chats/add-on manifests, Vue/React source export, mock `/builder/assistant` and subscription pages. | Docs |

