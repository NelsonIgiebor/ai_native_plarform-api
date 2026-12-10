---
title: Gap Matrix
status: draft
owner: TBD
last_verified: 2026-12-10
code_snapshot:
  api: master 9c9a34e (docs at bb41f9b)
sources:
  - requirements: ../requirements/*.md
  - design: ../design/canonical-model.md
  - inventory: ../_work/inventory/*.md
---

# Gap Matrix

Every requirement with its state in today's code, the design doc that covers it, and the suggested epic. MVP work areas link to these epics in [mvp-scope.md](../requirements/mvp-scope.md). The team creates Jira issues from the **Suggested epics** section; this page does not track progress. Put the Jira key in the last column once an issue exists.

State: **exists** · **partial** · **missing** · **broken**. SL rows are covered by the [Semantic Layer design](../design/semantic-layer.md).

## Suggested epics

| Epic | Scope | Requirements | Design | Phase | Size |
|---|---|---|---|---|---|
| E1 Canonical catalog v2 | Purchasing entities, keys, relationships, enumerations, compatibility check on publish | CM-02, CM-17, CM-20 | [canonical-model §1](../design/canonical-model.md#1-canonical-catalog-v2) | P1 | M |
| E2 Shared entities | Tenant-wide shared entities, app binding, cross-app lookups, templates bind instead of copy; vocabulary key alignment | CM-01, CM-03, CM-18, CM-19, PV-04, PV-06 | [ADR-001](../adr/ADR-001-tenant-wide-shared-entities.md) | P1 | L |
| E3 Standard operations | Operation contracts, canonical invoke API called server-side, design-time ERP-field check | CM-11, CM-12, CM-13 | [ADR-002](../adr/ADR-002-standard-operations-server-side.md) | P1 | M |
| E4 Adapter SDK + Logo via MaliAdaptör | Merge `feature/logo-b2b-v2` (incl. KI-02, KI-22 fixes) — merge master into the branch first and keep `CanonicalModelCatalogProxy` (KI-73); extend the MaliAdaptör definition with the purchase side; SaaS reachability of a customer-hosted MaliAdaptör | CM-13, PV-09 | [ADR-002](../adr/ADR-002-standard-operations-server-side.md) | P1 | M–L |
| E5 Mapping engine | Runtime mapping both ways, transformations, relationship resolution, errors; tenant-level connections; adapter default mappings | CM-04, CM-05, CM-07, CM-09, CM-10 | [canonical-model §4](../design/canonical-model.md#4-mapping-engine) | P1 | M |
| E6 Record mapping and sync | External references, ownership config, scheduled incremental pull, record matching for an ERP change | CM-06, CM-08, CM-14, CM-15, CM-16 | [canonical-model §5–6](../design/canonical-model.md#5-external-references-ownership-and-sync) | P1 / P1-foundation | M |
| E7 ERP independence proof | Mock ERP adapter + contract tests | CM-21 | [canonical-model §7](../design/canonical-model.md#7-proving-erp-independence-in-phase-1-cm-21) | P1 | S–M |
| S1 Semantic links to engines | One expression language and definitions library used by forms, rules, screens, reports and AI; semantic query service; one release with compatibility check; control lists and reports as stored semantic queries; fixes KI-69 (G-SL-05, 06, 12, 14) | SL-02, SL-03, SL-09, SL-10, SL-11, SL-12 | [Semantic Layer design](../design/semantic-layer.md) | P1 | L |
| A0 Authorization fixes | App-user sign-in and runtime access (KI-71), route tenant id (KI-72), rule-triggered connector actions (KI-74), Revocation honoured (KI-51), role-name normalization (KI-52), scheduled CSV as owner (KI-53), audit endpoints locked (KI-54), Portal status re-check (KI-55), unassigned tasks closed (KI-56), `access.denied` and permission-change audit, attachment access via record read | MVP-07, MVP-17, SL-13 | [authorization design, phase A](../design/authorization-and-data-access.md#phased-plan) | P1 — now (10–24.12.2026) | M |
| S2 Organization-based access | Record attributes (owner, company, department, location), data scopes on grants, `approve`/`export`/`execute` actions, sensitive fields hidden by default, screen-level visibility | SL-13, MVP-07 | [authorization design §3](../design/authorization-and-data-access.md#3-organization-dimension-record-attributes-and-data-scopes--adr-005-candidate) | P1 — January | M–L |
| S3 AI data-access audit | Route all AI data access through MCP tools; persist one audit record per tool call: when, tenant, user, app, AI client, tool, arguments (sanitized), authorization result, objects and fields returned, record ids, row count, outcome, duration, correlation id. Retention: scheduled job (Hangfire, already in Builders) exports, then purges after N months — N open. Also knowledge document access (KI-57) | SL-15 | [authorization design §5](../design/authorization-and-data-access.md#5-ai) | P1 | S–M |
| S4 Business knowledge admin | Concepts, relationships, verification of synonyms, testing and conflict detection | SL-07, SL-16, SL-18, SL-19, SL-21 | [Semantic Layer design](../design/semantic-layer.md) | P1 / Later | M |
| S5 AI intent catalog | Closed catalog of supported purchasing questions, each bound to an approved semantic query or function, run by the platform; per-intent MCP tools; `intents-only` assistant mode; clarification; purchasing vocabulary v1; Turkish normalization; fixes KI-68 (G-SL-01, 03, 07–09) | SL-08, SL-14, MVP-14, MVP-16 | [Semantic Layer design](../design/semantic-layer.md) | P1 | M |
| M1 Version-safe runtime | Runtime validation and forms read the published snapshot, not live rows; version history in the UI | PV-05, MVP-04, MVP-05 | [known-issues KI-42](known-issues.md) | P1 | M |
| G1 Organization and delegation | One organization model linked to users (departments, managers, titles, company, location, org chart) used by approval routing and permissions; one delegation model; manager assignee; reminders and manager delay notice instead of failing on due (KI-58..66) | MVP-06, MVP-08, MVP-09 | [ADR-004](../adr/ADR-004-organization-and-delegation.md) (proposed) | P1 — Dec–Jan | L |
| O1 On-premise packaging | Secrets out of images and per-install keys (blocker, with A0), one generated descriptor, release bundle and install script, migrator and upgrade guide, closed-network operation, signed template import, local AI models, install/upgrade test in CI (G-OP-01..11, 13) | MVP-02 | [deployment models](../architecture/deployment-models.md) | P1 (last) | L |
| H1 Integration agent *(candidate)* | Outbound-connecting agent at the customer for SaaS tenants with Logo/MaliAdaptör in their own network; local execution of standard operations; self-update (G-OP-12) | ADR-002 Q-T7, MVP-11, MVP-12 | [deployment models §10](../architecture/deployment-models.md#10-hybrid-integration-agent-for-saas-customers-adr-007-candidate); ADR-007 candidate | depends on Q-OP-1 | M–L |
| P1 App packaging and licensing *(vision)* | Package format, import/install, per-app license | PV-02, PV-03, PV-05 | not planned | Vision | L |

Security and broken-flow defects that are not requirement gaps are listed in [known-issues.md](known-issues.md); KI-01, KI-02, KI-03, KI-20, KI-21 and KI-22 are High.

## Requirements

### PV — Product vision

| ID | State | Evidence / note | Epic | Jira |
|---|---|---|---|---|
| PV-01 | partial | Low-code builder with two templates (CRM, Purchasing) | — | |
| PV-02 | missing | Per-app versions and snapshots only; no package, install or license (`Api/UppaFederation.Builders/Services/BuilderMetadataService.cs:828-946`) | P1 | |
| PV-03 | partial | Apps are created independently from templates, but share nothing | P1 | |
| PV-04 | missing | App entities are per app; templates copy them | E2 | |
| PV-05 | partial | Template updates applied additively after review (`Services/TemplateUpdateService.cs`) | P1 | |
| PV-06 | missing | See PV-04 | E2 | |
| PV-07 | missing | No app uses integrations; see CM-11, CM-13 | E3 | |
| PV-08 | partial | Connections and mappings stored centrally per tenant and app, not applied | E5 | |
| PV-09 | missing | Operations are free-form per tenant | E3, E4 | |
| PV-10 | missing | See CM-14 to CM-16 | E6 | |
| PV-11 | partial | Tenant vocabulary overlay; no customer-specific fields or rules on shared definitions | E2, S4 | |
| PV-12 | partial | EF tenant filters; vocabulary overlay per tenant | — | |
| PV-13 | partial | Low-code designers cover much; no tenant self-service for knowledge beyond vocabulary | S4 | |

### CM — Canonical Model ([design](../design/canonical-model.md))

| ID | State | Gap | Epic | Jira |
|---|---|---|---|---|
| CM-01 | missing | G-CM-01 | E2 | |
| CM-02 | partial | G-CM-02 — 2 entities, neutral names, no enumerations | E1 | |
| CM-03 | missing | G-CM-01 | E2 | |
| CM-04 | partial | G-CM-05 — stored and previewed, not applied | E5 | |
| CM-05 | partial | G-CM-05 — `valueMap` only, preview only | E5 | |
| CM-06 | missing | G-CM-07 | E6 | |
| CM-07 | missing | G-CM-05 | E5 | |
| CM-08 | missing | G-CM-07 — P1 ownership confirmed: material and account in Logo, purchase request in platform, purchase order platform → Logo | E6 | |
| CM-09 | partial | G-CM-05 — HTTP status mapping only | E5 | |
| CM-10 | partial | G-CM-06 — scoped per app | E5 | |
| CM-11 | missing | G-CM-08 | E3 | |
| CM-12 | missing | G-CM-03 | E3 | |
| CM-13 | missing | G-CM-03, G-CM-04 | E3, E4 | |
| CM-14 | missing | G-CM-09 (foundation) | E6 | |
| CM-15 | missing | G-CM-09 (foundation) | E6 | |
| CM-16 | missing | G-CM-07 | E6 | |
| CM-17 | partial | G-CM-02 — catalog versioned, no compatibility rules | E1 | |
| CM-18 | missing | G-CM-01 | E2 | |
| CM-19 | missing | G-CM-11 — Phase 1 (confirmed) | E2 | |
| CM-20 | partial | G-CM-02 — draft/publish, no breaking-change check | E1 | |
| CM-21 | missing | G-CM-10 | E7 | |

### SL — Semantic Layer ([design](../design/semantic-layer.md), G-SL-01..15)

| ID | State | Evidence / note | Epic | Jira |
|---|---|---|---|---|
| SL-01 | partial | `BusinessConceptDefinition` in system release + tenant overlay (`Api/UppaFederation.BusinessVocabulary`) → G-SL-03 | S1 | |
| SL-02 | partial | Field refs to canonical keys; rule/calculation AST validated, not linked to engines → G-SL-05 | S1 | |
| SL-03 | missing | Concepts used only as AI prompt grounding; apps and reports do not use them → G-SL-06, G-SL-14 | S1 | |
| SL-04 | partial | Tenant overlay replaces or adds concepts by key; a new system release silently drops overlays (KI-67) → G-SL-02 | S4 | |
| SL-05 | partial | Draft/publish mechanism only; no vocabulary content ships in code (content depends on the database) → G-SL-03 | S5 | |
| SL-06 | partial | Synonyms and abbreviations are strings per concept → G-SL-03, G-SL-09 | S5 | |
| SL-07 | missing | No verification step before linking synonyms; both vendor and tenant admin verify (Q-SL-3) → G-SL-04 | S4 | |
| SL-08 | partial | Lexical selection of top 8 concepts into prompts; likely dropped by key mismatch (G-CM-13) (KI-68) → G-SL-01, G-SL-09 | S5 | |
| SL-09 | missing | No Formula Engine; Builders rules separate from vocabulary; field formulas = two-operand arithmetic → G-SL-05 | S1 | |
| SL-10 | missing | See SL-09 → G-SL-05 | S1 | |
| SL-11 | missing | Rules are per app, not central → G-SL-05 (tenant definitions) | S1 | |
| SL-12 | partial | Vocabulary draft/publish versions; no compatibility check → G-SL-12 | S1 | |
| SL-13 | partial | Tenant, app, object, record and field permissions applied to AI queries; company, location, department not modelled | S2 | |
| SL-14 | partial | The platform, not the AI, enforces access: AI queries run server-side with the user's principal (`Api/UppaFederation.Builders/Services/DynamicQueryService.cs`, `PublishedApplicationAiService.cs`). But the enforcement it relies on has defects: deleted grants still count (KI-51), knowledge documents have no access list (KI-57), organization scopes are missing | A0, S2, S5 | |
| SL-15 | partial | Usage metadata and accepted proposals audited; MCP tool calls only go to the application log (`Api/UppaFederation.Builders/Services/PublishedApplicationMcpTools.cs:49-56`); the assistant reads data without MCP → G-SL-10 | S3 | |
| SL-16 | partial | TenantAdmin edits and publishes the overlay; no change history beyond created/published by → G-SL-13 | S4 | |
| SL-17 | missing | No clarification behaviour found (UNVERIFIED) → G-SL-08 | S5 | |
| SL-18 | partial | Business Vocabulary and canonical catalog pages exist; more admin screens exist outside `master` and will be merged soon (Q-SL-2) → G-SL-13 | S4 | |
| SL-19 | partial | View, edit, publish on `master`; re-assess after the admin screens are merged (Q-SL-2 suspended) → G-SL-13 | S4 | |
| SL-20 | missing | Later by source → G-SL-15 | — | |
| SL-21 | missing | No relationships between concepts → G-SL-11 | S4 | |
