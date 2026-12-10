---
title: ADR-001 Tenant-wide shared entities generated from the canonical catalog
status: proposed         # proposed | accepted | superseded by ADR-NNN
date: 2026-12-08
deciders: TBD
code_snapshot: api master ff0cbee
requirements: [CM-01, CM-02, CM-03, CM-17, CM-18, CM-19, CM-20, PV-04, PV-06, SL-08]
related: [ADR-002, ../design/canonical-model.md]
---

# ADR-001 Tenant-wide shared entities generated from the canonical catalog

**Proposal:** each tenant gets one set of *shared entities* — data objects generated from the published canonical catalog and owned by no single app. Apps bind to them instead of defining their own copies. App-specific data lives in app objects linked to the shared entity.

## Context

The product needs one definition of a business entity (e.g. material) that Purchasing, Inventory, Production and Technical Service all use (CM-01, PV-04, PV-06). The ERP mapping of ADR-002 needs the same stable target.

Today (paths relative to `Api/UppaFederation.Builders/`):

- An app's data object is a `BuilderObject` + `BuilderField`, unique per **tenant + app + key** (`Data/BuilderDbContext.cs:320`). Lookups must point inside the same app (`Services/FormRuntimeService.cs:55-69`).
- Templates copy object definitions into each new app. The Purchasing template defines its own `products` and `suppliers` objects (`Data/BuiltInPurchaseTemplate.cs`).
- Records are JSONB rows in `builders_runtime.Records`, keyed by object id (`Data/TenantRuntimeDbContext.cs`).
- The canonical catalog (`material`, `supplier` in the seed; system-wide, versioned) is **not linked** to any `BuilderObject` (`Api/UppaFederation.Integrations.Contracts/canonical-models.v1.json`, `Services/CanonicalModelCatalogStore.cs`).
- Vocabulary concepts reference canonical keys, but AI context filtering uses app object keys, so concepts are likely dropped (`Services/BusinessVocabularyStore.cs:19-22`).

So two apps of the same tenant cannot share a material list, and nothing ties app data to the canonical model.

## Decision

1. **Shared entity.** A `BuilderObject` with scope `Tenant`: `ApplicationId` is null, and it carries `CanonicalEntityKey` and `CanonicalModelVersion`. Builders creates and updates it per tenant from the published catalog. There is at most one shared entity per tenant and canonical key.
2. **Field origins.** Each field of a shared entity has an origin:
   - `Canonical` — from the catalog; read-only in designers (CM-02, CM-17).
   - `Tenant` — a customer-specific extension field, visible only in that tenant (CM-19; Phase 1, confirmed 2026-12-08).
   - App-specific fields are **not** added to shared entities.
3. **App-specific data** lives in an ordinary app object with a relationship to the shared entity, usually 1:1 (CM-18). Example: Technical Service adds `materialServiceInfo` (warranty period, maintenance interval) linked to `material`.
4. **App binding.** An app declares which shared entities it uses in a new `BuilderApplicationEntityBinding` (application, shared object, local alias, access mode). Lookups from app objects to a **bound** shared entity are allowed. The binding and the shared field definitions at the bound catalog version go into the app's published snapshot.
5. **Records are stored once per tenant.** Shared-entity records use the same `builders_runtime.Records` table in the first step; whether high-volume master data moves to typed tables stays open (Q-T1).
6. **Templates bind, not copy.** A template manifest lists the canonical keys it uses (e.g. `uses: [material, supplier]`). Installing it binds to the tenant's existing shared entities or creates them. The `purchase-starter` template's `products` and `suppliers` become bindings to `material` and `supplier`.
7. **Access.** Reading a shared entity requires access through at least one bound app. Writing follows data ownership (ADR-002, CM-08): ERP-mastered entities are read-only in apps and change only through standard operations and sync; platform-mastered entities are writable through apps whose binding has write access.
8. **Catalog upgrades.** Publishing a new catalog version runs a compatibility check (CM-20). Additive changes are applied to every tenant's shared entities automatically; breaking changes (rename, type change, removal, new required field) are rejected until a migration is defined.
9. **Vocabulary alignment.** Concept field references (canonical keys) resolve through the bindings to the app's alias, which fixes the AI context mismatch (SL-08).

