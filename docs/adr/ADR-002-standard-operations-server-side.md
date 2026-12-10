---
title: ADR-002 Standard operations invoked server-side through the integration layer
status: proposed         # proposed | accepted | superseded by ADR-NNN
date: 2026-12-08 (updated 2026-12-10: MaliAdaptör)
deciders: TBD
code_snapshot: api master ff0cbee; branch feature/logo-b2b-v2 6532d1d (not merged)
requirements: [CM-04, CM-05, CM-06, CM-08, CM-09, CM-10, CM-11, CM-12, CM-13, CM-21, PV-07, PV-08, PV-09, SL-13, SL-15, MVP-10, MVP-11, MVP-12]
related: [ADR-001, ../design/canonical-model.md]
---

# ADR-002 Standard operations invoked server-side through the integration layer

**Proposal:** apps work with ERPs only through **standard operations** — ERP-independent contracts such as `purchaseOrder.create` — defined in the canonical catalog. Each ERP adapter implements them with its own mappings. Builders calls them **server-side**; the browser never calls IntegrationsApi and never sees ERP credentials.

## Context

CM-12 and CM-13 require platform-level operations (query material, query account, query stock, create/query purchase order) that apps use regardless of the ERP. PV-09 requires a new ERP integration to work for every app.

Today (`I/` = `Api/UppaFederation.IntegrationsApi/`, `B/` = `Api/UppaFederation.Builders/`):

- Operations are free-form per tenant and app in `TenantIntegrationConfiguration.ConfigurationJson.operations`; ids and payloads are ERP-shaped (`B/Data/Entities/TenantIntegrationConfiguration.cs`).
- The caller invokes `POST /api/v1/integrations/{connectorId}/{operationId}/invoke` with its own JWT. IntegrationsApi forwards that JWT to Builders and receives **decrypted credentials** back (`I/ConfiguredConnectors.cs:25-117`; `B/Endpoints/TenantConfigurationsEndpoints.cs:83-125,315-326`) — [KI-02](../status/known-issues.md). On `master` the invoke returns 401 for everyone ([KI-22](../status/known-issues.md)).
- Field and value mappings are stored and previewed but never applied (`B/Endpoints/TenantConfigurationsEndpoints.cs:165-273`).
- No app or client calls IntegrationsApi. Builders runs a separate HTTP connector system for workflow nodes (`B/Services/ConnectorExecutionService.cs`).
- Branch `feature/logo-b2b-v2` adds an adapter SDK (`IntegrationDefinition`, `OperationDefinition` with Read/Write kind, `ExternalIdFields`, paging, incremental), drivers, an internal key between IntegrationsApi and Builders, and tests. Its Logo definition (`logo-b2b@1.0`) targets the **MaliAdaptör** HTTP API.
- The MVP scope (MVP-10 to MVP-12) reads Logo with SQL and writes purchase orders with REST. **Decided 2026-12-10:** MaliAdaptör already does both, so Uppa uses MaliAdaptör as its Logo path and deploys it at the customer.

## Decision

1. **Standard operation contract.** Defined in the canonical catalog, versioned with it: key `<entity>.<verb>`, kind `read`/`write`, input schema and output schema in canonical terms, paging and incremental flags, and for writes a mandatory idempotency key. Phase 1 set: `material.query`, `material.get`, `supplier.query`, `stockBalance.query`, `purchaseOrder.create`, `purchaseOrder.get`, `purchaseOrder.query`.
2. **Adapters implement contracts.** An adapter, built on the branch SDK, declares for each standard operation it supports: the ERP operation, the request mapping (canonical → ERP) and the response mapping (ERP → canonical). **Default mappings ship with the adapter** (e.g. Logo `LG_ITEMS.CODE` → `material.code`); a tenant overrides only what differs, at the level of its ERP connection.
   - **Logo:** the adapter is the branch's `logo-b2b` definition over the MaliAdaptör HTTP API. MaliAdaptör reads Logo with SQL and writes with REST; Uppa never touches Logo tables. The adapter definition pins the MaliAdaptör API version it was tested against, so a new MaliAdaptör version is adopted deliberately, with contract tests.
