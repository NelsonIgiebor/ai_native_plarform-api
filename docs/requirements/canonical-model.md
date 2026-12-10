---
title: Requirements — Canonical Model and ERP Independence (CM)
status: draft
owner: TBD
last_verified: 2026-12-08
sources:
  - confluence: 3768321 (v1)   # 02. Canonical Model – İhtiyaç Analizi
  - confluence: 3866625 (v6)   # Şekil 1 – ERP Bağımsız Ortak Veri Modeli (whiteboard)
requirements: [CM-01, CM-02, CM-03, CM-04, CM-05, CM-06, CM-07, CM-08, CM-09, CM-10, CM-11, CM-12, CM-13, CM-14, CM-15, CM-16, CM-17, CM-18, CM-19, CM-20, CM-21]
---

# Canonical Model and ERP Independence (CM)

Apps never talk to an ERP directly. They work on an ERP-independent common data model (the Canonical Model) and on standard operations; a central integration and mapping layer translates both to each ERP (Logo, SAP, Canias). Phase 1 builds this for the **Purchasing app on Logo ERP**.

```mermaid
flowchart TB
  subgraph Apps
    P[Purchasing] --- C[CRM] --- T[Technical Service]
  end
  Apps <--> CM["Canonical Model<br/>ERP-independent common data model"]
  CM <--> IL[Integration and data mapping layer]
  IL <--> L[Logo]
  IL <--> S[SAP]
  IL <--> K[Canias]
```
*Source: Confluence whiteboard 3866625 v6. Apps work through the common model and integration layer, never with the ERP directly.*

Canonical Model gives the common **data** structure; ERP-independent **operations** are managed in the integration layer. Both together are required for ERP independence (source §2.3 note).

## Common data definitions

### CM-01 — One shared definition per business entity
- **Statement:** The platform shall hold one platform-level definition for each common business entity (e.g. material card), used by every app that needs it — Purchasing, Inventory, Production, Technical Service — instead of a separate definition per app.
- **Acceptance criteria (proposed):**
  - Two apps read and write the same material entity definition; there is no app-local copy.
- **Phase:** P1 (entities Purchasing needs)
- **Maturity:** guideline
- **Source:** 3768321 v1, §1, §2.1
- **Related:** PV-04, PV-06

### CM-02 — Canonical definitions are neutral to ERP and app
- **Statement:** A canonical definition shall not be specific to any ERP system or any app. Example material definition: material code, name, type (raw material / semi-finished / finished good), base unit (piece, kg, metre…), material group, barcode, status (active / inactive).
- **Acceptance criteria (proposed):**
  - No canonical field name, type or allowed value is taken from a specific ERP (e.g. no `CARDTYPE`, `MTART` codes as values).
- **Phase:** P1
- **Maturity:** guideline (field list is an example)
- **Source:** 3768321 v1, §2.1

### CM-03 — New apps reuse and extend without breaking existing apps
- **Statement:** A new app shall reuse an existing canonical definition, and fields it additionally needs shall be added without affecting existing apps.
- **Phase:** P1-foundation
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.1
- **Related:** CM-17, PV-06

## Mapping to ERP systems

### CM-04 — Central field mapping
- **Statement:** Mapping between canonical fields and the fields of each ERP shall be defined centrally. Example for material: code ↔ `LG_ITEMS.CODE` (Logo Tiger) ↔ `MARA.MATNR` (SAP); name ↔ `LG_ITEMS.NAME` ↔ `MAKT.MAKTX`; type ↔ `LG_ITEMS.CARDTYPE` ↔ `MARA.MTART`; base unit ↔ `LG_UNITSETL.CODE` ↔ `MARA.MEINS`; group ↔ `LG_ITEMS.STGRPCODE` ↔ `MARA.MATKL`.
- **Acceptance criteria (proposed):**
  - Mappings are data (configuration), not code inside an app.
  - Changing a mapping does not require changing any app.
- **Phase:** P1 (Logo)
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.2

### CM-05 — Value transformation
- **Statement:** Differences in data type, format and value shall be transformed, not only field names. Example: one ERP stores status as `0/1`, another as `A/P`; apps always work with the standard Active / Inactive.
- **Acceptance criteria (proposed):**
  - Each mapping can declare a value transformation (lookup table, format conversion, type conversion).
  - Apps never see ERP-native codes for mapped fields.
