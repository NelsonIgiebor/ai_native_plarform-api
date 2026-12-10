# Uppa Platform — Backend (`Api/`)

.NET 11 / Aspire backend of the Uppa AI-native, multi-tenant low-code platform. Almost everything runs in **Builders** (designers, metadata, publishing, published-app runtime, rules, workflows, AI, MCP); around it: YARP gateway, Portal (login, tenants, subscriptions), DesignerStudio (templates), BlobApi, Realtime, PaymentGateway, IntegrationsApi. Solution: `UppaFederation.slnx` (28 projects). Last verified 2026-12-08 on `master`.

## Read first

| Task touches… | Read |
|---|---|
| Anything — what exists, where | [docs/architecture/overview.md](docs/architecture/overview.md) |
| Auth, gateway, tokens, tenants, integrations, secrets | [docs/status/known-issues.md](docs/status/known-issues.md) |
| A product requirement (`PV-`, `CM-`, `SL-` IDs) | [docs/requirements/README.md](docs/requirements/README.md) |
| Canonical model, ERP mapping, connectors | [docs/design/canonical-model.md](docs/design/canonical-model.md) |
| Turkish business terms | [docs/product/glossary.md](docs/product/glossary.md) |
| Documentation work itself | [docs/PLAN.md](docs/PLAN.md) |

Load only what the task needs; do not read `docs/_work/` unless asked (raw inventory notes).

## What runs

AppHost services (`UppaFederation.AppHost/api-services.json`; ports from each project's `Properties/launchSettings.json`): `gateway` LoadBalancing :11000 · `portal-service` Portal :11006 · `portal-builder` Builders :11002 · `blob-builder` BlobApi :11009 · `designer-studio-service` DesignerStudio :11005 · `realtime-service` Realtime :11008 · `payment-service` PaymentGateway :11007 · `integrations-service` IntegrationsApi :9100. Infra: one PostgreSQL server (pgvector), Redis, RabbitMQ, Ollama.

**In the solution but not running:** Identity.Api, Rules, Workflows, Designer.Contracts, Notifications, KeyVault (not in `.slnx`), Mediator, Integrations.Logo (WeatherForecast template). On disk but not in the solution: WebSite (still built and pushed by `deploy-images.yml`) and PortalWeb. Do not assume Builders calls Rules or Workflows — it has no reference to them.

## Commands

Run from `Api/`:

```powershell
dotnet build UppaFederation.slnx                                          # what CI runs
dotnet build UppaFederation.Builders/UppaFederation.Builders.csproj       # one service
dotnet ef migrations script --project UppaFederation.Builders/UppaFederation.Builders.csproj --context BuilderDbContext --idempotent
dotnet run --project UppaFederation.AppHost                               # local stack (UNVERIFIED as written)
```

There are **no test projects on `master`** and CI (`.github/workflows/builders-ci.yml`) runs no tests. Add a service to Aspire only via `api-services.json`.

## Rules

- **Tenant id comes only from validated JWT claims** (`tenant_id`, `company_id`, `tenantId`, `companyId`), never from body, query or headers.
- Builders data: use `TenantRuntimeContextFactory` / `TenantRuntimeDbContext` and the `BuilderDbContext` query filters. Never `IgnoreQueryFilters()` outside admin code. Portal has **no** DB-level tenant filter: replicate the `CompanyId` check of `EndPoints/EntityEndpointBuilder.cs`.
- Never add secrets to `appsettings*.json`, `.env` or docs. Use Aspire parameters / environment. (Existing committed secrets: KI-01.)
- Keep legacy identifiers stable unless doing a coordinated migration: cookie `sorte_access_token`, exchanges `antsoft.*`, storage keys used by clients.
- `Encryption:Key` must be 16, 24 or 32 UTF-8 bytes; Portal and Builders use separate keys.
- A change that makes a doc in `docs/` wrong updates that doc in the same change. Reference requirement IDs (e.g. `CM-04`) in PR descriptions.

## Traps (details and evidence in known-issues.md)

- **Branch:** real Logo B2B connector work, the adapter SDK and IntegrationsApi tests are on `feature/logo-b2b-v2`, not on `master`.
- **Published host header:** gateway sets `X-Sorte-Published-Host`; Builders reads `X-Uppa-Published-Host` (KI-06, KI-20; gateway side fixed on `feature/logo-b2b-v2`).
- **Token drift:** all JWT kinds share one HMAC key; BuilderWorkspace and BuilderAppUser issuer/audience defaults differ between gateway, Builders and BlobApi (KI-21).
- **Gateway requires auth for every request**, including UI GETs; on the dev server Caddy sends UI traffic straight to Builders :11002.
- `/builder` is both the SPA route prefix and the API prefix; the gateway splits on `Accept: text/html`. The `builderservice` route has no PATCH (KI-24).
- Gateway `/payment/*` and `/blob/*` rewrites do not match the services' routes (KI-23).
- IntegrationsApi invoke returns 401 for everyone on `master` (KI-22); Builders' `/tenant-configurations/.../runtime` returns decrypted credentials (KI-02).
- Portal permission claims are not enforced; endpoint classes whose name or namespace contains "auth" or "public" are mapped **without authorization** (KI-07, KI-08).
- App records are JSONB rows in `builders_runtime.Records`; filtered queries, reports and dashboards load all records into memory (KI-43).
- Published snapshots omit rules, reports, dashboards, connectors and permissions; runtime validation reads live rows (KI-42).
- Modular projects load embedded resources as `sortePlatform.*` and would fail at startup (KI-44).
- `.gitignore` ignores `*.md`, `docs/` and `AGENTS.md`: this file and `docs/` are not committed until that changes.
