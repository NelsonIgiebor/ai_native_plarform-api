# Inventory: integrations, connectors, knowledge, AI (backend)

Snapshot of 2026-12-08. Working tree is git branch `master` (`git rev-parse --abbrev-ref HEAD`).
All paths are relative to `code/`. Labels: **[V]** verified in code, **[I]** inferred, **UNVERIFIED** not checked.
Scope: Integrations.Contracts, Integrations.Logo, IntegrationsApi, IntegrationsApi.Tests, Connectors.Json,
BusinessVocabulary, plus the AI and canonical-model code found by cross-cutting search (mostly in `Api/UppaFederation.Builders`).

> **Branch trap.** The Logo B2B connector, the definition/driver framework and the test sources of
> IntegrationsApi.Tests are **not on `master`**. They live on branch `feature/logo-b2b-v2` (commits `e580d0a`
> "Logo B2B Faz 1 v2", 2026-12-06, and `6532d1d` "Logo B2B Faz 2 v2", 2026-12-08). The `bin/` folders on disk were
> built from that branch: `Api/UppaFederation.IntegrationsApi/bin/Debug/net11.0/UppaFederation.IntegrationsApi.dll`
> contains `UppaFederation.IntegrationsApi.Drivers.LogoB2B.LogoB2BAdapterDriver`, which is not in `master` source. [V]
> Facts marked "(branch)" were read with `git show feature/logo-b2b-v2:<path>`; they describe planned or in-review work.

---

## UppaFederation.Integrations.Contracts
- Kind: library (`Api/UppaFederation.Integrations.Contracts/UppaFederation.Integrations.Contracts.csproj`, no package or project refs) [V]
- In .slnx: yes (`Api/UppaFederation.slnx`). AppHost: n/a (library). [V]
- Purpose: v1 **Canonical Model catalog** contract and a canonical record mapper. It embeds the seed catalog
  `canonical-models.v1.json` (resource), validates catalog documents and previews mapping of one ERP source record to one canonical entity. [V]
- Key files: `CanonicalModelsV1.cs` (catalog + mapper + records), `canonical-models.v1.json` (seed). [V]
- Model (`CanonicalModelsV1.cs:87-93`): `CanonicalModelDocumentV1(Version, Entities)`, `CanonicalEntityV1(Key, Name, Description, Fields)`,
  `CanonicalFieldV1(Key, Name, DataType, Required, Description, ProviderFieldHints)`, `CanonicalFieldMapV1(SourcePath, CanonicalFieldKey, TransformationJson)`,
  `CanonicalMapRequestV1`, `CanonicalMappingPreviewV1(EntityKey, ModelVersion, Data, Valid, Errors)`. [V]
- Seed content: only 2 entities. `material` (code, name, type, baseUnit, group) and `supplier` (code, name, email, phone, taxNumber, currency, paymentTerms, active).
  `material` fields carry `providerFieldHints` for `logo.sqlserver` (`LG_ITEMS.CODE`, `LG_ITEMS.NAME`, `LG_ITEMS.CARDTYPE`, `LG_UNITSETL.CODE`, `LG_ITEMS.STGRPCODE`)
  and `sap.business-one` (`MARA.MATNR`, `MAKT.MAKTX`, `MARA.MTART`, `MARA.MEINS`, `MARA.MATKL`). `supplier` has no hints. No customer/account, stock, or purchase-order entity. [V] (`canonical-models.v1.json:1-32`)
- Hints are **documentation only**: no code reads `ProviderFieldHints` apart from validation (`CanonicalModelsV1.cs:59-61`). [V] (grep)
- Validation rules: keys are lower-camel alphanumeric (no `-`/`_`), max 100 entities / 250 fields, dataType ∈ string|number|integer|boolean|date (`CanonicalModelsV1.cs:32-68`). [V]
- Mapper `CanonicalRecordMapperV1.Preview` (`CanonicalModelsV1.cs:95-219`): dotted source path (max 8 segments), required-field checks, type
  coercion (boolean accepts `1/0/true/false`, date → `yyyy-MM-dd`), and **value transformation** only as `{"valueMap":{...}}` (case-insensitive lookup, unmatched value passes through). It is a preview, not a sync engine. [V]
- Data: none of its own. The active catalog is persisted by Builders (see "Canonical model in Builders" below). [V]
- Tenancy & auth: none (pure library). The catalog is **system-wide**, not per tenant. [V]
- Layers: Canonical Model / Connector framework (contract part).
- Notes: consumers are `Api/UppaFederation.Builders` (catalog admin, mappings, vocabulary validation) and `Api/UppaFederation.IntegrationsApi` (preview endpoint). [V] (csproj refs)