3. **Connections are per tenant, not per app.** A tenant's ERP connection selects one adapter and is reused by every app (CM-10). This replaces today's per-app `TenantIntegrationConfiguration` scope.
4. **One canonical invoke API** in IntegrationsApi: `POST /api/v1/operations/{operationKey}/invoke`. It resolves the tenant's connection, maps the request, calls the driver, maps the response, and returns canonical records with **external references** (CM-06) and **per-record mapping errors** (CM-09).
5. **Server-side callers only.** Builders calls standard operations from workflow nodes, rule actions, sync jobs and lookups of ERP-mastered shared entities (ADR-001). The browser does not call IntegrationsApi; the public `/integrations/*` gateway route is limited to admin and test endpoints.
6. **Identity and authorization.**
   - Builders authorizes the user for the operation first (app permission to execute it; SL-13's action dimension).
   - Builders → IntegrationsApi uses a service credential (the branch's internal key now; client credentials or mTLS later) and passes the user context: tenant, user, app, request id.
   - IntegrationsApi fetches ERP credentials from Builders only over that internal channel. The user-facing credentials endpoint is closed (fixes KI-02).
7. **Data ownership drives direction.** Each canonical entity declares its master (`erp` or `platform`) and sync direction (CM-08). Confirmed for Phase 1: material and account mastered in Logo and pulled; purchase requests mastered in the platform; purchase orders created in the platform and pushed to Logo. Writes to ERP-mastered entities happen only through write operations; scheduled incremental pulls use `read` operations with the incremental flag.
8. **Every call is recorded**: operation, tenant, user, app, connection, outcome, duration, record count, request id — the hook for metering and the audit SL-15 asks for.
9. **Free-form tenant operations remain** for custom integrations, but app templates may not use them: a design-time check rejects bindings to ERP-specific fields or free-form operations (CM-11).
10. Builders' own HTTP connector system stays for generic webhooks and HTTP calls, not for ERP operations. Whether to merge the connector systems is ADR-003.

```mermaid
sequenceDiagram
  participant App as Builders runtime<br/>(workflow / rule / sync)
  participant Int as IntegrationsApi
  participant Cfg as Builders internal config API
  participant ERP as ERP (Logo / mock)
  App->>App: authorize user for purchaseOrder.create
  App->>Int: POST /operations/purchaseOrder.create/invoke<br/>canonical payload · service credential · user context · idempotency key
  Int->>Cfg: tenant connection + credentials (internal channel)
  Int->>Int: map canonical → ERP (adapter defaults + tenant overrides)
  Int->>ERP: ERP-specific call
  ERP-->>Int: ERP response
  Int->>Int: map ERP → canonical, collect errors
  Int-->>App: canonical result + external references + errors
  App->>App: store external reference, update record
```

## Consequences

**Positive**
- Apps never depend on an ERP's fields or calls (PV-07, CM-11, CM-13); a new ERP is a new adapter plus mappings (PV-09).
- Closes the credential exposure (KI-02) by design, not by patch.
- One choke point for mapping, errors, idempotency, audit and metering.
- ERP independence can be proven with a mock adapter and contract tests (CM-21).

**Negative / cost**
- Requires merging `feature/logo-b2b-v2` first, and building a mapping engine in IntegrationsApi (both directions, transformations, relationship resolution).
- An extra synchronous hop: today's 4 s client timeouts (`I/Program.cs:67-74`) are too short for ERP writes and need per-operation timeouts plus clear handling of ambiguous outcomes.
- Operation schemas must be expressible in the catalog (a schema format to choose).
- The MaliAdaptör definition on the branch covers customers, products with stock, sales orders and financial documents, but **not the purchase side** (suppliers, services, units, warehouses, purchase orders, purchase invoices). Phase 1 depends on MaliAdaptör exposing these (Q-T4).
- **SaaS reachability:** MaliAdaptör runs at the customer, so in SaaS the platform must reach it from outside — a public HTTPS endpoint, a tunnel or VPN, or an agent that connects out. The outbound guard blocks private networks in SaaS by design (`AllowPrivateNetworks`, `feature/logo-b2b-v2:Api/UppaFederation.IntegrationsApi/Drivers/OutboundUrlGuard.cs:17-22`); on-premise (MVP-02) it is switched on. Q-T7.
- **Vendor dependency:** MaliAdaptör's API contract, versioning and licensing for customer deployment become part of the platform's supply chain. Q-T8.

Size: **M** for contracts + invoke API, **M–L** with the Logo Purchasing operations.

## Alternatives considered

| Option | For | Against |
|---|---|---|
| **A. Server-side standard operations through IntegrationsApi** (this decision) | ERP independence; secure; reusable from workflows, rules and sync | Extra hop; mapping engine to build |
| B. Keep today's model: the client calls IntegrationsApi with the user JWT and free-form operations | Already exists | ERP-shaped calls in apps (violates CM-11, CM-13); credentials flow to user-reachable endpoints; unusable from server-side workflows |
| C. Builders calls ERPs directly with drivers inside Builders | One hop less | Grows the Builders monolith; ERP credentials and network access inside the main runtime; harder to scale and isolate |
| D. Free-form operations plus a mapping layer, no standard contracts | Flexible | No stable contract per entity; every app still knows tenant-specific operation ids; fails CM-12 |

## Verification

- The Purchasing app creates a purchase order through `purchaseOrder.create` against Logo and against the mock ERP adapter with no app change (CM-21).
- No endpoint reachable with a user token returns ERP credentials.
- A mapping error on one record returns a reason and does not fail silently.
- Every invoke produces a record with tenant, user, operation and outcome.

## Open questions

- **Q-T2:** Merge timeline for `feature/logo-b2b-v2`; ADR-003 on one connector framework.
- **Q-T4:** Does the MaliAdaptör API expose the purchase side (suppliers, services, units, warehouses, purchase orders, purchase invoices) and an idempotent order create (MVP-11, MVP-12)? Update: the few missing purchase operations are being added in parallel by the team lead (2026-12-10); the integration through MaliAdaptör is otherwise largely ready.
- **Q-T7:** In SaaS, how does the platform reach a customer-hosted MaliAdaptör: public HTTPS endpoint, tunnel/VPN, or an outbound-connecting agent? Proposal (2026-12-10): an outbound-connecting integration agent — [deployment models §10](../architecture/deployment-models.md#10-hybrid-integration-agent-for-saas-customers-adr-007-candidate), ADR-007 candidate.
- **Q-T8:** Who owns MaliAdaptör's API contract and versions, and under what license is it deployed at customers?
- **Q-T6:** Service identity beyond the internal key (client credentials, mTLS) and how user context is signed.
- Schema format for operation contracts (JSON Schema vs the catalog's own field model).
