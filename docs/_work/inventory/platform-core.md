# Inventory: platform core and hosting (Api/)

- Status: working note (input for design docs). Written 2026-12-08 by static code reading only (no build, no run).
- Paths are relative to `code/`. Tags: **[V]** verified in code/config, **[I]** inferred from code (not executed), **UNVERIFIED** not checked.
- Out of scope (covered by sibling notes `builder-runtime.md`, `integration-knowledge-ai.md`, `clients.md`): Builders, DesignerStudio, IntegrationsApi, Rules, Workflows, contracts. They are cited here only where platform core depends on them.

> **Correction 2026-12-10 (documentation audit, re-checked on master 9c9a34e):** AppHost no longer has Outline; it has MariaDB + Redmine (published on purpose) and three Postgres databases. Seq, Vault and nginx-proxy-manager have no `ExcludeFromManifest`. `compose.Name` is `"uppa"`, the admin UI runs as `uppa-admin-portal-ui` from `Clients/UppaPlatformPortal`, and the Designer Studio UI lookup uses the wrong key (KI-79). `PortalWeb` source is gone (only `bin/`/`obj/`); `KeyVault` is not in the solution. Lines below that say otherwise are outdated.

## Overview

| Project | Kind | In `.slnx` | AppHost resource (port) |
|---|---|---|---|
| UppaFederation.AppHost | Aspire host | yes | n/a |
| ServiceDefaults | library | yes | n/a |
| ApiDefaults | library | yes | n/a (used only by Identity.Api) |
| LoadBalancing | service (YARP) | yes | `gateway` (11000) |
| Portal | service | yes | `portal-service` (11006) |
| Identity.Api | service | yes | **not wired** |
| KeyVault | library | **no** (built only via Builders' ProjectReference) | n/a, never called |
| Logger | library | yes | n/a |
| Mediator | library | yes | n/a, never used |
| Messaging | library | yes | n/a |
| Realtime | service (SignalR) | yes | `realtime-service` (11008) |
| Shared / Models / GlobalEnums / EncryptEFCoreColumn | libraries | yes | n/a |
| Notifications | library | yes | n/a (used only by Workflows) |
| PaymentGateway | service | yes | `payment-service` (11007) |
| BlobApi | service | yes | `blob-builder` (11009) |

Evidence: `Api/UppaFederation.slnx` (28 projects, KeyVault absent), `Api/UppaFederation.AppHost/api-services.json`, ports from `Api/UppaFederation.AppHost/aspire-output/docker-compose.yaml` (`Kestrel__Endpoints__http__Url`). Other wired services: `portal-builder` (11002), `designer-studio-service` (11005), `integrations-service` (9100). [V]

---

## UppaFederation.AppHost
- Kind: Aspire AppHost (`Aspire.Hosting.*` 17.1.0-preview); no ProjectReferences. Services are loaded from a JSON manifest. [V] `Api/UppaFederation.AppHost/UppaFederation.AppHost.csproj`
- In .slnx: yes. `sorte_stack.yaml` is a solution item under folder `/Portainer-Stack/` (`Api/UppaFederation.slnx`).
- Purpose: defines the local and dev topology. Parameters (secrets), infra containers, .NET services from `api-services.json`, npm dev UIs, and Docker Compose publishing (`compose.Name = "sorte"`).
- Entry points: `AppHost.cs` calls `AddApplicationServices()` in `Bootstraping/ApplicationServiceRegistrations.cs`. That calls `ApiProjectManifestRegistration.Register()` in `Bootstraping/ApiProjectManifestRegistration.cs`.
- Manifest semantics (`ApiProjectManifestRegistration.cs:11-29,88-128`): per service `enabled` (default true), `healthPath` (default `/health`), `externalEndpoints` (default true), `openTelemetry` (default true), `watchtower`, `environment` with `$ref:<token>`, `references`, `connectionStrings`, `waitFor`, `volumes`. [V]
- Infra resources (`ApplicationServiceRegistrations.cs`) [V]:
  - Secret parameters (lines 10-20): `jwt-signing-key`, `portal-encryption-key`, `builder-encryption-key`, postgres and RabbitMQ credentials, and Outline keys.
  - `cache` Redis with RedisInsight and Commander (50-58). `messaging` RabbitMQ on 5672, management on 15672, container `UppaPlatform-rabbitmq` (60-69).
  - `postgres` on image `pgvector/pgvector:pg18` with pgAdmin. Databases `UppaPlatformDb2027`, `UppaPlatformBuilderDb2027`, `UppaPlatformBlobDb2027`, `UppaPlatformOutlineDb2027`, all on **one server** (160-172).
  - `ollama` on 11434, with models `ollama-chat` = `qwen3:8b` and `ollama-embeddings` = `qwen3-embedding:0.6b` (153-158).
  - Local-only (`ExcludeFromManifest`): nginx-proxy-manager on 8080/8181/8443 (83-95), Seq without auth (97-104), **HashiCorp Vault dev server with a fixed root token that no service references** (106-114), and Outline wiki `uppa-outline-knowledge` on 3000 (182-206).
  - Publish mode only: Gotify and Watchtower (116-151).
- Gateway wiring (269-292): overrides `ReverseProxy__Clusters__<c>__Destinations__<c>__Address` for portal, builder, blob, payment, designerstudio and realtime. **`integrationsservice` is not overridden.** [V] It relies on service discovery of `http://integrations-service/`. Whether that works inside compose is UNVERIFIED; the comment at 269-271 says bare names returned 502.
- npm executables (294-318): `builder-studio` on 4202 (`Clients/AntsoftBuilder`), `design-studio-ui` on 4203 (`Clients/ANTSoftDesignStudio`), `portal-ui` on 4204 (`Clients/SortePlatformPortal`). **That folder does not exist on disk**; `Clients/` holds only the two other folders. [V]
- api-services.json [V]:
  - The 8 services listed above. `realtime-service` and `payment-service` have `externalEndpoints: false`.
  - `portal-builder` and `integrations-service` get `Auth__BuilderUsers__Issuer/Audience = sorte.builder.users/sorte.builder.apps`. `portal-builder` also gets `Auth__BuilderWorkspace__* = sorte.builder.workspace` (lines 80-83, 177-178).
  - `blob-builder` and `gateway` get no BuilderUsers/BuilderWorkspace overrides.
  - `UppaFederation.Integrations.Logo` is **absent** from the manifest, not `"enabled": false` as `Api/AGENTS.md` claims.
- Other files: `aspire-output/docker-compose.yaml` and `.env.dev.example` are the generated dev-server compose. They are **stale**: they still contain a `web-site` service that `api-services.json` no longer defines. `aspire-manifest.json` and `manifest.json` are legacy manifests (UNVERIFIED usage). `resources/init-db/create-db.sql`, `resources/vault/setup.sh`, `resources/VaultResource.cs`: `AddVaultDevServer` is never called. [V for VaultResource]
- `sorte_stack.yaml`: legacy Portainer stack with **separate postgres containers per service**, `sorte.portal`/`sorte` issuer, `SortePlatform*Db2027`, images `gurelsoycaner/*`, a web-site on 9009, and no integrations-service. [V]
- Layers: CI/CD and deployment (cross-cutting); 7 configuration and secrets (parameters only).
- Notes / traps:
  - `appsettings.json` commits plaintext postgres, RabbitMQ and pgAdmin credentials and Figma API credentials (values not reproduced). [V]
  - Packages `Aspire.Hosting.Qdrant`, `CommunityToolkit.Aspire.Hosting.Stripe` and `...MailPit` are referenced but not used. MailPit is commented out at lines 24-27. [V]
  - Every service gets `WithHttpHealthCheck("/health")`, but ServiceDefaults maps `/health` only in Development (see below). PaymentGateway maps none. Effect on `WaitFor` under `aspire run` is [I]/UNVERIFIED.

## UppaFederation.ServiceDefaults
- Kind: library (standard Aspire template). In .slnx: yes. Referenced by every service except PaymentGateway, which references it but **never calls `AddServiceDefaults`** (`Api/UppaFederation.PaymentGateway/Program.cs`). [V]
- Purpose: OpenTelemetry logs, metrics and traces (ASP.NET Core, HttpClient, runtime), OTLP exporter when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, service discovery, and the standard resilience handler. [V] `Api/UppaFederation.ServiceDefaults/Extensions.cs:21-95`
- Exposes: `/health` and `/alive` **only when `IsDevelopment()`** (`Extensions.cs:106-123`). [V]
- Layers: 7 observability.

## UppaFederation.ApiDefaults
- Kind: library (`Microsoft.AspNetCore.App`, JwtBearer). In .slnx: yes.
- Usage: Identity.Api only. Connectors.Json and IntegrationsApi reference it; what they use is UNVERIFIED.
- Purpose: conventions for the "modular v1" services. [V] `Api/UppaFederation.ApiDefaults/ApiConventions.cs:14-58`, `ApiGuardrails.cs:22-100`, `BasicAuthentication.cs`
  - `IEndpointModule` and `MapEndpointModules`; `DataScopeMetadata("user"|"tenant"|"system"|"execution")`.
  - `AddSorteBearer`: a policy scheme "Sorte" (Bearer or integration Basic). It validates issuer `https://identity.sorte.local` and audience `sorte-platform`.
  - `IsSystemAdmin()` requires both claim `system_admin=true` and permission `apps.manage.all`.
  - `AddApiGuardrails`: per-tenant fixed-window and concurrency rate limits partitioned by `tenant_id|tenantId|company_id|companyId`, plus request timeouts.
  - `RequireServicePermission(permission, tenantRequired)` checks claim `permissions`.
  - `UseSystemOwnerScope` rewrites the `tenant_id` claim for the system owner.
  - Basic credentials are verified locally or remotely via `Identity:MetadataAddress`.
- Layers: 7 authorization (permission-claim RBAC), quota/rate limiting; perimeter authn.
- Notes: this pipeline (ES256) is incompatible with the active HMAC pipeline. No active service uses it. [V]

## UppaFederation.LoadBalancing (gateway)
- Kind: service (YARP 2.3, `Microsoft.Extensions.ServiceDiscovery.Yarp`). In .slnx: yes. AppHost: `gateway`, port 11000 (`GATEWAY_HOST_PORT`). [V]
- Depends on: Logger (referenced, not used: no `UseUppaFederationLogging`), ServiceDefaults, Shared.
- Entry point: `Api/UppaFederation.LoadBalancing/Program.cs`. `ApplicationServiceExtensions.cs` is **dead code**: never called, and it holds an `AllowAnyOrigin` CORS policy. [V]
- Routes (`Api/UppaFederation.LoadBalancing/appsettings.json`, `ReverseProxy`) [V]:

| Gateway path | Cluster → service | Transform | Downstream path |
|---|---|---|---|
| `/auth/{**}` | portalservice → portal-service | PathPrefix `/api/v1` | `/api/v1/auth/...` (matches Portal) |
| `/portal/{**}` | portalservice | PathPattern `/api/v1/{**}` | `/api/v1/...` |
| `/builder/{**}` (non-HTML) | builderservice → portal-builder (ActivityTimeout 16 min) | PathPattern | `/api/v1/...` |
| `/builder/{**}` with `Accept: text/html`, GET/HEAD (Order -1) | builderservice | none | SPA deep links |
| `/{**}` GET/HEAD/OPTIONS (Order 1000) | builderservice | none | Builder SPA and published apps |
| `/payment/{**}` | paymentservice | PathPattern | `/api/v1/...`. **PaymentGateway maps `/api/payments/*` and `/webhooks/*`, so this route cannot match** [V] |
| `/blob/{**}` | blobservice | PathPrefix `/api/v1` | `/api/v1/blob/...`. **BlobApi maps `/api/v1/applications/{id}/(documents\|files)`, so no match** [V config+code; runtime UNVERIFIED] |
| `/integrations/{**}` | integrationsservice | PathPattern | `/api/v1/...` |
| `/designer-studio/{**}` | designerstudioservice | PathPattern | `/api/v1/...` (DesignerStudio side UNVERIFIED) |
| `/designer-studio-app/{**}` GET/HEAD | designerstudioservice | none | Design Studio UI |
| `/realtime/{**}` | realtimeservice | none | `/realtime/hub` |

- Auth (`Program.cs:69-155`) [V]:
  - Default JwtBearer, HMAC: `Auth:Jwt:*` falling back to `JwtSettings:*` (AppHost: `uppa.portal`/`uppa`). Token taken from cookie `sorte_access_token`, or `?access_token` on `/realtime`.
  - `BuilderAppUser`: defaults `sorte.builder.users`/`sorte.builder.apps`.
  - `BuilderWorkspace`: defaults `sorte.builder.workspace` / **`antsoft.builder.workspace`**.
  - `GatewayBasic`: one static username and password from `GatewayBasicAuth`, **committed in appsettings.json**.
  - All JWT schemes share the same symmetric key. Only iss/aud tell them apart.
- `GatewayTokenValidationMiddleware` (`Middleware/GatewayTokenValidationMiddleware.cs:11-55`) [V]:
  - Every request must authenticate as Basic, Bearer, BuilderAppUser or BuilderWorkspace.
  - Exceptions: OPTIONS, `/health`, `/alive`, `/auth`, `/auth/login`, `/auth/logout`, and `POST /builder/integration-webhooks/{guid}`.
  - This includes the SPA catch-all, so anonymous published-app visitors are blocked at the gateway [I]. The dev Caddyfile therefore sends UI traffic directly to Builders on 11002 (`Api/DEV-DEPLOYMENT.md` §6).
- Header transform (`Program.cs:43-50`) [V]: it removes the client-supplied `X-Sorte-Published-Host` and sets it to `Request.Host.Host`.
- CORS (`Program.cs:29-36`): policy "SortePolicy". It allows loopback in Development, otherwise only `Cors:Origins`, with credentials. [V]
- Layers: perimeter/edge gateway (authn), 7 internal API gateway.
- Notes:
  - **Header rename drift.** Builders reads `X-Uppa-Published-Host` (`Api/UppaFederation.Builders/Program.cs:110`), not `X-Sorte-Published-Host`. The gateway's anti-spoofing never covers the header Builders trusts, and published-host resolution via the gateway gets no value. [V]
  - `BuilderWorkspace` audience default (`antsoft.builder.workspace`) differs from what AppHost tells Builders to issue (`sorte.builder.workspace`, `api-services.json:82-83`; issuer at `Api/UppaFederation.Builders/Services/BuilderWorkspaceAuthService.cs:126-127`). So workspace tokens fail at the gateway under AppHost. [V config; runtime UNVERIFIED]
  - No rate limiting or WAF at the gateway. LettuceEncrypt is referenced but commented out (`Program.cs:10`). [V]

## UppaFederation.Portal
- Kind: service (minimal APIs, EF Core with Npgsql and pgvector, Scalar, MCP packages). In .slnx: yes. AppHost: `portal-service`, connection string `portalDb` (database `UppaPlatformDb2027`), references cache, messaging and realtime-service. [V]
- Depends on: EncryptEFCoreColumn, GlobalEnums, Logger, Mediator (unused), Models, ServiceDefaults, Shared, Messaging.
  - Unused NuGet packages: SqlServer, Sqlite, MySql, VaultSharp, Otp.NET, GoogleAuthenticator, QRCoder, PdfPig, OllamaSharp. Multi-provider support exists via `DbType` in `Services/Custom/DatabaseService.cs`.
- Purpose: platform "master" API for login and JWT issuing, companies (= tenants), users, roles, permissions, groups, the application catalog (applications, modules, menus, claims, docs, embeddings, versioning, licences), subscription plans and tenant subscriptions, FX rates, and add-on manifests.
- Entry points: `Api/UppaFederation.Portal/Program.cs`, `ApplicationServiceExtensions.cs`. Key folders: `EndPoints/` (35 files), `Services/`, `Security/`, `DataDbContext/`, `Migrations/PortalDb/` (5 migrations), `MCPServer/`.
- Exposes (group `api/v{version}`, `Program.cs:39-81`) [V]:
  - `auth/login` (rate-limited "PortalAuth": 30 per 5 min per IP), `auth/me`, `auth/change-password`, `auth/refresh`, `auth/logout`. `auth/verify-otp` returns **410**. (`EndPoints/Auths/AuthEndpoints.cs`)
  - `/addons/manifests` (from config `Addons:Manifests`).
  - Generic CRUD via `EntityEndpointBuilder.MapCrud` for about 25 entities, e.g. `/users`, `/roles`, `/permissions`, `/groups`, `/application-*`, `/company-applications`, `/countries`, `/currency-types`, `/daily-exchange-rates`.
  - Custom endpoints: `/companies` (tenant-checked), `/portal-tenants` (SystemAdmin), `/tenant-subscriptions/*`, `/company-application-licences` (SystemAdmin), `/user-application-chats` (SystemAdmin).
  - `POST /logging/level`: SystemAdmin, header token only.
  - Scalar and OpenAPI, which require auth outside Development.
- Endpoint conventions: `Shared/EndPoints/EndPointExtensions.cs:21-74` maps any `IAppEndPoints` whose **type name or namespace contains "auth" or "public"** without `RequireAuthorization`. Everything else is in a group with `RequireAuthorization()`. A naming trap. [V]
- CSRF and policy filter (`Program.cs:42-67`): for cookie-only unsafe requests it requires `XSRF-TOKEN` cookie to equal the `X-XSRF-TOKEN` header. A `must_change_password=true` claim blocks everything except change-password, me and logout. [V]
- Background job: `TcmbExchangeRateBackgroundService` imports daily rates from tcmb.gov.tr (`Services/TcmbExchangeRate*.cs`). [V]
- MCP: `MCPServer/ApplicationMCPServer.cs`, stdio transport only if `Mcp:EnableStdioTransport` (`Program.cs:22-23`). [V]
- Data: `DataDbContext/UppaPortalDbContext.cs` [V]:
  - Entities from Models. Users, roles, permissions, groups and their join tables; Company and PortalTenant; SubscriptionPlan, TenantSubscription, TenantSubscriptionPayment; ProjectApplication and Application* (incl. pgvector `ApplicationEmbedding.AppVector`, `ApplicationModuleIssueEmbedding`); CompanyApplication, CompanyApplicationLicence, CompanyAppVersion, UserApplication, UserSession, UserDataGridProperty; Country, CurrencyType, DailyExchangeRate.
  - Query filters are **soft-delete only** (`RecordState == Active`, `DataDbContext/Configurations/*.cs`).
  - `SaveChangesAsync` stamps CreatedBy and UpdatedBy and converts deletes to `RecordState.Deleted`.
  - On startup: `MigrateAsync()` and then `MasterSeed`. (`Program.cs:127-138`)
- Tenancy and auth [V]:
  - Tenant = `Company`; `User.CompanyId` is the tenant id.
  - JWT HMAC-SHA256, 15 min by default (5-60 via `Auth:Jwt:AccessTokenMinutes`) (`Security/TokenService.cs:44-68`). Claims: `nameidentifier`, `name`, `auth_time`, role claims, `must_change_password`, `company_id`/`tenant_id`/`companyId`/`tenantId` (all = CompanyId), and `permission` claims.
  - Cookie `sorte_access_token`: HttpOnly, SameSite=Lax, host-only, plus a readable `XSRF-TOKEN` cookie (`AuthEndpoints.cs` `WriteSsoCookie`).
  - `OnTokenValidated` re-checks on every request that the user is active and not locked, the company is active (except SystemAdmin), and the password was not changed after `auth_time` (`ApplicationServiceExtensions.cs:105-145`).
  - Tenant isolation is **manual per endpoint**. `EntityEndpointBuilder.cs:6-30,83-127` adds `CompanyId == claim` for entities that have a `CompanyId` property. Entities without one are readable by any authenticated user, and writes are SystemAdmin-only. User, Role, Permission and similar are "privileged" and SystemAdmin-only.
  - No global tenant filter and no RLS in this database.
- Roles (`Services/RoleNames.cs:5-28`): SystemAdmin (alias `sysAdmin`), Admin, Tenant Admin (alias `TenantAdmin`), Portal User, Portal Developer, Designer, Integrator, User.
- Layers: 1 (portal backend); 7 (authn/RBAC); SaaS management (tenant admin, plan, subscription, licence); 3 (app, menu and security metadata catalog); 8 (docs and embeddings tables).
- Notes / traps:
  - Users with `TwoFactorEnabled` **cannot log in at all** (`AuthEndpoints.cs:33-34`). MFA is effectively unimplemented. [V]
  - `PermissionHandler`/`PermissionRequirement` are never registered or used. `permission` claims are emitted but **not enforced** anywhere in Portal. `Services/PermissionAuthorization.cs` is a copy in namespace `HotelSystem.Api.Security`. [V]
  - MasterSeed seeds only the permissions `Dashboard.View` and `Security.Manage` (`DataDbContext/MasterSeed.cs:12`). Roles that filter on `Tenant.Admin` or `Portal.View` get **zero** permissions (105-112). [V]
  - It also seeds the `sysadmin` account with a **hardcoded default password** and `ChangePasswordOnFirstLogin = false` (6, 114-132). [V]
  - `appsettings.json` commits `Auth:Jwt:Key` and a `vault` token section. That section is unused: no VaultSharp calls in Portal. [V]
  - Dead code: SignalR is registered but no hub is mapped, `ApiPerformanceMetricsMiddleware` is never added, and `Helpers/LicenseValidator.cs` (machine-UUID licence) has no callers. [V]
  - `PortalTenant` keeps `DatabaseName`, `ConnectionString` and `DatabaseType`, but `/portal-tenants` writes empty strings. This is a remnant of DB-per-tenant (`EndPoints/PortalTenantsEndPoints.cs:42`). [V]
  - Company and subscription events are published directly after `SaveChanges`, with no outbox (`Services/CompanyService.cs:341-348`). [V]

## UppaFederation.Identity.Api
- Kind: service (OpenIdConnect, JsonWebTokens, Npgsql EF). In .slnx: yes. **Not in `api-services.json`**, and it needs connection string `identitydb`, which no AppHost or compose file defines. [V]
- Depends on: EncryptEFCoreColumn, GlobalEnums, Logger, **Realtime** (a web project; nothing from it is used), ServiceDefaults, ApiDefaults, Messaging.
- Purpose: next-generation identity provider. Accounts (Enterprise, Individual, External, Mobile `AccountKind`), tenants, workspaces, RBAC with groups, MFA (TOTP, recovery codes), social login (Google and Apple OIDC; GitHub listed), integration credentials (Basic), audit events, ES256 signing keys protected by Data Protection. [V] `Accounts/*.cs`, `Security/*.cs`, `SocialAuthentication.cs:10-23`, `Persistence/IdentityRecords.cs`
- Exposes: `/api/v1/auth`, `/api/v1/auth/external`, `/api/v1/tenant`, `/api/v1/system/workspaces` (system admin), `/api/v1/approval-principals/me`. Rate limits "identity" (30/min) and "signup" (5/h). [V]
- Data: `Persistence/IdentityDbContext.cs`, schema `identity`, plus `messaging.outbox` and `messaging.inbox`. Hand-written SQL migrations `Persistence/001..012_*.sql` (embedded resources). [V]
- Tenancy and auth [V]:
  - `BeginTenantAsync` sets `set_config('app.tenant_id', …, true)` inside a transaction. EF query filters require `TenantId == context TenantId` (`IdentityDbContext.cs:104-117`).
  - PostgreSQL **RLS ENABLE + FORCE** with `tenant_isolation` policies on tenants, workspaces, members and audit (`Persistence/001_initial.sql:42-61`). Runtime role `sorte_identity_runtime NOBYPASSRLS`.
  - Tokens: ES256, issuer `https://identity.sorte.local`, audience `sorte-platform`, 10-minute lifetime. Claims `sub`, `role`, `permissions`, `permission_version`, `tenant_id`, `system_admin`, `tenant_admin`, `account_kind`, `amr`, `sid` (`Security/TokenIssuer.cs:6-7,47-66`). `OnTokenValidated` checks `permission_version`.
- Layers: 7 authz (RBAC plus permission versioning), audit; SaaS tenant admin; perimeter authn (OIDC).
- Notes: **`IdentityDatabaseMigrator` has no callers.** It also looks up resources as `sortePlatform.Identity.Core.Persistence.*`, while the default embedded name would be `UppaFederation.Identity.Api.Persistence.*` [I]. So the RLS schema is never applied by code. This is the only RLS implementation in the repo, and it is not running. [V]

## UppaFederation.KeyVault
- Kind: library, net10.0 (VaultSharp, VaultSharp.Extensions.Configuration). **Not in .slnx**, but `Api/UppaFederation.Builders/UppaFederation.Builders.csproj` references it. [V]
- Purpose: HashiCorp Vault integration: KV secrets, leases, PKI certificates, a hosted lease renewer, and `UseTpsKeyVault()` for host or web-host configuration (`Api/UppaFederation.KeyVault/Extensions.cs:26,47`, `Internals/*.cs`).
- Notes: `UseTpsKeyVault` is **never called** anywhere. [V] Builders has its own HTTP Vault client `Api/UppaFederation.Builders/Services/SecretResolver.cs:43-76`, using `Vault:Address`, `Vault:References` and `Vault:TenantReferences` (default path `tenants/{tenantKey}/{reference}`). Layers: 7 secrets.

## UppaFederation.Logger
- Kind: library (Serilog with Console, File, Seq, ELK Logstash, MSSQL and Email sinks; Kafka, Mongo and Loki commented out). In .slnx: yes. [V]
- Purpose: `UseUppaFederationLogging()` configures Serilog from the `logger` and `app` sections. `MapLogLevelHandler()` exposes `POST /logging/level?level=` to switch the level at runtime. (`Api/UppaFederation.Logger/Extensions.cs:23-52,110-200`)
- Used by: Portal, Realtime, BlobApi, Builders, DesignerStudio, Identity.Api. Not used by the gateway or PaymentGateway. [V]
- Notes:
  - `LoggingCorrelationMiddleware` and `AddCorrelationContextLogging` are never used. [V]
  - `UseSerilog` without `writeToProviders` likely bypasses the OTel logging provider that ServiceDefaults adds [I/UNVERIFIED].
  - BlobApi and Builders map `/logging/level` **without authorization** (`Api/UppaFederation.BlobApi/Program.cs:79`, `Api/UppaFederation.Builders/Program.cs:283`). [V for BlobApi]
- Layers: 7 observability.

## UppaFederation.Mediator
- Kind: library, net10.0 (`IMediator`, `INotification`, `INotificationHandler`, `AddMediator`). In .slnx: yes. Referenced by Portal, BlobApi and PaymentGateway, but **no code uses it** (grep for namespace or `AddMediator` outside the project finds nothing). [V] Dead.

## UppaFederation.Messaging
- Kind: library (`Aspire.RabbitMQ.Client` 17.1-preview, Npgsql EF). In .slnx: yes. Depends on Shared.
- Purpose: tenant-scoped event bus over RabbitMQ, plus an optional transactional outbox and inbox. [V] Files under `Api/UppaFederation.Messaging/`:
  - Exchange **`antsoft.realtime.events`** (topic, durable). Routing key `tenant.{tenantId:N}.{eventname}` (`RabbitMqRealtimeEventBus.cs:12,29`).
  - Each subscriber gets queue `antsoft.realtime.{subscriber}` bound to `tenant.#` (**every subscriber receives every event**), plus `….quarantine`. Prefetch 16. Messages over 64 KiB or invalid are quarantined (`:48-86`).
  - Envelope `RealtimeEvent` {SchemaVersion=1, EventId v7, TenantId (required), EventName, Message, UserId, UserFacing, OccurredAtUtc, Data} (`RealtimeEvent.cs`).
  - Exchange **`antsoft.template.catalog.events`**, route `template.release.published`, queue `antsoft.template.catalog.builders` (`RabbitMqTemplateCatalogEventBus.cs:14-41`).
  - `AddPlatformMessaging(subscriber, startRealtimeInbox)` uses connection name `messaging` and becomes a no-op without that connection string (`MessagingRegistration.cs:11-52`).
  - `AddPlatformOutbox<TContext>`: tables `messaging.outbox` and `messaging.inbox`, a `FOR UPDATE SKIP LOCKED` dispatcher, and `MessagingDatabase.EnsureOutboxAsync` with grants (`Outbox.cs:30-87`, `Inbox.cs`).
- Publishers and consumers: see Findings Q4. Layers: 7 event bus and queue.

## UppaFederation.Realtime
- Kind: service (SignalR). In .slnx: yes. AppHost: `realtime-service` (internal, port 11008). Depends on Logger, ServiceDefaults, Shared, Messaging. [V]
- Purpose: pushes user-facing bus events to browsers.
  - Hub `/realtime/hub` with `[Authorize]`. On connect it joins `tenant:{tid:N}` and `tenant:{tid:N}:user:{uid}` from the `tenantId`/`companyId`/`company_id` claim (`Api/UppaFederation.Realtime/Hubs/RealtimeHub.cs:7-37`).
  - `RealtimeEventForwarder` subscribes as `signalr-gateway`. It forwards only `UserFacing` events, to the user group or tenant group, as client method `RealtimeEvent` (`Services/RealtimeEventForwarder.cs:55-69`).
- Auth: HMAC JWT only, defaults `sorte.portal`/`sorte`, which AppHost overrides to `uppa.portal`/`uppa`. Cookie `sorte_access_token` or `?access_token` (`Program.cs:22-48`). BuilderAppUser tokens are not accepted. [V]
- Notes:
  - Maps `/health` explicitly (`Program.cs:64`) and also via `MapDefaultEndpoints` in Development. A duplicate route is possible (UNVERIFIED).
  - No active publisher sets `UserFacing = true` (Findings Q4). So the hub currently delivers nothing from the running stack [I].
- Layers: 7 notification (push); 1.

## UppaFederation.Shared
- Kind: library. In .slnx: yes. Depends on EncryptEFCoreColumn, GlobalEnums, ServiceDefaults.
  - NuGet: EF Core, AutoHistory, Polly. Also **`Aspire.Hosting.PostgreSQL`/`RabbitMQ` 9.1.0**, which are hosting packages in a runtime library and lag the 17.x versions. [V]
- Purpose: cross-service helpers. [V] `Api/UppaFederation.Shared/`
  - `SsoTokenCookie.Name = "sorte_access_token"`.
  - `RabbitMQTopics` (company, tenant-subscription, and many unused e-commerce topics).
  - `CorsPolicyExtensions` (policy `uppaPolicy`).
  - `RateLimitExtensions` (live version plus a large commented copy).
  - `EndPoints/EndPointExtensions.cs` (auto-mapping with the "auth"/"public" exclusion).
  - `Services/ISecurityService.cs`: PBKDF2-SHA256 with 600k iterations, plus a legacy HMAC-SHA512 verify path.
  - `Contracts/BuilderScheduledJobMessages.cs` (used by Builders' scheduler).
  - `TemplateCatalog/*`, `Helpers/JwtSettings.cs`, `Helpers/AppLiceseService.cs` (reads `/sys/class/dmi/id/product_uuid`), `UrlShortenerService` (IDistributedCache).
- Layers: cross-cutting; 7 config, CORS and rate limiting.

## UppaFederation.Models
- Kind: library (EF Core, Npgsql, pgvector, VectorData abstractions). In .slnx: yes. Used by Portal and Builders. [V]
- Purpose: Portal master-DB entity classes (list under Portal Data).
  - `BaseEntity` {Id (v7), CreatedAt, UpdatedAt, CreatedBy, UpdatedBy, RecordState, `Tenant` string defaulting to "Internet" (legacy, usage UNVERIFIED)} (`Api/UppaFederation.Models/Base/BaseEntity.cs`).
  - Only `User`, `CompanyApplication`, `CompanyApplicationLicence`, `ApplicationIntegratorKey` and `ApplicationModuleIssue` have `CompanyId`. [V]
  - `[EncryptColumn]` on `User.Username`, `Email`, `DisplayName`, `TelePhone`; `Company` contact phone and email; and licence keys. [V]
- Layers: 6 (business DB model), 3 (security metadata).

## UppaFederation.GlobalEnums
- Kind: library, no dependencies. In .slnx: yes. About 30 enums such as `RecordState {Active=1, Passive, Deleted, Cancelled, Pending}`, `DatabaseType`, `TenantDatabaseType`, `LicenseTypeEnum` and `TwoFactorType`. Many are CRM leftovers (Opportunity, Pipeline, Ticket*), usage UNVERIFIED. [V]

## UppaFederation.EncryptEFCoreColumn
- Kind: library. In .slnx: yes. Provides `[EncryptColumn]` and `modelBuilder.UseEncryption(provider)` as a string value converter. [V] `Api/UppaFederation.EncryptEFCoreColumn/*.cs`
- **Security trap:** AES-CBC with an **all-zero IV** and no MAC (`GenerateEncryptionProvider.cs:23-29`). Encryption is deterministic, so equal plaintexts give equal ciphertexts. That is what lets the `Username == x || Email == x` login query work. Key: 16, 24 or 32 UTF-8 bytes; separate keys for Portal and Builders. [V]
- Layers: 7 secrets/data protection; 6.

## UppaFederation.Notifications
- Kind: library (`Email.cs`: `IEmailSender`, `EmailRenderer` for `EmailRequestV1`, `SmtpEmailSender` on `System.Net.Mail`, configured from `Notifications:Smtp:*`). Depends on Designer.Contracts. [V]
- Used only by Workflows (modular v1, not running). Builders has its own per-tenant SMTP (`Api/UppaFederation.Builders/Data/Entities/TenantSmtpConfiguration.cs`, usage UNVERIFIED). Layers: 7 notification.

## UppaFederation.PaymentGateway
- Kind: service (Stripe.net, Scalar). In .slnx: yes. AppHost: `payment-service` (internal, port 11007), references messaging, which it does not use. [V]
- Purpose: a provider-agnostic payment API. Stripe, Iyzico and PayPal providers, with routing: TRY goes to Iyzico, Wallet to PayPal, Stripe is the default, and PayPal is the fallback. Per-tenant provider credentials come from config `Payments:Tenants` (sample tenant `acme`). (`Program.cs:33-42`, `Interfaces/TenantConfig.cs`, `Providers/*`)
- Exposes: `/api/payments` (`GET /methods`, `POST /`, `GET /{id}`, `POST /{id}/confirm`, `POST /{id}/refunds`) and `POST /webhooks/{provider}/{tenantKey}` (`Endpoints.cs:20-87`). [V]
- Data: **in-memory** repository and idempotency store (`Interfaces/PaymentPlatformBuilder.cs:52`, `Interfaces/InMemory.cs`). Payments are lost on restart. [V]
- Tenancy and auth: tenant comes from the **client-supplied `X-Tenant-Id` header** (`Endpoints.cs:14`). There is **no authentication** in the service, and no ServiceDefaults, Logger or health endpoint. [V]
- Layers: SaaS billing/payment.
- Notes:
  - It is unreachable through the gateway because of the path mismatch (gateway table). [V]
  - No caller in the code base: Portal records `TenantSubscriptionPayment` manually and never calls this service. [V]

## UppaFederation.BlobApi
- Kind: service (EF Core Npgsql). In .slnx: yes. AppHost: `blob-builder` (port 11009), DB `UppaPlatformBlobDb2027` (connection `blobDb`). **No volume is configured**, so files sit in the container content root (`api-services.json:113-143`). [V]
- Depends on: GlobalEnums, Logger, Mediator (unused), ServiceDefaults, Shared, Messaging (subscriber `blob-api`, no handlers).
- Exposes (`Api/UppaFederation.BlobApi/BlobApi.cs:8-90`) [V]:
  - `/api/v1/applications/{appId}/documents?tenantId=` (POST requires role SystemAdmin, TenantAdmin or Developer; GET).
  - `/api/v1/applications/{appId}/files?tenantId=` (policy: Bearer or BuilderAppUser).
  - Also OpenAPI and Scalar, which are anonymous, and `POST /logging/level`, also anonymous.
- Data: `DataDbContext/BlobDbContext.cs:128-141` defines 14 DMS entities (Document, Version, Approval, Workflow…) with no TenantId. The endpoints use **only the filesystem**, `{root}/{tenantId:N}/{appId:N}/…` (`Services/ApplicationFileService.cs:27`, `ApplicationDocumentService.cs:19`). The DB is effectively unused, but it is migrated at startup with retries (`Program.cs:81-107`). [V]
- Tenancy and auth [V]:
  - The tenant comes from a query parameter and is checked against `tenant_id`/`tenantId`/`company_id`/`companyId` claims, or bypassed for SystemAdmin.
  - App files additionally require `builder_user=true` and `builder_application_id == appId` (`BlobApi.cs:73-90`).
  - `BuilderAppUser` defaults to `uppa.builder.users`/`uppa.builder.apps` (`ApplicationServiceExtensions.cs:44-46`), and AppHost gives no override. Builders issues `sorte.builder.*` (`Api/UppaFederation.Builders/Services/BuilderApplicationUserService.cs:48-49` plus `api-services.json:80-81`), so app-user tokens are rejected [V config; runtime UNVERIFIED].
- Layers: 6 document store; 5 document engine (unused entities).
- Notes:
  - `RequireRole("TenantAdmin","Developer")` does not match the seeded role names `Tenant Admin` and `Portal Developer`, so in practice only SystemAdmin can upload documents [I].
  - `UseCors("UppaPlatformPolicy")` names a policy that is never defined. [V]

## Folders on disk but not in `.slnx` (one line each)
- `Api/UppaFederation.PortalWeb/`: static SPA host (wwwroot plus `AllowAnyOrigin` "SortePolicy"). Not built by CI. [V]
- `Api/UppaFederation.WebSite/`: static marketing site, with `DataDbContext/PortalSiteDbContext.cs`. **Still built and pushed** by `deploy-images.yml` (`sorte-web-site`) and present in `aspire-output` compose and `sorte_stack.yaml`. [V]
- `Api/UppaFederation.IntegrationsApi.Tests/`: only `bin/` and `obj/`, **no source files**. [V]
- `Api/PublishedAppTemplate/src/app/`: Angular layout and view templates (no .NET project).
- `Api/Visual Studio 18/Visualizers/`: IDE artifact.
- No `ANTSoftFederation.*` folders exist under `Api/` any more. The leftovers are `Api/UppaFederation.Portal/SorteFederation.Portal.csproj.aspire-backup` and `Api/UppaFederation.Integrations.Logo/SorteFederation.Integrations.Logo.http`. [V]

## CI/CD and deployment
- `Api/.github/workflows/builders-ci.yml` (name "CI"): push (except `deploy`) and PR. It runs `dotnet restore/build UppaFederation.slnx` on .NET 11 and generates the idempotent Builders EF migration SQL. **No `dotnet test`**, and there is no `api-ci.yml`, although `Api/AGENTS.md` mentions one. [V]
- `Api/.github/workflows/deploy-images.yml`: on push to `deploy` it builds 9 images with `Api/Dockerfile.project`: gateway, builder, designer-studio, portal, blob, payment, realtime, integrations, and web-site.
  - Builder and DesignerStudio Angular UIs are built from the client repos into `wwwroot`.
  - Images are pushed to private Docker Hub `sortedev/sorte:<service>-dev`. Images must stay private because appsettings contain keys (comment at lines 10-11). [V]
- Dev server (`Api/DEV-DEPLOYMENT.md`): runs `aspire-output/docker-compose.yaml` as stack `sorte`. Watchtower pulls new images and notifies via Gotify. [V]
  - Caddy in front (§6) splits traffic: `/auth`, `/portal`, `/payment`, `/blob`, `/designer-studio*`, `/realtime` and non-HTML `/builder` go to the gateway on 11000. Everything else, including the Builder UI, goes **directly to Builders on 11002**.
  - `/integrations/*` is not in the gateway list. [V]
- `Api/compose.yaml` plus `Api/DEPLOYMENT.md`: a hand-written self-managed stack with **3 postgres containers**, `SortePlatform*Db2027`, issuer `sorte.portal`/`sorte`, images `gurelsoycaner/*`, and no integrations-service. `DEPLOYMENT.md` mentions GHCR. These are divergent from the AppHost and should be treated as legacy. [V]
- Four deployment descriptors disagree on DB layout, issuer names and images: AppHost (aspire-output), `compose.yaml`, `sorte_stack.yaml` and `deploy-images.yml`. [V]

---

## Findings for design docs

### Q1. Runtime topology [V unless noted]
- Running .NET services (AppHost `api-services.json`): gateway on 11000 (the only intended edge), portal-service 11006, portal-builder 11002, blob-builder 11009, designer-studio-service 11005, payment-service 11007, realtime-service 11008, integrations-service 9100.
- Infra: one Postgres server (pgvector pg18) with databases Portal, Builder, Blob and Outline; Redis `cache`; RabbitMQ `messaging`; Ollama (qwen3:8b chat and qwen3-embedding:0.6b).
- Dev-only infra: Seq, Vault (unused), nginx-proxy-manager, Outline wiki. Dev UIs: npm on 4202-4204.
- Not running: Identity.Api, Workflows/Rules/Notifications (libraries), Integrations.Logo, WebSite, PortalWeb.
- Browser request flow:
  1. Browser to the TLS proxy (Caddy on the dev server).
  2. The API prefix goes to the YARP gateway, which authenticates the JWT from the `sorte_access_token` cookie or Authorization header (or Basic).
  3. The gateway strips and sets `X-Sorte-Published-Host`, then routes by prefix with a rewrite to `/api/v1/...`.
  4. The service re-validates the JWT (same HMAC key) and enforces roles and tenant in its own code.
  5. UI and static GETs bypass the gateway in dev and go straight to Builders (`Api/DEV-DEPLOYMENT.md` §6). Through the gateway they would require auth (`GatewayTokenValidationMiddleware.cs:37-55`).
  6. SignalR: `/realtime/hub` via the gateway, with `access_token` in the query or the cookie.
- Broken or unverified routes: `/payment/*` and `/blob/*` do not match their service routes (gateway table). The `integrationsservice` destination is not overridden by AppHost (UNVERIFIED in compose).

### Q2. Tenant model
- Tenant id = Portal `Company.Id`. It is mirrored as `PortalTenant.Id` (`Api/UppaFederation.Portal/EndPoints/PortalTenantsEndPoints.cs:41-47`) and into Builders' tenant directory via the bus (`Api/UppaFederation.Builders/Services/PortalCompanyTenantSyncHandler.cs`). [V]
- Resolution comes from JWT claims only, under four synonyms: `company_id`, `tenant_id`, `companyId`, `tenantId` (`Api/UppaFederation.Portal/Security/TokenService.cs:57-63`). Consumers read different subsets:
  - Portal generic CRUD reads all four.
  - Realtime reads `tenantId`, `companyId`, `company_id`.
  - BlobApi file access reads `tenant_id` only.
  - PaymentGateway reads the header `X-Tenant-Id`, a spoofable gap.
  - [V]
- DB-per-tenant vs shared DB: **shared database per service** with no per-tenant databases (one Postgres server). Portal is a single master DB with manual `CompanyId` checks. Builders uses one shared DB with EF `TenantId` query filters (`Api/UppaFederation.Builders/Data/TenantRuntimeDbContext.cs`, 12 `HasQueryFilter`; `Services/TenantRuntimeContextFactory.cs`; details in `builder-runtime.md`). The DB-per-tenant remnants are the unused `PortalTenant.ConnectionString` and `DatabaseName`, and `sorte_stack.yaml`/`compose.yaml` with per-service DB containers. [V]
- Query filters vs RLS:
  - Portal: soft-delete filters only, tenant checks in endpoint code.
  - Builders: EF tenant filters.
  - RLS exists only in Identity.Api SQL (`001_initial.sql:42-61`). It is not deployed and its migrator is never called.
  - [V]
- SystemAdmin bypasses tenant checks everywhere (`RoleNames.IsSuperAdmin`; BlobApi `CanAccessTenant`). [V]

### Q3. Identity and auth
- Active pipeline [V]:
  - Portal issues HMAC-SHA256 JWTs: iss `uppa.portal`, aud `uppa` (AppHost env). Code defaults drift: `uppa.portal`/`uppa.portal` in Portal, `sorte.portal`/`sorte` in Realtime, `uppa.Portal`/`uppa-portal` in Portal appsettings.
  - Builders issues `BuilderAppUser` tokens (`sorte.builder.users`/`sorte.builder.apps`) and `BuilderWorkspace` tokens (`sorte.builder.workspace`).
  - All of them use the **same `jwt-signing-key`**.
  - SSO is the host-only cookie `sorte_access_token` (HttpOnly, Lax) plus double-submit CSRF (`XSRF-TOKEN` / `X-XSRF-TOKEN`).
  - No OIDC or refresh tokens in the active stack. `/auth/refresh` re-issues a token while the current one is valid.
- Gateway edge schemes: Bearer, BuilderAppUser, BuilderWorkspace (audience default mismatch), and a static Basic user. [V]
- Roles and permissions model: Portal RBAC with global roles (SystemAdmin, Admin, Tenant Admin, Portal User, Portal Developer, Designer, Integrator, User). `Permission` rows belong to an `ApplicationModule`. Roles, groups and users connect through join tables. Permission claims are emitted but **never enforced**; authorization is effectively role-only (SystemAdmin vs others) plus tenant checks. No ABAC or policy engine. [V]
- Target pipeline (not running): Identity.Api plus ApiDefaults. ES256 tokens (iss `https://identity.sorte.local`, aud `sorte-platform`), `permissions` and `permission_version` claims, MFA, Google and Apple OIDC, integration Basic credentials. [V]
- User types: platform SystemAdmin (CompanyId may be null); tenant users (`User.CompanyId`); Builder app users and workspace principals (Builders); and in Identity.Api, `AccountKind` Enterprise, Individual, External, Mobile and System. [V]

### Q4. Messaging and eventing [V]
- Exchange `antsoft.realtime.events` (topic, key `tenant.{tid:N}.{event}`). Each subscriber queue is bound to `tenant.#`, so it is a fan-out of all events.
  - Publishers (active): Portal company created/updated/deleted (`Services/CompanyService.cs:204,322,337,341-348`), the default company at seed (`DataDbContext/MasterSeed.cs:24`), and `tenant_subscription_changed` (`EndPoints/TenantSubscriptionsEndpoints.cs:109`). All are published with `UserFacing = false`.
  - No `IRealtimeEventBus` use in Builders, BlobApi, DesignerStudio, PaymentGateway or IntegrationsApi (grep).
  - Consumers:
    - `builders-api`: `PortalCompanyTenantSyncHandler` syncs the tenant directory and subscription limits.
    - `signalr-gateway` (Realtime) forwards user-facing events only, so effectively none today.
    - `portal-api` and `blob-api` subscribe but have **no handlers**; messages are acked and dropped.
    - `identity-api` is not running.
- Exchange `antsoft.template.catalog.events`, route `template.release.published`. DesignerStudio publishes (`Api/UppaFederation.DesignerStudio/Endpoints/TemplatePackageEndpoints.cs`, `Services/PublishedTemplateCatalogReplayService.cs`). Builders consumes via queue `antsoft.template.catalog.builders` (`Api/UppaFederation.Builders/Services/DesignerStudioTemplateReleaseSubscriber.cs`).
- Outbox and inbox (`messaging.outbox` and `messaging.inbox`): used only by Identity.Api and Workflows (not running). Active publishers publish directly, with no transactional guarantee.

### Q5. Platform core services: what exists
| Capability | Status / location |
|---|---|
| Observability | OTel via ServiceDefaults (not in PaymentGateway); Serilog via Logger; Seq local-only; Aspire dashboard in compose. [V] |
| Secrets | Aspire parameters and `.env`. KeyVault library unused. Vault container local-only and unreferenced. Builders `SecretResolver` (own Vault HTTP client). **Plaintext secrets committed** in AppHost, LoadBalancing and Portal appsettings. [V] |
| Configuration | appsettings plus env from `api-services.json`. No central config service. [V] |
| Audit logging | Portal: CreatedBy/UpdatedBy stamps only. Identity.Api `AuditEvent` (not running). Builders `BuilderAuditEvent` (`Api/UppaFederation.Builders/Data/Entities/BuilderAuditEvent.cs`, details UNVERIFIED here). [V] |
| Scheduler / jobs | Portal `TcmbExchangeRateBackgroundService`. Hangfire in Builders (`/hangfire`) and Workflows. `Shared/Contracts/BuilderScheduledJobMessages.cs`. [V] |
| Feature flags | Only Builders `BuilderFeatureFlag` (`Api/UppaFederation.Builders/Data/Entities/BuilderFeatureFlag.cs`). No Microsoft.FeatureManagement. [V] |
| Metering | No usage metering in platform core. Per-tenant rate and concurrency limits only in ApiDefaults (Identity.Api). Portal `ApiPerformanceMetrics` is dead. [V] |
| Licensing | `CompanyApplicationLicence` CRUD (SystemAdmin). Machine-UUID `LicenseValidator` with no callers. `DEPLOYMENT.md` says there is no self-hosted licence activation. [V] |
| Notification | Realtime SignalR hub; Notifications email library (Workflows only); Gotify for ops. [V] |
| Rate limiting | Portal login (30 per 5 min per IP); Identity.Api. None at the gateway. [V] |

### Q6. SaaS management [V]
- Tenant onboarding: SystemAdmin `POST /api/v1/portal-tenants` creates a `Company` and a `PortalTenant` (same Id) in one transaction. The Company events sync the tenant to Builders. No self-signup in the active stack; Identity.Api has a "signup" rate limit but is not running.
- Plans and quotas: `SubscriptionPlan` {MaxApplications, MaxUsers, DurationMonths, Price, Currency, IsAvailable}. `TenantSubscription` snapshots plan terms. Assigning a plan cancels the previous active subscription and publishes `tenant_subscription_changed` (`TenantSubscriptionsEndpoints.cs:88-126`).
- Enforcement happens in Builders (`Api/UppaFederation.Builders/Services/TenantSubscriptionQuota.cs`, with a free hosted-app limit when no paid plan exists).
- Billing and payment: `TenantSubscriptionPayment` is recorded manually (`POST /tenant-subscriptions/{id}/payments`). PaymentGateway is standalone, in-memory, unauthenticated, and unreachable via the gateway. No invoicing, dunning or marketplace.

### Q7. Multi-tenant enforcement an AI query path must reuse
1. Take the tenant only from a validated JWT (`company_id`/`tenant_id`), never from the body, query or header. BlobApi (query) and PaymentGateway (header) are counter-examples; the Identity.Api comment "Never populated from request bodies…" is the right rule (`IdentityDbContext.cs`). [V]
2. Re-run the Portal `OnTokenValidated` checks (user active, tenant active, password not changed) or call through Portal. A bare signature check is not enough (`Api/UppaFederation.Portal/ApplicationServiceExtensions.cs:105-145`). [V]
3. Portal data has **no DB-level tenant filter**. Any new Portal query must replicate `EntityEndpointBuilder.Query` (`CompanyId == tenant`) and the privileged-entity rule. Entities without `CompanyId` are global. [V]
4. For Builders data, use `TenantRuntimeContextFactory` / `TenantRuntimeDbContext`, which carry EF `TenantId` filters. Never use `IgnoreQueryFilters()` outside admin code. (Details in `builder-runtime.md`.) [V existence]
5. Permission claims are not enforced today. An AI path cannot rely on them without first wiring `PermissionHandler` and seeding real permissions. [V]
6. Deterministic column encryption means encrypted columns (Username, Email…) support equality search but not LIKE or semantic search. Embeddings over them leak equality. [V]
7. Realtime and bus events must carry `TenantId` (validated non-empty) and `UserId` (GUID). Each subscriber sees all tenants' events and must filter itself. [V]
8. RLS is the only DB-enforced isolation pattern in the repo (Identity.Api, `set_config('app.tenant_id')` + FORCE RLS + NOBYPASSRLS role). It is the candidate for an AI read path, but it is not deployed anywhere. [V]

### Corrections to `Api/AGENTS.md` (as of 2026-12-08)
- `Builders` defaults `BuilderAppUser` to `sorte.builder.users`/`sorte.builder.apps`, not `uppa.*` (`Api/UppaFederation.Builders/Services/BuilderApplicationUserService.cs:48-49`). The `uppa.*` default is BlobApi only.
- Builders reads `X-Uppa-Published-Host`, not `X-Sorte-Published-Host`.
- `Integrations.Logo` is absent from `api-services.json`, not `enabled:false`.
- There is no `api-ci.yml`. The `design-docs/` links point to a folder that does not exist (docs live in `Api/docs/`).
- No `ANTSoftFederation.*` folders remain.
- The `.slnx` has 28 projects, not 26, and KeyVault is not among them.