## UppaFederation.Integrations.Logo
- Kind: **template**. ASP.NET Web SDK host with only the default `/weatherforecast` sample (`Api/UppaFederation.Integrations.Logo/Program.cs:21-45`). [V]
- In .slnx: yes. Wired in AppHost: **no**. It is not in `Api/UppaFederation.AppHost/api-services.json`, which has no `"enabled"` key at all.
  `Api/AGENTS.md` line 29 says it is `"enabled": false` there; that claim is **outdated**. No project references it. [V]
- Depends on: ServiceDefaults; Microsoft.AspNetCore.OpenApi. [V]
- Exposes: `GET /weatherforecast`, `/openapi` in Development. No auth, no tenancy, no data, no Logo calls. `SorteFederation.Integrations.Logo.http` is still named Sorte. [V]
- Layers: Connector framework (placeholder only).
- Notes: real Logo code is elsewhere: `LogoUnityConnector` in IntegrationsApi (master), and the Logo B2B driver (branch).

## UppaFederation.IntegrationsApi
- Kind: service (ASP.NET minimal API host), `Api/UppaFederation.IntegrationsApi/Program.cs`. [V]
- In .slnx: yes. AppHost: yes, as `integrations-service`. It references `cache` and `portal-builder` and waits for `portal-builder`. It has no DB connection string (`Api/UppaFederation.AppHost/api-services.json:170-189`). Gateway route: `/integrations/{**}` → `/api/v1/{**}` (`Api/UppaFederation.LoadBalancing/appsettings.json:150-160,282-285`). [V]
- Purpose: a stateless **connector invocation gateway**. It loads a tenant's integration configuration and secrets from Builders over HTTP, then runs a named operation through a transport: Logo Unity REST, generic REST, PostgreSQL read-only SQL, or SQL Server read-only SQL. It also serves the canonical catalog and a mapping preview. [V]
- Files (master): `Program.cs` (DI, auth, endpoints), `ConfiguredConnectors.cs` (invoke pipeline + `ConnectorEndpoints`), `LogoUnityConnector.cs`,
  `ErpConnectorProviderRegistry.cs`, `CanonicalModelCatalogProxy.cs`. 6 `.cs` files in total. [V]
- Depends on: ServiceDefaults, ApiDefaults, Connectors.Json, Execution.Contracts, Integrations.Contracts. Packages: Npgsql, Npgsql.EFCore,
  Microsoft.Data.SqlClient, **MySql.EntityFrameworkCore (unused)**, Scalar, Figgle (`UppaFederation.IntegrationsApi.csproj`). No DbContext. [V]
- Exposes (master), all under `/api/v1`:
  - `GET /connectors/configured?applicationId=`: lists the tenant's integrations and their operation names (`ConfiguredConnectors.cs:330-340`). [V]
  - `POST /integrations/{connectorId}/{operationId}/invoke?applicationId=` with body `{parameters:{...}}`, header `Idempotency-Key` (`ConfiguredConnectors.cs:342-371`). [V]
  - `GET /canonical-models`: proxies to Builders `api/v1/tenant-configurations/canonical-models` (`Program.cs:105-110`, `CanonicalModelCatalogProxy.cs`). [V]
  - `POST /integrations/canonical-map/preview`: runs `CanonicalRecordMapperV1.Preview` against the active catalog (`Program.cs:112-128`). [V]
  - `GET /connectors` and `POST /integrations/json/map`: Connectors.Json adapter. **No `RequireAuthorization` and no fallback policy, so both are anonymous** (`Program.cs:130-145`). [V]
  - No queues, exchanges or background jobs. [V]
- Provider registry (`Program.cs:52-60`): `logo.unity→logo_unity`, `logo.sqlserver→sqlserver`, `database.postgresql→postgresql`,
  `database.sqlserver→sqlserver`. `api.rest`, `sap.business-one`, `netsis.rest`, `canias.wsr` and `workcube.wex` all map to the **generic `rest`** transport.
  None of them has ERP-specific logic. [V]
- Invocation flow (`ConfiguredConnectors.cs:25-117`): tenant id comes from the JWT claim `tenant_id|tenantId|company_id|companyId`. Then `GET portal-builder/api/v1/tenant-configurations/tenants/{t}/integrations/{id}/runtime?applicationId=`, forwarding the **caller's** `Authorization` header (`:69-92`). The runtime record is rebuilt as an in-memory `IConfiguration` (`:94-117`).
  The operation is looked up in `ConfigurationJson.operations[operationId]`, and parameter names must equal the declared `Parameters` exactly (`:33-41`). Synchronous HTTP request/response. 4 s client timeouts (`Program.cs:67-74`). [V]
