---
title: Canonical Model and ERP-Independent Operations — Design
status: draft
owner: TBD
last_verified: 2026-12-08
code_snapshot:
  api: master 5aa9099 (2026-12-08)
  branch_in_flight: feature/logo-b2b-v2 (6532d1d 2026-12-08) — not merged
sources:
  - confluence: 3768321 (v1)   # 02. Canonical Model – İhtiyaç Analizi
  - confluence: 1703937 (v2)   # 01. Ürün Vizyonumuz ve Hedefimiz
  - inventory: ../_work/inventory/integration-knowledge-ai.md, builder-runtime.md
requirements: [CM-01, CM-02, CM-03, CM-04, CM-05, CM-06, CM-07, CM-08, CM-09, CM-10, CM-11, CM-12, CM-13, CM-14, CM-15, CM-16, CM-17, CM-18, CM-19, CM-20, CM-21, PV-04, PV-06, PV-07, PV-08, PV-09, PV-10]
---

# Canonical Model and ERP-Independent Operations — Design

**Where we stand:** the code has the *pieces* of a canonical model — a versioned catalog, stored field and value mappings, a mapper, tenant ERP connections and a Logo transport — but **no app uses them**. App entities belong to one app and are copied by templates, mappings are never applied at runtime, there are no standard operations, and the Purchasing template has no ERP link. The architecture does not block the target; the largest change is in Builders' metadata model (shared entities), not in the integration layer.

**Proposed Phase 1 shape:** tenant-wide *shared entities* generated from the canonical catalog, apps bound to them, a small set of standard Purchasing operations invoked server-side, a runtime mapping engine, external record references, and a mock ERP adapter that proves ERP independence. Built on the adapter SDK from branch `feature/logo-b2b-v2`.

## Requirements covered

