---
title: Platform Overview
status: draft
owner: TBD
last_verified: 2026-12-08
code_snapshot:
  api: master 5aa9099 (2026-12-08)
  builder: master 63993c5 (2026-12-08)
  designstudio: master 2f113be (2026-12-06)
sources:
  - reference-architecture: v3.1 (code/docs/reference-architecture-v3.1.png)
  - inventory: ../_work/inventory/*.md (2026-12-08)
requirements: [PV-01, PV-02, PV-04, CM-01, SL-13, SL-14]
---

# Platform Overview

Uppa is a multi-tenant, low-code platform for building enterprise apps. Today almost all of it runs in **one service, Builders**: designers, metadata, publishing, the runtime of published apps, rules, workflows and AI. Around it sit a YARP gateway, a Portal service for login, tenants and subscriptions, a template designer (DesignerStudio), file storage, realtime push, a payment service and an integrations service. The [reference architecture v3.1](#reference-architecture-v31-mapped-to-code) is the **target**; this page shows how far the code is from it. A visual version for team discussion: [whiteboard](https://claude.ai/artifact/PezYeMPM2QN58A3ziuXzoC).

All facts describe the `master` branches listed in the front matter. Paths are relative to `code/`. Details and evidence: [`_work/inventory/`](../_work/inventory/).

## Repositories

| Repo (GitHub `sorte-dev/…`) | Local path | Tech | Contains |
|---|---|---|---|
| `ai-native-platform_api` | `Api/` | .NET 11, Aspire, EF Core, PostgreSQL | All backend services and libraries (`UppaFederation.slnx`, 28 projects); these docs |
| `ai-native-platform-builder` | `Clients/AntsoftBuilder/` | Angular | Builder Studio (designers) and the published-app runtime UI; builds into `Api/UppaFederation.Builders/wwwroot` |
| `ai-native-platform-designstudio` | `Clients/ANTSoftDesignStudio/` | Angular | Template designer UI; builds into `Api/UppaFederation.DesignerStudio/wwwroot` |
| (joins the project ~1 week after 2026-12-08) | `Clients/UppaPlatformPortal/` (called SortePlatformPortal so far) | — | Admin portal, including the business-knowledge admin screens. Started by AppHost as `uppa-admin-portal-ui` on port 4204 (`Api/UppaFederation.AppHost/Bootstraping/ApplicationServiceRegistrations.cs:282`); **not on disk yet** |

Naming: code uses `UppaFederation.*`; older names `Sorte` and `ANTSoft`/`antsoft` remain in cookies, headers, exchanges, issuers and folder names (see [glossary](../product/glossary.md)).

## Runtime topology

```mermaid
flowchart LR
  B[Browser] --> P[TLS proxy<br/>Caddy on dev server]
  P -- "/auth /portal /builder API<br/>/blob /payment /designer-studio* /realtime" --> G[Gateway<br/>LoadBalancing · YARP :11000]
  P -- "UI and published apps (dev)" --> BU
  G --> PO[Portal :11006]
  G --> BU[Builders :11002]
  G --> BL[BlobApi :11009]
  G --> DS[DesignerStudio :11005]
  G --> RT[Realtime :11008]
  G --> PA[PaymentGateway :11007]
  G --> IN[IntegrationsApi :9100]
  IN -- "fetch integration config<br/>+ decrypted credentials" --> BU
  IN --> ERP[(Logo / REST / SQL)]
  PO -- "company + subscription events" --> MQ[(RabbitMQ)]
  DS -- "template releases" --> MQ
  MQ --> BU
  MQ --> RT
  PO --> PG[(PostgreSQL + pgvector<br/>one server)]
  BU --> PG
  BL --> PG
  BU --> R[(Redis)]
  BU --> OL[(Ollama<br/>qwen3:8b · qwen3-embedding)]
```

Services come from `Api/UppaFederation.AppHost/api-services.json`, ports from each project's `Properties/launchSettings.json`; infra from `Api/UppaFederation.AppHost/Bootstraping/ApplicationServiceRegistrations.cs`.

| AppHost name | Project | Port | Role | Storage |
|---|---|---|---|---|
| `gateway` | LoadBalancing | 11000 | YARP edge: JWT/Basic check, routing, rewrite to `/api/v1/…` | — |
| `portal-service` | Portal | 11006 | Login and JWT issuing, companies (= tenants), users, roles, app catalog, plans, subscriptions | `UppaPlatformDb2027` |
| `portal-builder` | Builders | 11002 | Designers, metadata, publishing, published-app runtime, rules, workflows, AI, MCP, scheduler; serves the Builder SPA | `UppaPlatformBuilderDb2027` (schemas `builders`, `builders_runtime`, `hangfire`) |
| `blob-builder` | BlobApi | 11009 | App files and documents on the filesystem | `UppaPlatformBlobDb2027` (migrated, effectively unused) |
| `designer-studio-service` | DesignerStudio | 11005 | Global template designer and catalog; publishes releases to Builders | SQLite + package files |
| `realtime-service` | Realtime | 11008 | SignalR hub `/realtime/hub` for user-facing bus events | — |
| `payment-service` | PaymentGateway | 11007 | Stripe / Iyzico / PayPal API | in memory |
| `integrations-service` | IntegrationsApi | 9100 | Stateless connector invocation (Logo Unity REST, REST, read-only SQL) | — |

Infra: one PostgreSQL server (`pgvector/pgvector:pg18`, databases Portal, Builder, Blob), Redis, RabbitMQ, Ollama. Also in AppHost: Seq, a dev-mode Vault (unused), nginx-proxy-manager, and MariaDB + Redmine (published with the stack on purpose). Seq, Vault and the proxy are not excluded from the publish manifest (KI-79).

**In the solution but not running:** Identity.Api (next-generation identity with RLS), Rules and Workflows (modular engines), Notifications, Mediator, Integrations.Logo (a WeatherForecast template). See [Two generations](#two-generations-of-code). **On disk but not in the solution:** `UppaFederation.WebSite` (marketing site, still built and pushed as the 9th image by `Api/.github/workflows/deploy-images.yml`) `UppaFederation.KeyVault` (unreferenced), and `UppaFederation.PortalWeb`, whose source was removed in `ff0cbee` (only `bin/` and `obj/` remain).

### Request flow

1. The browser calls the proxy. On the dev server, UI pages and published apps go **directly to Builders** (`Api/DEV-DEPLOYMENT.md` §6), because the gateway requires authentication even for `GET /`.
2. API prefixes go to the gateway. It authenticates the JWT (cookie `sorte_access_token` or `Authorization`), or Basic.
3. The gateway rewrites the path (`/builder/x` → `/api/v1/x`) and forwards. Route table: `Api/UppaFederation.LoadBalancing/appsettings.json`.
4. The service validates the JWT again (same HMAC key) and enforces roles and tenant in its own code.

## Reference architecture v3.1 mapped to code

State: **exists** · **partial** · **early** (a first piece exists) · **missing** · **unwired** (code exists, not running).

| # | Layer (target) | Where it is today | State |
|---|---|---|---|
| 1 | Experience & Consumption — web portal, mobile, AI assistant, developer studio, external APIs | Builder Studio and published-app UI (`Clients/AntsoftBuilder`); published-app assistant (CopilotKit + AG-UI, `Api/UppaFederation.Builders/Endpoints/PublishedApplicationAiEndpoints.cs`); read-only MCP server `/api/v1/published-runtime/mcp`. Portal UI not on disk yet (joins in about a week). No mobile. | partial |
| 2 | Metadata Production & Governance — visual and AI designers, import/export, validation, approvals, publishing | Builder designers: page, form, entity, workflow, rule, dashboard, integration, email, jobs (no report or API designer). AI proposals with explicit accept. Validate + publish with patch version and snapshot (`Services/BuilderMetadataService.cs:828-946`). Approval state exists but publish does not require it. Source export ZIP; no app import. DesignerStudio has submit → review → publish for templates. | partial |
| 3 | Enterprise Metadata Repository | `BuilderDbContext`, schema `builders`: relational headers + JSONB payloads. Published snapshot (`BuilderApplicationVersion.SnapshotJson`) leaves out rules, reports, dashboards, connectors, permissions, relationships. | partial |
| 4 | Enterprise Metadata Runtime + AI Gateway | Runtime logic lives in Builders services; tenant runtime context from `Services/TenantRuntimeContextFactory.cs`. No separate orchestrator or transaction manager. AI: one choke point `Services/AiInferenceService.cs` (tenant/user policy, quotas, usage metering); no prompt manager, guardrail service or model router as components. | partial |
| 5 | Runtime Engines — forms, workflow, rules, reporting, dashboard, document, integration | Builders: `FormRuntimeService`, `WorkflowGraphInterpreter` + `TenantWorkflowRuntimeService`, `RulesRuntimeService`, report and dashboard aggregation in memory, `ConnectorExecutionService`. Documents in BlobApi (filesystem). Modular Rules/Workflows unwired. | partial |
| 6 | Enterprise Data Platform | All app records are JSONB rows in `builders_runtime.Records`; pgvector for knowledge chunks; Redis; filesystem documents. No search index, no data lake. | partial |
| 7 | Platform Core Services | Gateway (YARP); RabbitMQ (little traffic); OTel + Serilog; Hangfire scheduler; audit, feature flags, notifications (DB rows) in Builders; secrets via Aspire parameters and `Services/SecretResolver.cs`. Role-based authz only — Portal permission claims are not enforced. No policy engine, no general metering, licensing is CRUD only. | partial |
| 8 | Enterprise Knowledge Layer — canonical model, vocabulary, semantic layer, knowledge, rules library, vector index | Canonical catalog: the embedded seed has 2 entities (`material`, `supplier`) and SystemAdmins can publish new versions; system-wide and **not linked to app entities** (`Api/UppaFederation.Integrations.Contracts/canonical-models.v1.json`). Business Vocabulary wired, used only as AI prompt grounding (`Api/UppaFederation.BusinessVocabulary`). Knowledge documents + pgvector. No business rules library. | early |
| 9 | Connector Framework | IntegrationsApi: config-driven operations per tenant and app, transports Logo Unity, REST, read-only SQL. Field and value mappings stored but never applied. Definition/driver SDK only on branch `feature/logo-b2b-v2`. A second, separate HTTP connector system in Builders. | early |
| 10 | External Enterprise Systems | Logo (Unity REST and SQL); SAP, Canias, Netsis, Workcube fall back to generic REST. | early |
| — | Perimeter / edge | Gateway authenticates and routes, with API versioning (`Api/UppaFederation.LoadBalancing/Program.cs:12`). Rate limiting exists only inside Portal and Builders; no WAF. | partial |
| — | SaaS business & management | Portal: tenant onboarding (SystemAdmin), plans, subscriptions with manual payments; quotas enforced in Builders. PaymentGateway not connected. No marketplace. | partial |
| — | CI/CD | `Api/.github/workflows/builders-ci.yml` builds only (no tests); `deploy-images.yml` pushes 9 images on branch `deploy`. | partial |

## Cross-cutting concepts

### Tenancy

- A tenant is a Portal `Company` (`Api/UppaFederation.Models`); Builders mirrors it into `builders.Tenant` from RabbitMQ events (`Api/UppaFederation.Builders/Services/PortalCompanyTenantSyncHandler.cs`).
- The tenant id is authoritative only in JWT claims, under four names: `company_id`, `tenant_id`, `companyId`, `tenantId` (`Api/UppaFederation.Portal/Security/TokenService.cs:57-63`). Services read different subsets. Builders also takes `tenantId` in route, query or body and checks it against the claim (`Api/UppaFederation.Builders/Services/TenantAccessEndpointFilter.cs`); SystemAdmin may pick any tenant.
- **Shared database per service, no database per tenant, no row-level security in running code.**
  - Builders: EF global `TenantId` query filters and a write guard (`Api/UppaFederation.Builders/Data/BuilderDbContext.cs:461-499`; runtime `Data/TenantRuntimeDbContext.cs`).
  - Portal: soft-delete filters only; tenant checks are written per endpoint (`Api/UppaFederation.Portal/EndPoints/EntityEndpointBuilder.cs`).
  - RLS exists only in Identity.Api and Workflows SQL, which do not run.
- SystemAdmin bypasses tenant checks everywhere.

### Identity and authorization

- Portal issues HMAC-SHA256 JWTs (iss `uppa.portal`, aud `uppa`). Builders issues two more token kinds: `BuilderAppUser` for published-app end users and `BuilderWorkspace` for workspace users. **All share one signing key**; only issuer/audience differ, and their defaults drift between services (see [known issues](../status/known-issues.md)).
- Roles (Portal, `Services/RoleNames.cs`): SystemAdmin, Admin, Tenant Admin, Portal User, Portal Developer, Designer, Integrator, User. Permission claims are issued but not enforced in Portal.
- Inside apps, Builders has its own authorization: `BuilderPermission` (resource/action, optional object or record scope) + `BuilderPermissionGrant`, and field-level read/write roles (`Api/UppaFederation.Builders/Services/BuilderAuthorizationService.cs`, `Services/FormRuntimeService.cs:195-215`).
- Company, business unit, location and department are **not** permission dimensions today (relevant to SL-13).

### Metadata and app lifecycle

- An app is `BuilderApplication`; its data entities are `BuilderObject` + `BuilderField` + `BuilderRelationship`, **owned by one app** (unique per tenant + app + key). Templates copy definitions into each app; apps share no entity definitions (relevant to CM-01, PV-04).
- Screens use 28 page component types (`Api/UppaFederation.Builders/Metadata/page-components.v1.json`). Workflows and rules are JSON definitions; rules are versioned.
- Publishing validates, bumps the patch version and stores an immutable snapshot. Runtime validation still reads live field and rule rows, so a published app is only partly immutable.
- Templates come from two sources: built-in (`crm-starter`, `purchase-starter`, `Data/BuiltIn*Template.cs`) and DesignerStudio releases via RabbitMQ.
- No app package format, import/install or license model exists (PV-02 not met).

### Data storage

- Every app record is a JSONB document in `builders_runtime.Records`, keyed by object id; no dynamic tables (`Data/TenantRuntimeDbContext.cs`).
- Filtered queries, reports and dashboards load all records of an object and work in memory (`Services/DynamicQueryService.cs:34-40`) — a scalability limit.

### Messaging

- Exchange `antsoft.realtime.events`: Portal publishes company and subscription events; every subscriber queue receives every event. No running publisher marks events user-facing, so Realtime currently pushes nothing.
- Exchange `antsoft.template.catalog.events`: DesignerStudio → Builders template releases.
- No transactional outbox in running code.

### AI

- AI runs only in Builders, through `Services/AiInferenceService.cs`: local Ollama or any OpenAI-compatible endpoint, chosen by per-tenant or per-user policy, with quotas and usage metering.
- Designer AI returns proposals that a user must accept. The published-app assistant and MCP tools query data **server-side with the user's object, field and record permissions** — the model never gets raw data access (good base for SL-14).
- Gaps: no audit of which records or fields the AI read (SL-15), vocabulary rules and calculations are not executed (SL-09), vocabulary most likely never reaches prompts (KI-68), no AI path to ERP data. Target: [Semantic Layer design](../design/semantic-layer.md) — closed intent catalog over one semantic query service.

### Integrations

Covered in [design/canonical-model.md](../design/canonical-model.md): IntegrationsApi, tenant integration configuration, canonical catalog, mappings, and branch `feature/logo-b2b-v2`.

## Two generations of code

The solution holds a running generation and an unwired "modular v1" generation. Do not assume they talk to each other.

| Concern | Running (Builders and Portal) | Modular v1 (not running) |
|---|---|---|
| Identity | Portal HMAC JWT, role-based | `Identity.Api`: ES256, permission versioning, MFA, social login, RLS |
| Rules | JSON condition trees in Builders (`Services/RulesRuntimeService.cs`) | `UppaFederation.Rules`: expression AST with typed results |
| Workflows | Builders graph interpreter + polling workers | `UppaFederation.Workflows`: Hangfire process engine with RLS |
| Contracts | Builders-internal | `Designer.Contracts`, `Execution.Contracts` (only the latter is used, by IntegrationsApi) |

The modular projects would fail at startup today: they load embedded resources as `sortePlatform.*` while the assemblies are named `UppaFederation.*` (`Api/UppaFederation.Designer.Contracts/DesignerDefinitionValidator.cs:15`, `Api/UppaFederation.Workflows/WorkflowDatabase.cs:57`). Whether to revive, merge or delete them is an open decision (future ADR).

## Related

- [Deployment models: SaaS, on-premise, hybrid](deployment-models.md)
- [Known issues and traps](../status/known-issues.md)
- [Glossary](../product/glossary.md) · [Requirements](../requirements/README.md)