- Transport behaviour [V]:
  - REST (`:146-207`): HTTPS only, path placeholders, same-authority check, Bearer token, `X-Sorte-Tenant-Id`/`X-Sorte-Actor-Id` headers, writes need a 16–128 char Idempotency-Key, 256 KiB response cap.
  - SQL (`:209-318`): one read-only `SELECT/WITH` that must contain `@tenant_id`. Keyword blocklist, `SET TRANSACTION READ ONLY` / `ApplicationIntent=ReadOnly`, `app.tenant_id` / `sp_set_session_context`, max 100 rows / 256 KiB.
  - Logo Unity (`LogoUnityConnector.cs`): OAuth password grant `POST {base}/api/v1/token` with Basic client id/secret plus `firmno`. Token cached per tenant and secret hash. GET retries once after a 401. `token` and `queries*` paths are blocked. Writes need `WritesEnabled`, an Idempotency-Key and a configured duplicate-lookup (`IdempotencyField`, `DuplicateLookupPath` with `{requestId}`); PUT/PATCH/DELETE need an `etag` and If-Match.
    No Logo entity, table or endpoint names are hard-coded; all paths come from tenant configuration.
- Tenancy & auth: JWT schemes `Bearer` (issuer `uppa.portal`) and `BuilderAppUser` (default issuer `sorte.builder.users`, audience `sorte.builder.apps`), sharing the same HMAC key (`Program.cs:13-46`). Tenant comes from the claim. Authorization is **delegated to Builders** on every call (the runtime endpoint checks `integrations.execute`). [V]
- Layers: 9 Connector framework (runtime), partial Canonical Model service.
- Notes / traps:
  - **Invoke is likely broken on master.** It calls `http.User.UserId()` (`ConfiguredConnectors.cs:358`), which reads the raw `sub` claim (`Api/UppaFederation.ApiDefaults/ApiConventions.cs:35`), but the default JWT inbound mapping renames `sub`. The branch commit `e580d0a` confirms this: "invoke endpoint read raw sub … (401 for all users)". [V code + commit msg]
  - `BaseAddress` is taken from the encrypted column **`DatabaseName`** (`ConfiguredConnectors.cs:104`), and `ClientSecret` reuses `Token` (`:107-108`). [V]
  - `OperationBudget` metadata (`Program.cs:145`, `ConfiguredConnectors.cs:371`) is inert, because `AddApiGuardrails`/`UseRateLimiter` are never called. Only Identity.Api calls `AddApiGuardrails` (`Api/UppaFederation.ApiDefaults/ApiGuardrails.cs`). The same applies to `ApiLimits` in `appsettings.json`. [V]
  - Dead dev config: `appsettings.Development.json` `Connectors:Tenants:{guid}:logo-sample` (create_customer, create_order, … against `https://localhost:50508/`) and `Integrations:Outbound`. Nothing on master reads them. [V] (grep)
  - External paths double the segment: `/integrations/integrations/{id}/{op}/invoke` and `/integrations/integrations/canonical-map/preview` (gateway prefix + route). [V]
  - `AllowedHosts` is `localhost;127.0.0.1;[::1];integrations`, the only restrictive value among the services, while the compose/service name is `integrations-service` (`appsettings.json:2`, `Api/UppaFederation.AppHost/aspire-output/docker-compose.yaml:406-425`). Host filtering may reject proxied calls. [I]
  - Scalar title says "Sorte PAyment API Documentation" and the fallback banner says "Sorte-Gateway" (`Program.cs:147,155`). [V]
- Branch `feature/logo-b2b-v2` (not on master) adds [V via git show / commit messages]:
  - `Definitions/IntegrationDefinition.cs` (definition SDK: `IntegrationDefinition`, `OperationDefinition` with `Kind` Read/Write, `ExternalIdFields`, `SupportsPaging/Incremental`, `FieldSchema.LogoTerm`).
  - `Definitions/LogoB2B/LogoB2BDefinitionV1.cs` (`logo-b2b@1.0`, driver `logo-b2b-http`, 18 operations).
  - `Drivers/*` (`LogoB2BAdapterDriver`, `DefinitionConnectors`, `OutboundUrlGuard`, `ParameterValidator`) and `Endpoints/DefinitionEndpoints.cs` (`GET /api/v1/definitions[/{key}/{version}]`, `POST /api/v1/integrations/{id}/test`, `POST /api/v1/definitions/{key}/{version}/settings/validate`).
  - It also adds the `X-Uppa-Internal-Key` channel to Builders `/runtime` and a test-result callback.