All CM requirements ([../requirements/canonical-model.md](../requirements/canonical-model.md)) and PV-04, PV-06 to PV-10. Status per requirement is in [Gap](#gap).

## Current state

Facts from `master` unless marked **(branch)**. Paths relative to `code/`; `B/` = `Api/UppaFederation.Builders/`, `I/` = `Api/UppaFederation.IntegrationsApi/`.

### Canonical catalog

- Seed `Api/UppaFederation.Integrations.Contracts/canonical-models.v1.json` defines **two entities**: `material` (code, name, type, baseUnit, group) and `supplier` (code, name, email, phone, taxNumber, currency, paymentTerms, active). No account/customer, unit, warehouse, stock, purchase request or purchase order.
- `material` fields carry `providerFieldHints` for providers `logo.sqlserver` (`LG_ITEMS.*`, `LG_UNITSETL.CODE`) and `sap.business-one` (`MARA.*`, `MAKT.MAKTX`). The Builder mapping UI shows them as a "common source name"; the mapper never uses them.
- Model types: `CanonicalEntityV1`, `CanonicalFieldV1` (dataType `string|number|integer|boolean|date`), `CanonicalFieldMapV1` (`Api/UppaFederation.Integrations.Contracts/CanonicalModelsV1.cs:87-93`). No relationships between entities, no keys, no compatibility rules.
- Persisted as **system-wide** draft/published versions in `builders.CanonicalModelCatalogVersion` with a SystemAdmin API `/api/v1/canonical-model-catalog/*` and a Builder UI page (`B/Endpoints/CanonicalModelCatalogEndpoints.cs`, `B/Services/CanonicalModelCatalogStore.cs`). No tenant overlay.

### App data model

- App entities are `BuilderObject` + `BuilderField`, **owned by one app**: key unique per tenant + app + key (`B/Data/BuilderDbContext.cs:320`). Lookups must stay inside the same app (`B/Services/FormRuntimeService.cs:55-69`). Templates copy definitions into each new app.
- Records are JSONB documents in `builders_runtime.Records` (`B/Data/TenantRuntimeDbContext.cs`).
- **Canonical entities are not linked to `BuilderObject`/`BuilderField`.** The built-in Purchasing template (`B/Data/BuiltInPurchaseTemplate.cs`) defines 20 app objects — `products`, `suppliers`, `product-vendors`, `purchase-requests`, `request-lines`, `approval-tasks`, `purchase-orders`, `purchase-order-lines`, `goods-receipts`, `goods-receipt-lines`, `quote-requests`, `supplier-quotes`, `supplier-quote-lines`, `supplier-selections`, `invoices`, `invoice-match-results`, `departments`, `employees`, `employee-absences`, `approval-delegations` — with no ERP, connector or canonical link; the only trace is a free-text `erp-document-reference` field on purchase orders and goods receipts.

### ERP connections and mappings

- Tenant ERP connection = `TenantIntegrationConfiguration`, **per tenant and per app** (`TenantId, ApplicationId, Name` unique), `ProviderKey`, encrypted credentials, and `ConfigurationJson.operations` (`B/Data/Entities/TenantIntegrationConfiguration.cs`).
- Field mapping = `TenantTableMapping` (`SourceFieldName` → `CanonicalEntityKey`/`CanonicalFieldKey`, `CanonicalModelVersion`, `TransformationJson`) with CRUD and a preview endpoint (`B/Endpoints/TenantConfigurationsEndpoints.cs:165-273`).
- Mapper `CanonicalRecordMapperV1.Preview`: dotted source paths, required checks, type coercion, value transformation only as `{"valueMap":{…}}` (`Api/UppaFederation.Integrations.Contracts/CanonicalModelsV1.cs:95-219`). **Preview only; nothing applies mappings at runtime.**
- No record mapping (external IDs), no data ownership, no relationship mapping, no sync job.

### Integration runtime

- `integrations-service` (IntegrationsApi) invokes `POST /api/v1/integrations/{connectorId}/{operationId}/invoke`. It fetches the connection and **decrypted credentials from Builders with the caller's JWT**, then runs one of four transports: Logo Unity REST, generic REST, read-only PostgreSQL SQL, read-only SQL Server SQL (`I/ConfiguredConnectors.cs:25-117`, `I/LogoUnityConnector.cs`). Synchronous; responses pass through as ERP-shaped JSON.
- Provider registry maps SAP, Netsis, Canias and Workcube to the generic REST transport; no ERP-specific logic (`I/Program.cs:52-60`).
- Operation ids are free-form per tenant (`ConfigurationJson.operations`); no standard operation set.
- **No app or client calls IntegrationsApi today.** On master the invoke endpoint returns 401 for everyone ([KI-22](../status/known-issues.md)), and the credentials endpoint is exposed to end-user tokens ([KI-02](../status/known-issues.md)).
- Builders has a **second, separate** HTTP connector system for workflow nodes and scheduled jobs (`B/Services/ConnectorExecutionService.cs`); it does not use canonical entities or mappings.
- `Connectors.Json` (`IDataAdapter`) and `Execution.Contracts.MapRequestV1` are a third, unused mapping sketch.

### In flight on branch `feature/logo-b2b-v2` (not merged)

- **Adapter SDK:** `IntegrationDefinition`, `OperationDefinition` (`Kind` Read/Write, `ExternalIdFields`, `SupportsPaging`, `SupportsIncremental`, `FieldSchema.LogoTerm`), drivers, `OutboundUrlGuard`, `ParameterValidator`, definition endpoints (`I/Definitions/*`, `I/Drivers/*`, `I/Endpoints/DefinitionEndpoints.cs`).
- `logo-b2b@1.0`: 18 operations against the Logo MaliAdaptör HTTP API — customers, products, **sales** orders, bank and current-account documents, shipping addresses, brands, currencies, price cards. **No purchase-order operation**; `products.list/get` return material-card fields and an available `Stock` figure (on-hand minus reserved).
- Fixes KI-02 (internal key between IntegrationsApi and Builders) and KI-22; about 65 test methods with a fake Builders runtime.
- **Decision 2026-12-10:** this MaliAdaptör-based path is the Phase 1 Logo integration. MaliAdaptör reads Logo with SQL and writes with REST, and is deployed at the customer; Uppa talks only to its HTTP API (see [ADR-002](../adr/ADR-002-standard-operations-server-side.md)).

### Related: Business Vocabulary

Vocabulary concepts reference **canonical** keys, but the AI filter compares them with **app object** keys (`B/Services/BusinessVocabularyStore.cs:19-22`). Without a binding from app objects to canonical entities, concepts on `material.*` / `supplier.*` are likely dropped from AI prompts. Binding apps to canonical entities (below) fixes this too.

## Answers to the source's assessment questions (§4)

| # | Question | Answer |
|---|---|---|
| 1 | Is the current infrastructure suitable for the Canonical Model? | **Partly.** Catalog versioning, mapping storage, a mapper, tenant connections and a Logo transport exist and can be extended. What is missing is the core: apps bound to canonical entities, standard operations, and mappings applied at runtime. Nothing in the architecture blocks these. |
| 2 | Can it be introduced without extensive changes to the integration infrastructure? | **Yes, mostly additive** — if we build on the branch's adapter SDK: add standard operation contracts, a mapping step around each invoke, external references, and move credential retrieval to an internal channel. The larger change is in Builders, not in IntegrationsApi. |
| 3 | Can common data and operation definitions be used independently across apps? | **Not today.** Entities are per app and templates copy them. This needs a new concept in Builders: tenant-wide shared entities that several apps bind to ([ADR-001](../adr/ADR-001-tenant-wide-shared-entities.md), proposed). |
| 4 | Can new ERPs be added without changing apps? | **Not today** (no app uses integrations; operations are ERP-shaped). **Yes in the target:** apps call standard operations; a new ERP is a new adapter + mappings. |
| 5 | What architectural changes does Phase 1 need? | The epics in [Gap](#gap): canonical catalog for Purchasing, shared entities and app binding, standard operations, runtime mapping, external references and ownership, adapter SDK merge with Logo Purchasing operations, mock ERP, security fixes. |
| 6 | Impact on the plan and pilot date? | Rough sizes are in the gap table. The schedule impact is for the team to judge; shared entities (L) and Logo Purchasing operations (depends on Q-T4) drive it. |

## Target design

```mermaid
flowchart TB
  subgraph Apps["Apps (Purchasing, CRM, Technical Service)"]
    AO["App objects<br/>bound to shared entities<br/>+ app-specific related objects"]
  end
  subgraph Builders
    SE["Shared entities (tenant-wide)<br/>generated from canonical catalog"]
    REC[("Records + External references")]
    OPC["Standard operation client<br/>(workflow nodes, rules, sync jobs)"]
  end
  subgraph Integration["Integration layer (IntegrationsApi)"]
    OP["Standard operations API<br/>canonical request/response"]
    MAP["Mapping engine<br/>fields · values · relations · errors"]
    AD["Adapter definitions<br/>(branch SDK)"]
  end
  AO --> SE --> REC
  OPC --> OP --> MAP --> AD
  AD --> LOGO[(Logo)]
  AD --> MOCK[(Mock ERP<br/>Phase 1 proof)]
  AD -.later.-> SAP[(SAP / Canias)]
  CAT["Canonical catalog<br/>(versioned, system-wide)"] -.generates.-> SE
  CAT -.contracts.-> OP
```

### 1. Canonical catalog v2

- Extend `CanonicalEntityV1` with a **primary key**, **relationships** (e.g. `purchaseOrderLine.material → material`), enumerations for coded values (e.g. material type, status) and per-field compatibility metadata.
- Keep the catalog system-wide and versioned (draft → publish, as today). Publishing a new version runs a **compatibility check** against the previous one: additions pass; rename, type change, removal or a new required field are breaking and need an explicit migration (CM-20).
- Phase 1 entities (Q-CM-4, widened 2026-12-10 with [MVP-13](../requirements/mvp-scope.md#mvp-13--canonical-business-model)): `supplier` (account, vendor role), `material`, `service`, `purchaseRequest` + lines, `quote` + lines, `purchaseOrder` + lines, `goodsReceipt` (goods and service receipt) + lines, `purchaseInvoice` + lines, plus `unit`, `warehouse`, `company` and `budget`. More entities come in later phases. Also proposed, because the standard operations need them: `stockBalance` (on-hand and reserved per material and warehouse) and `materialGroup` (or a coded field on `material`).
- Field names stay neutral (CM-02); ERP names live only in adapter mappings. Retire `providerFieldHints` from the catalog or move them into adapter default mappings.

### 2. Shared entities and app binding — [ADR-001](../adr/ADR-001-tenant-wide-shared-entities.md) (proposed)

The decision with the most impact. Options:

| Option | How | For | Against |
|---|---|---|---|
| **A. Tenant-wide shared entities (proposed)** | Each tenant gets one set of shared `BuilderObject`s generated from the published catalog version, not owned by any app. Apps bind to them; lookups into shared entities are allowed from any app. Records stored once. | Meets CM-01, PV-04, PV-06 directly; one material list for all apps; vocabulary keys line up. | Changes the ownership model (`ApplicationId` becomes optional for shared objects), app-level permissions and templates. Largest effort. |
| B. Canonical binding on app objects | App objects stay per app but declare `canonicalEntityKey` and field bindings; data stays per app. | Smaller change. | Data duplicated across apps; does not meet CM-01 ("one definition"). |
| C. Virtual canonical entities | Apps read canonical entities live through the integration layer; no local storage. | No sync. | Every screen depends on ERP latency and availability; no offline history (CM-16). |

Under option A:
- **Common fields** come from the catalog and are read-only in app designers (CM-02, CM-17).
- **App-specific fields** live in a related app object with a 1:1 link to the shared entity (CM-18). Example: Technical Service adds `materialServiceInfo` (warranty period, maintenance interval) linked to `material`.
- **Customer-specific fields** are a tenant overlay on the shared entity, invisible to other tenants (CM-19; Phase 1, confirmed).
- **Templates** bind to shared entities by canonical key instead of copying definitions. The Purchasing template's `products` and `suppliers` become bindings to `material` and `supplier`.
- **Permissions:** shared entities need tenant-level grants, plus per-app grants for app users (open question Q-T5).

### 3. Standard operations — [ADR-002](../adr/ADR-002-standard-operations-server-side.md) (proposed)

- Each standard operation is a catalog contract: key, kind (read/write), canonical input and output schema. Phase 1 set (CM-12): `material.query`, `material.get`, `supplier.query`, `stockBalance.query`, `purchaseOrder.create`, `purchaseOrder.get`, `purchaseOrder.query`.
- An **adapter** (branch SDK `IntegrationDefinition`) declares which standard operations it implements and, for each, the ERP operation, request mapping and response mapping. Tenants select an adapter per ERP connection.
- New endpoint in IntegrationsApi: `POST /api/v1/operations/{operationKey}/invoke` with a canonical payload. It resolves the tenant's active connection, maps the request canonical → ERP, invokes the driver, maps the response ERP → canonical, and returns canonical data with external references.
- **Called server-side**, from Builders workflow nodes, rules and sync jobs, with a service identity and the user context passed along — not from the browser. Credentials move over the internal channel (branch fix for KI-02). The existing per-tenant free-form operations remain for advanced integrations but are not used by app templates.
- A **design-time check** in Builders rejects app designs that bind to ERP-specific fields or free-form ERP operations (CM-11).

### 4. Mapping engine

- Reuse `CanonicalRecordMapperV1` as the response mapper; add the reverse direction for requests.
- Transformation types beyond `valueMap`: format (dates, decimals), type conversion, unit conversion, constant/default, and **relationship resolution** through external references (e.g. Logo unit code → platform `unit` record) (CM-05, CM-07).
- **Default mappings ship with each adapter** (e.g. Logo Tiger → `material`); tenants override only what differs. This is where `LG_ITEMS.CODE` ↔ `material.code` lives.
- Mappings scoped to the **tenant's ERP connection**, not to one app (today `TenantIntegrationConfiguration` is per app), so every app reuses them (CM-10).
- Errors: each mapped record returns field-level errors; write operations fail with a reason; sync jobs put unmappable records into a visible error list instead of dropping them (CM-09).

### 5. External references, ownership and sync

- New table `builders_runtime.ExternalReferences`: tenant, record id, connection id, source system, **company** (the ERP firm the record belongs to — MVP-10, MVP-13), external key, last synced at, content hash. Records of two companies never share a reference. One record can hold references to several ERPs over time — the key to keeping history across an ERP change (CM-06, CM-16).
- Ownership declared per canonical entity and tenant connection: master (`erp` | `platform`), direction (`pull` | `push` | `both`), mode (`on-demand` | `scheduled incremental` using `SupportsIncremental`) (CM-08). Phase 1 ownership — confirmed rows from Q-CM-3 (2026-12-08), the rest proposed:

  | Entity | Master | Direction | Mode | State |
  |---|---|---|---|---|
  | material, supplier (account) | Logo | pull | scheduled incremental + on-demand refresh | confirmed |
  | purchaseRequest | platform | — | — | confirmed |
  | purchaseOrder | created in the platform, pushed to Logo | push on approval | event | confirmed |
  | purchaseOrder status after push | Logo | pull | on-demand | proposed (MVP-10 also reads purchase orders) |
  | unit, warehouse, service, company | Logo | pull | scheduled incremental | proposed (MVP-10 reads them) |
  | purchaseInvoice | Logo | pull | scheduled incremental | proposed (MVP-10 reads them) |
  | quote, goodsReceipt | platform | — | — | proposed |
  | stockBalance | Logo | pull | on-demand | proposed |
  | budget | platform | — | — | confirmed |

- Scheduled pulls run on the existing Hangfire scheduler in Builders.

### 6. ERP change

- Preserved automatically: app objects (bound only to canonical entities), records and history, workflows, ERP-independent rules (CM-14).
- Adapted: the tenant selects the new adapter, reviews default mappings and runs an initial pull that **matches** existing records by business key (e.g. material code) and adds new external references next to the old ones (CM-15, CM-16). Phase 1 only builds the foundation; no migration tooling.

### 7. Proving ERP independence in Phase 1 (CM-21)

- Product confirmed a mock adapter is an acceptable proof (Q-CM-2). Build a **mock ERP adapter** with a deliberately different schema and value codes (e.g. SAP-like field names, `A/P` status, different unit codes), backed by a test database.
- Contract tests run the Purchasing standard operations against the Logo adapter and the mock adapter and assert identical canonical results, with no app change. Reuse the branch test harness (`IntegrationsApiFactory`, fake Builders runtime).

## Gap

Status today: **exists** · **partial** · **missing**. Sizes are rough (S ≤ 1 week, M 1–3 weeks, L > 3 weeks for one developer) and only for comparison.

| Gap | Requirements | Today | What is missing | Size | Suggested epic |
|---|---|---|---|---|---|
| G-CM-01 | CM-01, CM-03, CM-18, PV-04, PV-06 | missing | Tenant-wide shared entities, app binding, cross-app lookups, template binding instead of copying | L | E2 Shared entities |
| G-CM-02 | CM-02, CM-17, CM-20 | partial | Catalog v2: Purchasing entities, keys, relationships, enumerations, compatibility check on publish | M | E1 Canonical catalog v2 |
| G-CM-03 | CM-12, CM-13 | missing | Standard operation contracts and a canonical invoke API, called server-side | M | E3 Standard operations |
| G-CM-04 | CM-13, PV-09 | partial (branch) | Merge the adapter SDK; extend the MaliAdaptör definition with the purchase side: suppliers, services, units, warehouses, company, purchase orders (read, create), purchase invoices; verify duplicate prevention (see Q-T4) | M–L | E4 Adapter SDK + Logo via MaliAdaptör |
| G-CM-05 | CM-04, CM-05, CM-07, CM-09 | partial | Runtime mapping in both directions, more transformation types, relationship resolution, error reporting | M | E5 Mapping engine |
| G-CM-06 | CM-10 | partial | Connections and mappings scoped to the tenant, not to one app; adapter default mappings | S–M | E5 Mapping engine |
| G-CM-07 | CM-06, CM-08, CM-16 | missing | External references, ownership configuration, scheduled incremental pull | M | E6 Record mapping and sync |
| G-CM-08 | CM-11 | missing | Design-time check against ERP-specific fields and free-form operations in app designs | S | E3 Standard operations |
| G-CM-09 | CM-14, CM-15 | missing | Foundation only in P1: adapter switch per connection + record matching by business key | S (P1) | E6 Record mapping and sync |
| G-CM-10 | CM-21 | missing | Mock ERP adapter and contract test suite | S–M | E7 ERP independence proof |
| G-CM-11 | CM-19 | missing | Tenant overlay for customer-specific fields (Phase 1) | M | E2 Shared entities |
| G-CM-12 | — (prerequisite) | broken | Fix KI-02 credential exposure and KI-22 invoke 401 (both fixed on branch) | S | E4 Adapter SDK + Logo Purchasing |
| G-CM-13 | SL-08 link | broken | Vocabulary concepts reference canonical keys that app objects do not use | S | E2 Shared entities |

## Phased plan

1. **Prerequisites:** merge `feature/logo-b2b-v2` (fixes KI-02, KI-22, brings the SDK and tests); decide [ADR-001](../adr/ADR-001-tenant-wide-shared-entities.md) and [ADR-002](../adr/ADR-002-standard-operations-server-side.md).
2. **Foundation:** catalog v2 for Purchasing (E1); shared entities and binding for `material` and `supplier` first, with tenant extension fields (E2).
3. **Operations:** standard operation contracts and invoke API (E3); mapping engine with Logo default mappings (E5); Logo Purchasing operations (E4).
4. **Sync and proof:** external references and scheduled pull (E6); mock ERP and contract tests (E7).
5. **Purchasing app:** rebind the `purchase-starter` template to shared entities and standard operations; PO creation pushes to Logo on approval.

Later: real SAP/Canias adapters, migration tooling for an ERP change, more canonical entities.

## Open questions for product

Answered 2026-12-08: **Q-CM-1** yes (customer-specific fields are Phase 1), **Q-CM-2** yes (mock ERP is an acceptable proof), **Q-CM-3** ownership as in §5, **Q-CM-4** entities as in §1, **Q-CM-6** budget is mastered in the platform. Still open:

- **Q-CM-5:** Should master data pulled from the ERP be editable in the platform, and if so, pushed back to the ERP? (Affects direction `both` and conflict handling.)

## Open technical questions

- **Q-T1:** Store shared-entity records in the generic `Records` JSONB table or in typed tables? Typed tables would fix the in-memory query limit ([KI-43](../status/known-issues.md)) for high-volume master data.
- **Q-T2:** Merge timeline for `feature/logo-b2b-v2`, and should its SDK replace `Connectors.Json` and Builders' separate HTTP connectors (one connector framework)? ADR-003 candidate.
- **Q-T3:** One mapper: consolidate `CanonicalRecordMapperV1`, `Connectors.Json` and `Execution.Contracts.MapRequestV1`.
- **Q-T4:** Decided 2026-12-10: Logo goes through MaliAdaptör (SQL read, REST write inside MaliAdaptör). Open: does MaliAdaptör's HTTP API already expose the purchase side (suppliers, services, units, warehouses, purchase orders, purchase invoices) and an idempotent order create? The branch definition has none of these yet; the few missing purchase operations are being added in parallel by the team lead (2026-12-10); the integration through MaliAdaptör is otherwise largely ready.
- **Q-T5:** Permission model for shared entities: tenant-level grants vs per-app grants for app users.
- **Q-T6:** Service identity and user-context propagation for server-side operation calls (today IntegrationsApi forwards the end-user JWT).