- **Phase:** P1 (Logo)
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.2

### CM-06 — Record mapping
- **Statement:** Platform records shall be linked to their ERP records (external references), so the platform knows which ERP record a canonical record corresponds to.
- **Phase:** P1 (Logo)
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.2
- **Related:** CM-14 ("ERP record references" are adapted on an ERP change)

### CM-07 — Relationships are preserved
- **Statement:** Relationships between data (material, unit, warehouse and similar) shall be preserved through mapping.
- **Phase:** P1 (Logo)
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.2

### CM-08 — Data ownership and direction
- **Statement:** For each data type it shall be defined which system manages (masters) the data and in which direction data is exchanged.
- **Acceptance criteria (proposed):**
  - Each canonical entity (or field) has a declared master system and sync direction (ERP → platform, platform → ERP, both).
- **Phase:** P1 (Logo)
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.2
- **Answered (Q-CM-3, 2026-12-08):** in Phase 1, material and account are mastered in Logo; purchase requests are mastered in the platform; purchase orders are created in the platform and pushed to Logo.

### CM-09 — Mapping error handling
- **Statement:** Missing, incompatible or unmappable data shall be detected and handled.
- **Acceptance criteria (proposed):**
  - A record that cannot be mapped is rejected or quarantined with a reason visible to an admin; it is never silently dropped.
- **Phase:** P1 (Logo)
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.2

### CM-10 — Mapping definitions are central and reusable
- **Statement:** Mapping and transformation definitions shall be managed centrally and reused by every relevant app.
- **Phase:** P1
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.2
- **Related:** PV-08

### CM-11 — App designs never use ERP-specific fields
- **Statement:** ERP-specific data fields shall not be used directly in app designs.
- **Acceptance criteria (proposed):**
  - A design-time check rejects or flags an app that binds to an ERP-native field.
- **Phase:** P1
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.2
- **Related:** PV-07

## ERP-independent operations

### CM-12 — Standard operations at platform level
- **Statement:** Operations such as query material card, query account card, query stock quantity, create purchase order and query purchase order shall be defined once, as ERP-independent standard operations of the platform.
- **Phase:** P1 (Purchasing operations)
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.3

### CM-13 — Apps call standard operations; ERP equivalents live in the integration layer
- **Statement:** Apps shall use the platform's standard operations, not ERP-specific ones. The ERP equivalent of each standard operation shall be defined in the integration layer, reusable across apps, and app-side operation definitions shall be preserved when the ERP changes. Example: "create purchase order" in a Purchasing app on Logo is not redesigned when the customer moves to SAP; only its SAP equivalent is added in the integration layer.
- **Acceptance criteria (proposed):**
  - Switching the operation implementation from one adapter to another requires no change in the app.
- **Phase:** P1 (Logo implementation); additional ERPs Later
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.3
- **Related:** PV-09

## ERP change

### CM-14 — What an ERP change preserves and what it adapts
- **Statement:** When a customer changes ERP (scenario: Logo → SAP, with Purchasing, CRM and Technical Service in use), these shall be preserved: app screens and forms, the common data model, approvals and workflows, ERP-independent business rules, historical app records, users and permissions, ERP-independent reports and calculations. These shall be adapted: ERP connection definitions, ERP data mappings, transformation definitions, ERP-specific operation definitions, ERP record references, ERP-specific authorizations, ERP-specific reports and calculations.
- **Phase:** P1-foundation — the architecture must make this possible; an actual Logo → SAP migration is not in Phase 1.
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.4

### CM-15 — Shared integration definitions are updated once
- **Statement:** Shared integration definitions affected by an ERP change shall be updated centrally, and all related apps shall use the updated definitions. Necessary adaptations and integration tests for functional differences between ERPs shall be possible.
- **Phase:** P1-foundation
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.4

### CM-16 — History survives an ERP change
- **Statement:** Historical app records shall be preserved during an ERP change. The customer keeps access to old purchase requests, approval records, orders and technical service history.
- **Phase:** P1-foundation
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.4

## Extensibility

### CM-17 — The common model can grow
- **Statement:** New fields shall be addable to existing canonical definitions, and new definitions and relationships shall be creatable, as new apps, ERP integrations and customer needs arrive. Example: building Technical Service later adds brand, model, standard warranty period, maintenance period and technical specifications to the material definition — without creating a new material model.
- **Phase:** P1-foundation
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.5