## UppaFederation.IntegrationsApi.Tests
- Kind: test (xUnit 2.9.3, Microsoft.AspNetCore.Mvc.Testing 11, references IntegrationsApi), per `Api/UppaFederation.IntegrationsApi.Tests/obj/*.dgspec.json`. [V]
- In .slnx: **no on master** (`Api/UppaFederation.slnx`). It is listed in the branch's `UppaFederation.slnx`. [V]
- On master the folder holds **only `bin/` and `obj/`, with no sources**. Sources are on `feature/logo-b2b-v2`: `DefinitionConnectorsTests.cs` (11 test attributes), `LogoB2BAdapterDriverTests.cs` (14), `LogoB2BProviderEndpointTests.cs` (12), `MapResponseTests.cs` (6), `OutboundUrlGuardTests.cs` (7), `ParameterPreparationTests.cs` (15), `IntegrationsApiFactory.cs`, `TestSupport.cs`. The commit message says "116 tests". [V]
- What they cover (test names from the branch build `bin/Debug/net11.0/UppaFederation.IntegrationsApi.Tests.dll`): Logo B2B operation catalog and paths,
  parameter validation (unknown, missing, type and range errors, SQL fragments rejected, `ModifiedSince` offset rules, setting defaults such as firm number and warehouse),
  writes refused unless enabled, Idempotency-Key required, error mapping (502/503/422/404/403, timeout ambiguity message), outbound URL guard
  (private ranges, loopback, `169.254.169.254` metadata blocked), `Connection.ToString` never leaks secrets, definitions need auth, and the end-to-end invoke through `/api/v1/integrations/{id}/{op}/invoke` with a fake Builders runtime. [V]
- None of these tests exercise master's `LogoUnityConnector`, the SQL transports or the canonical mapper. [I]
- Layers: Connector framework (tests).
- Notes: `Api/AGENTS.md` line 15 calls it an "un-renamed test project"; that is inaccurate. On master it is a leftover build-output folder.

## UppaFederation.Connectors.Json
- Kind: library. Refs: ApiDefaults, Execution.Contracts (`Api/UppaFederation.Connectors.Json/UppaFederation.Connectors.Json.csproj`). [V]
- In .slnx: yes. AppHost: n/a. Used only by IntegrationsApi (`Program.cs:51,130-145`). [V]
- Purpose: a minimal "JSON field mapping" adapter. `IDataAdapter { Describe(); Map(MapRequestV1) }`. `JsonDataAdapter.Describe()` returns
  `ConnectorManifestV1("json","1.0.0","JSON field mapping",["map"],false)`. `Map` projects a source object onto target fields via dotted `SourcePath`
  (max 64 mappings, 8 path segments, 64 KiB output, required-field check). It has no value transformation and no I/O (`JsonDataAdapter.cs:1-50`). [V]
- Contracts: `FieldMappingV1`, `MapRequestV1`, `ConnectorManifestV1` in `Api/UppaFederation.Execution.Contracts/ContractsV1.cs:12-14`. [V]
- Tenancy & auth: none. Its endpoints in IntegrationsApi are anonymous. [V]
- Layers: Connector framework (first adapter-interface sketch).
- Notes: `IDataAdapter` is **not** the contract used by the ERP invoke path (`ConfiguredConnectors` switch, `ConfiguredConnectors.cs:45-53`). It duplicates `CanonicalRecordMapperV1` with fewer features. No client calls it. [V] (grep in `Clients/`)

## UppaFederation.BusinessVocabulary
- Kind: library, no references (`Api/UppaFederation.BusinessVocabulary/UppaFederation.BusinessVocabulary.csproj`). [V]
- In .slnx: yes. Consumed by `Api/UppaFederation.Builders` (csproj ProjectReference). [V]
- Purpose: Business Vocabulary / Semantic Layer contracts. It provides a system-wide vocabulary release, a tenant overlay, composition into an effective vocabulary, validation, and an AI context selector. [V]
- Files: `Contracts/BusinessVocabularyDocument.cs`, `Validation/BusinessVocabularyValidator.cs`, `Resolution/BusinessVocabularyComposer.cs`, `AI/BusinessVocabularyContextSelector.cs`. [V]
- Model (`Contracts/BusinessVocabularyDocument.cs:6-59`): `BusinessVocabularyDocument(Version, Concepts)`, `TenantBusinessVocabularyDocument(BaseVersion, Version, Concepts)`,
  `BusinessConceptDefinition(Key, Name, Description, BusinessArea, Synonyms, ExampleQuestions, Fields, Rule?, Calculation?)`,
  `BusinessFieldReference(EntityKey, FieldKey)` (→ **canonical** entity/field), `BusinessRuleExpression` (all/any/not/compare/truthy) and `BusinessValueExpression` (field/literal/add/subtract/multiply/divide/negate/min/max). [V]