```mermaid
flowchart LR
  CAT["Canonical catalog<br/>(system-wide, versioned)"] -- generates --> SE["Shared entity: material<br/>tenant scope · canonical + tenant fields"]
  P[Purchasing app] -- binding --> SE
  I[Inventory app] -- binding --> SE
  T[Technical Service app] -- binding --> SE
  T --- MS["App object: materialServiceInfo<br/>1:1 to material"]
  SE --- R[("Records<br/>stored once per tenant")]
```

## Consequences

**Positive**
- Meets CM-01, CM-03, PV-04 and PV-06 directly: one material list for every app of a tenant.
- Gives ADR-002's mappings and external references a stable target that does not depend on any app.
- Fixes the vocabulary key mismatch without a separate mapping table.
- Customer extension fields get a clear home (CM-19).

**Negative / cost**
- The schema assumes one app per object: `BuilderObject` has the alternate key `{TenantId, ApplicationId, Id}` that `BuilderApplicationModule` uses as a foreign-key target, and the unique index `{TenantId, ApplicationId, Key}` would let duplicate shared objects in, because PostgreSQL treats NULLs as distinct (`Data/BuilderDbContext.cs:263-273,320`). Shared entities need a partial unique index (or `NULLS NOT DISTINCT`), and module references to shared objects need a different foreign key. Found by the 2026-12-10 documentation audit.
- `ApplicationId` becomes optional on `BuilderObject`. Every place that assumes an object belongs to an app must change: the application-read query filter and write guard (`Data/BuilderDbContext.cs:461-499,588-617`), the editing-policy and deletion middleware for routes with `applicationId` (`Program.cs:175-201`), publishing and snapshots (`Services/BuilderMetadataService.cs:828-946`), lookups, permissions (`Services/BuilderAuthorizationService.cs`).
- Deleting an app must never delete a shared entity or its records. Today deleting an app cascades to its objects (`Data/BuilderDbContext.cs:457`), so shared objects need their own lifecycle.
- Larger shared record sets make the in-memory query limit worse ([KI-43](../status/known-issues.md)); Q-T1 becomes urgent for high-volume entities.
- Existing apps with their own `products`/`suppliers` objects need a migration path: convert to binding + related app object, or stay legacy until upgraded.
- DesignerStudio's template manifest format needs the `uses` list.

Size: **L** (largest single item of Phase 1).

## Alternatives considered

| Option | For | Against |
|---|---|---|
| **A. Tenant-wide shared entities** (this decision) | Meets CM-01 directly; one source of truth per tenant; stable target for mapping | Ownership model change across Builders; largest effort |
| B. Canonical binding on app objects — app objects stay per app but declare `canonicalEntityKey` and field bindings | Small change; no ownership change | Data duplicated per app; two apps disagree about the same material; does not meet CM-01 |
| C. Virtual canonical entities — read live from the ERP through the integration layer, no local storage | No sync, always current | Every screen depends on ERP latency and availability; no history after an ERP change (CM-16); platform-mastered entities impossible |
| D. Hard-coded EF entities per canonical entity (like the HR module) | Typed tables, fast queries | Not metadata-driven; tenant extension fields and catalog growth need code changes; contradicts PV-01 and CM-17 |

## Verification

- Two apps bound to `material` of one tenant read and write the same records; the other tenant sees none.
- Adding a canonical field in a new catalog version appears in both apps without changing either.
- A breaking catalog change is rejected at publish.
- A vocabulary concept on `material.*` reaches the AI prompt of a Purchasing app.

## Open questions

- **Q-T1:** Typed tables vs the generic `Records` table for shared-entity records.
- **Q-T5:** Fine-grained permissions on shared entities: tenant-level grants vs per-binding grants for app users.
- Migration of apps already created from `purchase-starter`: automatic conversion or manual upgrade?