### CM-18 — App-specific fields live in related structures when needed
- **Statement:** Fields common to many apps shall extend the existing model; fields specific to one app may be managed through related data structures when needed.
- **Phase:** P1-foundation
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.5

### CM-19 — Customer-specific fields are isolated
- **Statement:** Customer-specific data fields shall be definable, and shall not affect other customers or the platform's standard data model.
- **Phase:** P1 (answered Q-CM-1, 2026-12-08)
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.5
- **Related:** PV-11, PV-12

### CM-20 — Model changes are managed for compatibility
- **Statement:** Changes to the common data model shall be managed with compatibility for existing apps in mind.
- **Acceptance criteria (proposed):**
  - Canonical definitions are versioned; a breaking change (rename, type change, removal) is detected before publishing.
- **Phase:** P1-foundation
- **Maturity:** guideline
- **Source:** 3768321 v1, §2.5
- **Related:** PV-05

## Phase 1 validation

### CM-21 — ERP independence is proven with a second, simulated ERP
- **Statement:** In Phase 1, ERP independence shall be validated with a test scenario that represents a different ERP's data and operation structure. SAP, Canias and other real integrations are not built in Phase 1, but the infrastructure must allow adding them without extensive changes to existing apps.
- **Acceptance criteria (proposed):**
  - The Purchasing app runs its standard operations against Logo and against a test adapter with a different schema and value codes, with no app change between the two.
- **Phase:** P1
- **Maturity:** guideline
- **Source:** 3768321 v1, §3
- **Answered (Q-CM-2, 2026-12-08):** a simulated ERP adapter with its own test schema and value codes is an acceptable proof.

## Phase 1 scope (from source §3)

| Area | Phase 1 target | IDs |
|---|---|---|
| Common data model | ERP-independent definitions Purchasing needs | CM-01, CM-02 |
| Data mapping | Logo ↔ common model mappings | CM-04, CM-06, CM-07, CM-08, CM-09 |
| Value transformation | Type, format and value differences handled | CM-05 |
| Standard operations | Purchasing ERP operations defined ERP-independently | CM-12, CM-13 |
| Reuse | Definitions reusable by later apps | CM-10 |
| Extensibility | New apps and ERP integrations can join the existing infrastructure | CM-03, CM-17, CM-18, CM-20 |
| Customer-specific fields | Tenant-specific data fields, isolated per tenant (answer to Q-CM-1) | CM-19 |

Phase 1 entities (answer to Q-CM-4, widened on 2026-12-10 with the MVP scope): supplier (account), material, service, purchase request, quote, purchase order, goods/service receipt and purchase invoice — the 8 business objects of MVP-13 — plus unit, warehouse, company and budget. More entities come in later phases. See [mvp-scope.md](mvp-scope.md) MVP-13.

Out of Phase 1: SAP, Canias and other ERP integrations; an actual ERP migration. Development needs and impact on the project schedule are to be clarified with the technical team.

## Architecture assessment questions (source §4)

The source asks the technical team to answer these; the answers belong in [../design/canonical-model.md](../design/canonical-model.md).

1. Is the current infrastructure suitable for the Canonical Model approach?
2. Can the Canonical Model be introduced without extensive changes to the current integration infrastructure?
3. Can common data and operation definitions be used independently across apps?
4. Can new ERP integrations be added without changing existing apps?
5. What architectural changes does Phase 1 need?
6. What is the impact on the project plan and pilot date?

## Open questions for product

Answered 2026-12-08 by the team. Not yet reflected in Confluence: the next sync checks that the Product Owner's pages carry these answers.

| ID | Question | Answer |
|---|---|---|
| Q-CM-1 | Are customer-specific data fields (CM-19) in Phase 1? | **Yes.** |
| Q-CM-2 | Is a simulated ERP adapter acceptable as the "different ERP" test (CM-21)? | **Yes.** |
| Q-CM-3 | Which system masters which Purchasing data (CM-08)? | **As proposed:** material and account mastered in Logo; purchase request mastered in the platform; purchase order created in the platform and pushed to Logo. |
| Q-CM-4 | Which canonical entities does Purchasing need in Phase 1? | **Union (2026-12-10):** supplier (account), material, service, purchase request, quote, purchase order, goods/service receipt and purchase invoice — the 8 business objects of MVP-13 — plus unit, warehouse, company and budget. More entities come in later phases. |