- Synonyms and abbreviations (e.g. "SAS") are plain strings per concept. Tenants override by concept key: a matching key replaces the shared concept, a new key adds one (`Resolution/BusinessVocabularyComposer.cs:105-118`). [V]
- Validation: max 2,000 concepts, 40 synonyms, 20 example questions, 100 fields per concept, 256 expression nodes, depth 16. Field refs are checked against the active canonical catalog. Compare operators include `beforeToday`/`afterToday`/`fieldLt…` (`Validation/BusinessVocabularyValidator.cs:8-18,36-94`). [V]
- AI selector: lexical scoring over name, key, synonyms, example questions and fields, with an EN+TR stopword list. Top 8 concepts, ≤12,000 chars, serialized to JSON for the prompt (`AI/BusinessVocabularyContextSelector.cs:15-97`). No embeddings. [V]
- Wired: **yes**, in Builders. Tables `builders.BusinessVocabularyVersion` (system) and `builders.TenantBusinessVocabularyVersion` (tenant overlay, `BuilderEntity` with `TenantId`), with `VocabularyJson` as jsonb and Draft/Published status (`Api/UppaFederation.Builders/Data/Entities/BusinessVocabularyVersion.cs`, `Data/BuilderDbContext.cs:28-29,153-168`, migration `Migrations/BuilderDb/20261207211241_AddBusinessVocabularyReleases.cs`). [V]
- API (Builders, `Endpoints/BusinessVocabularyEndpoints.cs`, under `/api/v1/business-vocabulary`): `GET /system`, `PUT /system/draft`, `POST /system/publish`, `DELETE /system/draft` (SystemAdmin only), and `GET /tenant`, `PUT /tenant/draft`, `POST /tenant/publish`, `DELETE /tenant/draft` (TenantAdmin/SystemAdmin, tenant from claim). The UI is `Clients/AntsoftBuilder/src/app/pages/builders/business-vocabulary/business-vocabulary.component.ts`. [V]
- Consumers: `Api/UppaFederation.Builders/Services/BusinessVocabularyStore.cs` `SelectAuthorizedPromptContextAsync`, used by the published-app assistant (`Services/PublishedApplicationAiService.cs:39`), AI dashboard proposals (`Endpoints/AI/AiDashboardProposalEndpoints.cs:92`) and the AI page designer (`Endpoints/AI/AiDesignerEndpoints.cs:69`). [V]
- Layers: 8 Knowledge layer (Semantic Layer / Business Vocabulary).
- Notes / gaps:
  - `Rule` and `Calculation` are **validated but never evaluated** anywhere. There is no link to Formula Engine, Business Rules (`Api/UppaFederation.Rules`) or the Builders rule engine. [V] (grep)
  - Concepts are passed to the LLM only as grounding JSON.
  - **Probable key mismatch** [I]: the authorized-field filter keys on published-app **object keys** (`dataObject.Key`), while concepts reference **canonical** keys (`BusinessVocabularyStore.cs:19-22`). No mapping exists from Builder objects to canonical entities. The built-in purchasing template uses object keys such as `products`, `suppliers` and `purchase-orders` (`Api/UppaFederation.Builders/Data/BuiltInPurchaseTemplate.cs`), so concepts on `material.*`/`supplier.*` are dropped from prompts unless the keys coincide.
  - Vocabulary edits are not written to `AuditService`; only `CreatedByUserId`/`PublishedByUserId` are stored. [V]

---

## Related integration/canonical code outside the scope projects (Builders)
- **Tenant integration config** (`Api/UppaFederation.Builders/Data/Entities/TenantIntegrationConfiguration.cs`, table `builders.TenantIntegrationConfiguration`): per tenant and **per application** (`TenantId, ApplicationId, Name` unique).
  Fields: `ProviderKey` (default `database.postgresql`) and `ConfigurationJson` (jsonb, holds `operations`, `firmNo`, `clientId`, `writesEnabled`). `[EncryptColumn]` applies to UserName, Password, Token, ConnectionString and DatabaseName. Also `IntegrationType` (DbServer/Api/JsonFile/CsvFile) and `Port`/`EnableSsl` (`Data/BuilderDbContext.cs:133-138,174-178`). [V]
- **Field mapping** (`Data/Entities/TenantTableMapping.cs`): `SourceFieldName`, `DestinationFieldName`, `CanonicalEntityKey`, `CanonicalFieldKey`, `CanonicalModelVersion`, `TransformationJson`. Unique per (integration, canonical entity, field) (`BuilderDbContext.cs:143-144`, migration `20261207174554_AddCanonicalErpMappingFields.cs`). [V]
  CRUD and preview endpoints live at `/api/v1/tenant-configurations/tenants/{t}/integrations/{id}/mappings[/preview]` (`Endpoints/TenantConfigurationsEndpoints.cs:165-262`). Mappings are stored and previewed only; **no runtime path applies them** to connector results. [V] (IntegrationsApi never reads mappings)
- **Canonical catalog versions** (`Data/Entities/CanonicalModelCatalogVersion.cs`, table `builders.CanonicalModelCatalogVersion`, migration `20261207182348_AddCanonicalModelCatalogVersions.cs`): system-wide Draft/Published. SystemAdmin admin API at `/api/v1/canonical-model-catalog/{admin,draft,publish}` (`Endpoints/CanonicalModelCatalogEndpoints.cs`). If none is published, the embedded v1 seed is used (`Services/CanonicalModelCatalogStore.cs`). UI: `Clients/AntsoftBuilder/src/app/app.routes.ts:44`. [V]
- **Runtime credentials endpoint** `GET /api/v1/tenant-configurations/tenants/{t}/integrations/{id}/runtime` returns **decrypted** UserName, Password, Token and ConnectionString to any caller whose JWT tenant matches and who has `integrations.execute` (`Endpoints/TenantConfigurationsEndpoints.cs:83-125,315-326`). [V]
  On master it is reachable with an end-user token; the gateway's `/builder/**` route maps to `/api/v1/**`. The branch closes it behind `X-Uppa-Internal-Key`. [V code / I exposure]
- **Second, separate connector system** in Builders: entity `Connectors` (`builders.Connectors`), endpoints `/api/v1/connectors`, `/connectors/{id}/execute`, `/connector-credentials` and an anonymous HMAC-signed inbound `/api/v1/integration-webhooks/{connectorId}` (`Endpoints/Connectors/*.cs`). The service only supports types `http`/`rest` with a `url` (`Services/ConnectorExecutionService.cs:46-58`). Workflow actions call it (`Services/WorkflowActionOutboxWorker.cs:676`). It does not use IntegrationsApi, the canonical model or mappings. [V]
- **Purchasing app**: the built-in template `Data/BuiltInPurchaseTemplate.cs` (seeded in `Program.cs:219`) defines 20 Builder objects (purchase-requests, purchase-orders, suppliers, products, goods-receipts, invoices, …) stored as JSON records in `builders_runtime`. The purchase approval runtime is in `Services/PurchaseApproval*.cs`. **No ERP, connector or canonical linkage** (grep for erp/logo/integration/connector/canonical in those files returns nothing). [V]
- **Modular Workflows (not wired)**: `Api/UppaFederation.Workflows/ProcessDispatches.cs:44-75` would call IntegrationsApi `/api/v1/integrations/{id}/{op}/invoke` for task type `integrations.invoke`. It is gated by `Workflows:IntegrationExecutionEnabled`. It sends **Basic** auth and no `applicationId`, which IntegrationsApi does not accept (JWT only, `applicationId` required). This is contract drift. [V]
- External IDs, record mapping and data ownership: no such concepts on master (grep `ExternalId|SourceSystem|ownership|SystemOfRecord` finds nothing relevant). The branch adds `OperationDefinition.ExternalIdFields` ("upsert key on the application side"). [V]

## AI usage across the codebase
- **Providers** [V]:
  - Local **Ollama** via OllamaSharp + Microsoft.Extensions.AI: `qwen3:8b` chat and `qwen3-embedding:0.6b` embeddings, provisioned in `Api/UppaFederation.AppHost/Bootstraping/ApplicationServiceRegistrations.cs:153-158` and registered in `Api/UppaFederation.Builders/Bootstraping/ApplicationServiceExtensions.cs:375-379`.
  - Any **OpenAI-compatible** HTTPS chat endpoint: raw `messages`/`max_tokens` POST, Bearer or `X-API-Key` (`Services/AiInferenceService.cs:158-217`). It may be platform-managed (config `AI:*`), tenant-configured, or a per-user personal model (`Services/TenantAiPolicyService.cs:20-60`). Default `AI:Provider` is `disabled`, which resolves to local Ollama, not to "off" (KI-75) (`Api/UppaFederation.Builders/appsettings.json`).
  - No Anthropic, Gemini, Azure OpenAI SDK or Semantic Kernel code. `Azure.AI.OpenAI`, `Microsoft.Agents.AI.OpenAI` and `Aspire.Hosting.Qdrant` are referenced by AppHost but unused (`Api/UppaFederation.AppHost/UppaFederation.AppHost.csproj:22,42-43`; no usages in AppHost `.cs`). DesignerStudio references `Microsoft.Extensions.AI` and `ModelContextProtocol` with no code using them.
- **Single inference choke point**: `AiInferenceService.CompleteAsync(tenantId, applicationId, feature, systemPrompt, userPrompt, …)` (`Services/AiInferenceService.cs:36-118`). It resolves the tenant/user policy, applies quota reservation (PlatformManaged only), applies a public-address check for cloud endpoints and records usage. [V]
  Features using it (one call site each): `application-scaffold`, `dashboard-generation`, `knowledge-chat`, `page-designer`, `published-runtime-ui`, `rule-generation`, `workflow-generation`, `workflow-edit-proposal`, `workflow-explanation`, `workflow-test-scenarios` (`Endpoints/AI/*.cs`, `Services/AiGatewayService.cs`, `Services/PublishedApplicationAiService.cs`). [V]
  Trap: SystemAdmin callers get usage limits zeroed and a forced fallback to local when the tenant has AI disabled (`AiInferenceService.cs:44-50`). [V]
- **Prompts**: inline string constants per endpoint. Each is a system prompt plus a JSON-serialized user payload with the authorized catalog, the vocabulary slice and the request. Most features ask for JSON output, which the server parses and validates. Examples: `PublishedApplicationAiService.cs:44-48` and `AiRuleProposalEndpoints.cs:67`. No prompt registry or versioning. [V]
- **Data access by AI is platform-enforced** (published apps) [V]:
  - `PublishedApplicationAiService` builds the catalog only from objects passing `BuilderAuthorizationService.EnsureObjectAccess(read)` and fields passing `FormRuntimeService.CanReadField` (`Services/PublishedApplicationAiService.cs` `GetAllowedCatalog`).
  - The LLM output is a widget spec. The server re-validates it and executes the data query itself via `DynamicQueryService.Query(..., user)`, which applies object access, record grants (`RecordGrantIds`) and field checks (`Services/DynamicQueryService.cs:8-43`). The LLM never receives credentials or raw SQL.
  - Tenant isolation is checked on the tenant claim against the request `TenantId` in `Services/TenantAccessEndpointFilter.cs:47-59` (SystemAdmin bypass), and knowledge queries are tenant-filtered (`Services/KnowledgeService.cs:57,73`).
  - Company, location and department dimensions are not modelled as separate AI scopes. UNVERIFIED beyond the tenant and record grants.
- **MCP**: the Builders MCP server is stateless HTTP at `/api/v1/published-runtime/mcp` (`Api/UppaFederation.Builders/Program.cs:18-20,272-274`), with tools `GetPublishedApplicationDataCatalog` and `QueryPublishedApplicationData`. Both are read-only, use the same authorization path and are limited to 8 fields, 8 filters and 100 rows (`Services/PublishedApplicationMcpTools.cs`). [V]
  The Portal MCP server is stdio, only if `Mcp:EnableStdioTransport` is set (no appsettings sets it), with one sample tool `ApplicationMCPServer.GetSqlDataForUserPrompt` (`Api/UppaFederation.Portal/Program.cs:22-23`, `Api/UppaFederation.Portal/MCPServer/ApplicationMCPServer.cs`). [V]
- **AG-UI**: `POST /api/v1/published-runtime/assistant/{applicationId}/ag-ui` wraps one non-streamed generation in AG-UI SSE events (RUN_STARTED, TEXT_MESSAGE_*, CUSTOM `published_ui`, RUN_FINISHED/RUN_ERROR) (`Endpoints/PublishedApplicationAiEndpoints.cs:24-79`). [V]
- **RAG / embeddings**: Builders knowledge documents and chunks use pgvector cosine search (`Services/KnowledgeService.cs:66-106`). Embeddings come from Ollama or an external endpoint (`Services/KnowledgeEmbeddingService.cs`). `AiGatewayService` uses an **ILIKE keyword search** (not vector) to stuff knowledge into the prompt (`Services/AiGatewayService.cs:19-35`). [V]
  Portal has pgvector search over application docs and issues, but the caller supplies the vector (`Api/UppaFederation.Portal/Services/ApplicationDocService.cs:22-34`). BlobApi only enables `UseVector` (`Api/UppaFederation.BlobApi/ApplicationServiceExtensions.cs:149`). [V]
- **Audit** [V]:
  - Usage metering row per call (`BuilderAiUsage`: tenant, app, user, feature, provider, model, tokens, outcome, duration, requestId) (`Services/AiUsageMeter.cs:66-85`). It stores no prompt, response or record ids.
  - `AuditService` event `ai.request.completed` is written only for knowledge-chat, with provider, sourceCount and outcome (`Services/AiGatewayService.cs:40-43`).
  - `BuilderAuditEvent` is written when AI proposals are **accepted** (scaffold, dashboard, rule, workflow), for example `Endpoints/AI/AiRuleProposalEndpoints.cs:243`.
  - MCP tool calls go to ILogger only, with sanitized arguments and a hash (`PublishedApplicationMcpTools.cs:49-56`).
  - The published-runtime assistant, MCP data reads and AI data access have **no persisted audit of which records or fields were read**.
- **AI and integrations**: no AI code touches IntegrationsApi, ERP connectors or the canonical catalog directly. The vocabulary links to canonical keys only through validation. [V]

## Findings for design docs
1. **Integration architecture today** [V]: there is no compiled adapter SDK on master.
   - The de-facto contract is a **configuration-driven** operation table (`ConfigurationJson.operations{name:{Method,Path,Parameters[]|Query}}`), stored per tenant and application in Builders. The `ProviderKey → transport` registry is in IntegrationsApi (`Program.cs:52-60`), and a `switch` on transport sits in `ConfiguredConnectors.cs:45-53`.
   - Credentials and endpoints are stored in Builders encrypted columns and fetched per call with the caller's JWT (`ConfiguredConnectors.cs:69-92`).
   - Invocation is synchronous HTTP `POST /api/v1/integrations/{connectorId}/{operationId}/invoke` with an Idempotency-Key for writes. Responses are passed through unchanged as JSON. No async/outbox path exists in IntegrationsApi. The only async caller is the unwired modular Workflows (`ProcessDispatches.cs`), and it is incompatible.
   - `IDataAdapter` in Connectors.Json is a separate, unused sketch. A real definition/driver SDK (`IntegrationDefinition`/`OperationDefinition`/driver) exists only on branch `feature/logo-b2b-v2`.
   - Builders also has its own HTTP connector system for workflows (`Services/ConnectorExecutionService.cs`).
2. **Logo** [V]:
   - On master, `LogoUnityConnector` implements the Logo **Unity/REST** auth flow (`/api/v1/token`, firm number) and generic path calls. Paths come from tenant config, and no Logo tables or endpoints are hard-coded.
   - `logo.sqlserver` runs tenant-authored read-only SQL. `LG_*` names appear only as catalog hints (`canonical-models.v1.json:9-13`).
   - `UppaFederation.Integrations.Logo` is an unwired WeatherForecast template.
   - On the branch, `logo-b2b@1.0` targets the MaliAdaptör HTTP API (`api/customers`, `api/products`, `api/orders` = **sales** orders, `api/bank-fiches`, `api/current-fiches`, `api/shipping-addresses`, `api/brands`, `api/currencies`, `api/price-cards`). It has **no purchase-order, stock or material-card operation**, which is relevant to Phase 1 (Purchasing).
3. **Mapping / transformation / record mapping / ownership** [V]:
   - Field mapping (`TenantTableMapping` → canonical entity/field) and value mapping (`{"valueMap":{}}`) exist with CRUD and preview (`TenantConfigurationsEndpoints.cs:165-262`, `CanonicalModelsV1.cs:186-198`). They are **never applied at runtime** to connector results.
   - The catalog is system-wide v1 with only `material` and `supplier`.
   - Record mapping (external ID ↔ platform ID), data ownership / system of record and conflict handling are absent. Error handling is HTTP-status mapping plus idempotency keys and ETag checks (`ConfiguredConnectors.cs:55-56`, `LogoUnityConnector.cs:90-145,177-181`).
4. **Standard operations vs ERP-specific calls** [V]:
   - No standard operation set (query material, account or stock; create/query PO) is defined in code. Operation ids are free-form per tenant config, and on the branch they are Logo-specific ids such as `customers.list`.
   - Apps do not call IntegrationsApi at all today: there is no client call to `/invoke` or `/connectors/configured` in `Clients/`, and the Purchasing template has no connector linkage.
   - If an app did call it, it would target a tenant connector id plus an ERP-shaped operation and payload directly. There is no canonical request/response translation in between.
5. **Connectors.Json** [V]: a 50-line JSON projection adapter (`sourcePath → targetField`) exposed anonymously at `GET /api/v1/connectors` and `POST /api/v1/integrations/json/map`. It is a proof-of-concept of an adapter manifest (`ConnectorManifestV1`), not a connector to an external system.
6. **Business Vocabulary** [V]:
   - It is a versioned system release plus a tenant overlay (concepts with synonyms, example questions, canonical field refs and a constrained rule/calculation AST), persisted and served by Builders under `/api/v1/business-vocabulary/*` with a UI. It is wired and running.
   - The consumers are three AI prompt builders, which add a lexically selected slice as grounding JSON.
   - Rules and calculations are not executed and not linked to the Formula Engine or Business Rules.
   - There is a probable key mismatch: canonical keys vs app object keys [I].
7. **AI** [V]:
   - It runs in Builders only, through `AiInferenceService`, using local Ollama (qwen3) or an OpenAI-compatible HTTPS endpoint governed by per-tenant or per-user policy, quotas and usage metering.
   - Authorization and tenant isolation for AI data access are **enforced by the platform**: an authorized catalog, server-side validation of LLM output and server-side query execution with object, field and record grants. This is not left to the model.
   - Audit covers usage metadata and accepted proposals only. It does not record which data the AI read, and the published-runtime assistant and MCP reads have no persisted audit.
   - There is no AI path to ERP or integration data.
8. **IntegrationsApi.Tests** [V]: no sources on master and not in the master `.slnx`. The branch suite (around 65 test methods, "116 tests") covers only the Logo B2B definition, driver, URL guard, parameter validation, error mapping and the invoke endpoint. Master's Logo Unity, REST and SQL transports and the canonical mapper have **no tests**.

### AGENTS.md corrections
- Line 29: Logo is not in `api-services.json` at all; there is no `enabled` flag.
- Line 15: IntegrationsApi.Tests is a build-output-only folder on master; its sources are on `feature/logo-b2b-v2`.
