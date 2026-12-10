---
title: Semantic Layer and AI Intent Catalog — Design
status: draft
owner: TBD
last_verified: 2026-12-10
code_snapshot:
  api: master 9c9a34e (2026-12-09)
sources:
  - confluence: 4423683 (v1)   # 03. Semantic Layer ve Business Vocabulary – İhtiyaç Analizi (unchanged since 2026-12-07, checked 2026-12-10)
  - requirements: ../requirements/semantic-layer.md (SL-01..21), ../requirements/mvp-scope.md (MVP-14, MVP-16)
  - inventory: ../_work/inventory/integration-knowledge-ai.md (2026-12-08), re-checked on 9c9a34e (AI code: comments only)
requirements: [SL-01, SL-02, SL-03, SL-04, SL-05, SL-06, SL-07, SL-08, SL-09, SL-10, SL-11, SL-12, SL-13, SL-14, SL-15, SL-16, SL-17, SL-18, SL-19, SL-20, SL-21, MVP-14, MVP-16]
---

# Semantic Layer and AI Intent Catalog — Design

**Where we stand:** a Business Vocabulary already exists:
- a versioned system release plus a tenant overlay
- concepts with synonyms, example questions, canonical field references and a small rule/calculation expression tree
- an editor page

But it only adds grounding text to AI prompts, the rules and calculations in it are never evaluated, and in practice it most likely never reaches the prompt (KI-68). The AI assistant and the MCP server run **generic** structured queries that the model composes itself. Calculations and conditions are spread over unrelated evaluators: a per-field two-operand formula, the per-app rules engine, workflow transition conditions, and the vocabulary's own tree that nothing evaluates. Each channel (lists, dashboards, assistant) also has its own filter code, so the same question can already give different sets today.

**Proposal:**
1. **One semantic model**: concepts, terms and named definitions in one expression language, bound to canonical keys.
2. **One semantic query service**: every channel turns concepts into queries through it, and it runs on the data-access enforcement point of the [authorization design](authorization-and-data-access.md).
3. **A closed intent catalog** on top. The AI only chooses an intent and fills its parameters, or asks back. The platform runs the approved query. The model never writes queries or SQL, and by default it never sees record data.

Paths: `B/` = `Api/UppaFederation.Builders/`, `V/` = `Api/UppaFederation.BusinessVocabulary/`.

## Requirements covered

| Source | Requirement (short) | Acceptance it must pass |
|---|---|---|
| MVP-14, SL-05–08 | Purchasing terms, synonyms and abbreviations mapped to business objects; the tenant's words are understood | "SAS", "satın alma siparişi" and "purchase order" resolve to the same concept for the same tenant; another tenant's terms have no effect |
| MVP-14, SL-01, SL-02, SL-09 | Business meaning, status mappings, relations and calculations defined once | "Open order", "late order" and "remaining quantity" are defined once and referenced, never redefined |
| SL-03, SL-10, MVP-16 | One meaning everywhere | "Late purchase orders" returns the same set on a screen list, a report and in an AI answer, for the same user and moment; changing the definition once changes all three |
| MVP-14, MVP-16 | Closed intent catalog; no SQL; undefined intents run nothing | A supported question runs its approved query; an unsupported one runs no query and says so |
| SL-13, SL-14, MVP-14, MVP-16 | AI limited to the user's permissions, enforced by the platform | The same question asked by two users returns only each user's authorized records, counts and fields |
| SL-17 | Ask instead of guessing | Ambiguous terms or parameters produce a clarifying question with choices from the platform |
| SL-15 | Auditable | Each AI execution leaves one persisted audit record |
| SL-04, SL-11, SL-16 | Tenant adaptation in isolation | A tenant's own definition of "critical stock" applies only to that tenant |
| SL-18, SL-19, SL-21 | Admin screens, relationships, testing, conflicts, history | Basic definitions can be created, tested and published (Phase 1 subset per Q-SL-2) |

## Current state

### Business vocabulary
- **Model**
  - A concept has key, name, description, business area, synonyms, example questions, canonical field references, an optional `Rule` (all / any / not / compare / truthy) and an optional `Calculation` (field, literal, add, subtract, multiply, divide, negate, min, max) (`V/Contracts/BusinessVocabularyDocument.cs`).
  - Compare operators include `beforeToday`, `afterToday`, `in`, `notIn` and field-to-field comparisons (`V/Validation/BusinessVocabularyValidator.cs:12-16`).
  - Field references are checked against the active canonical catalog.
- **Storage and API**
  - Draft and published versions for the system release (SystemAdmin) and the tenant overlay (TenantAdmin or SystemAdmin) (`B/Endpoints/BusinessVocabularyEndpoints.cs`).
  - Editor pages: `Clients/AntsoftBuilder/src/app/pages/builders/business-vocabulary/`, next to the canonical model catalog editor.
  - **No content is seeded**: with no published release, the system vocabulary is empty (`B/Services/BusinessVocabularyStore.cs:26-33`).
- **Tenant overlay**
  - A tenant concept with the same key **replaces** the whole system concept, including its field references and definition.
  - When the system release moves to a new version, every tenant overlay built on the old one is **silently ignored** on read until the tenant republishes (`B/Services/BusinessVocabularyStore.cs:35-47`) — KI-67. Saving a tenant draft already demands a rebase (`V/Validation/BusinessVocabularyValidator.cs:94-95`), but the UI shows no warning that the published overlay is stale.
- **AI use**
  - A lexical selector scores concepts against the question (phrase and token overlap, EN+TR stop words) and passes up to 8 concepts as JSON grounding (`V/AI/BusinessVocabularyContextSelector.cs`).
  - Case folding is culture-invariant, so Turkish İ/ı forms may not match (inferred).
  - Before selection, concepts are kept only if they have field references, every reference is in the active canonical catalog, and every reference is in the user's authorized fields, keyed by **app object key** (`B/Services/BusinessVocabularyStore.cs:12-23`). All three callers build that key set from app object keys (`B/Services/PublishedApplicationAiService.cs:36-37`, `B/Endpoints/AI/AiDashboardProposalEndpoints.cs:83`, `B/Endpoints/AI/AiDesignerEndpoints.cs:66-67`). Concepts reference **canonical** keys (`material`, `supplier`), and the purchasing template uses `products` and `suppliers`. So every concept is most likely dropped, unless an app happens to use canonical keys for its objects and fields (KI-68, inferred).
- **Not done**
  - `Rule` and `Calculation` are validated but never evaluated.
  - Vocabulary changes are not audited, and the single draft row is overwritten on every save, so earlier drafts and their authors are lost (KI-70).

### Calculations and rules
- **"Formula"**: one binary operation (`+ - * /`) between two numeric fields of the same record, computed on save; a missing operand blocks the save (`B/Services/FormRuntimeService.cs:79-93`; designer checks `B/Services/FormDesignerService.cs:164-173`). The purchasing template uses it for line totals (`B/Data/BuiltInPurchaseTemplate.cs:150,184`). There is no central formula library.
- **Rules engine**: per app (`B/Data/Entities/BuilderRule.cs`), run on record events. It supports validations, status transitions, aggregate validations and actions (definition checks `B/Services/RulesRuntimeService.cs:10-120`, evaluation from `:166` and in `B/Services/RuleDefinitionService.cs`). Its aggregate validation is the only cross-record calculation: a sum grouped by up to four fields, checked against a maximum (`B/Services/RulesRuntimeService.cs:73-99,208-246`). Rule conditions are not reusable as query filters and are not linked to vocabulary concepts.
- **Four condition languages with different semantics:** the vocabulary tree (never evaluated), rule conditions, workflow transition conditions (all/any with eq/neq/contains; gt/lt parsed as decimals in the current culture, `B/Services/TenantWorkflowRuntimeService.cs:1643-1782`) and `Api/UppaFederation.Rules/RuleEvaluator.cs`, which only the unwired `UppaFederation.Workflows` uses.

### Query path
There are two query paths, each with its own filter code, so SL-03 ("same set everywhere") already fails today.

- `DynamicQueryService` (`B/Services/DynamicQueryService.cs`) serves the published-app assistant, MCP, list screens (`POST /records/query`, `B/Endpoints/AdvancedQueryEndpoints.cs:9`), saved report runs and scheduled report exports (`B/Services/ScheduledJobActionDispatcher.cs:303`). It:
  - reads one object at a time
  - combines filters with AND, using `eq`, `contains`, `in`, `gt`, `gte`, `lt`, `lte`
  - sorts by one field and returns at most 200 rows per page
  - applies object, record-grant and field checks
- It has **no joins, no grouping or aggregation, and no date logic**:
  - `gt`/`lt` parse both sides as decimals, so date comparisons always fail.
  - Sorting compares values as text, so numbers sort wrongly ("100" before "9") (KI-69).
- With any filter or sort it loads all records of the object into memory (KI-43).
- **Dashboards and the ad-hoc report endpoint** (`GET /reports/{objectId}/run`) use `TenantRecordService.Query` instead. It takes the 1,000 most recently updated records (`B/Services/TenantRecordService.cs:165-176`); dashboards then apply their own filters (`DashboardWidgetFilters`, no `in`) and aggregate in memory (`B/Endpoints/DashboardRuntimeEndpoints.cs:32,77-78`; `B/Endpoints/ReportingEndpoints.cs:35-36`).
- The assistant groups, counts and sums in memory over at most 200 matching records (top 20 groups) and refuses charts and totals beyond that (`B/Services/PublishedApplicationAiService.cs:264-289`).

### AI channels
| Channel | How it works | Fit with MVP-14/16 |
|---|---|---|
| Published-app assistant (`POST …/published-runtime/assistant/{appId}/ag-ui`) | The LLM gets the user's authorized catalog and the vocabulary slice and returns a widget spec (objects, fields, filters). The server validates it, runs `DynamicQueryService` as the user and aggregates in memory over ≤ 200 matches (`B/Services/PublishedApplicationAiService.cs:30-53,228-293`) | No SQL and permissions applied — good. But the model composes the query each time, so the same question can give different filters, and arbitrary (authorized) queries run |
| MCP server (`/api/v1/published-runtime/mcp`) | Two generic read-only tools: data catalog, and query (≤ 8 fields, ≤ 100 rows) (`B/Services/PublishedApplicationMcpTools.cs`) | Same; calls go to the log only |
| Knowledge chat | Keyword (ILIKE) retrieval over knowledge documents (`B/Services/KnowledgeService.cs:61`, called from `B/Services/AiGatewayService.cs`) | Not about records |
| Designer AI (app, page, rule, workflow, dashboard proposals) | Proposals accepted by a designer | Outside MVP acceptance (MVP-16 item 6) |

Inference goes through one service, `AiInferenceService`:
- local Ollama (`qwen3:8b`) or an OpenAI-compatible endpoint
- per-tenant and per-user policy, a usage row per call, and token quotas in platform-managed mode only; SystemAdmin callers skip the limits (`B/Services/AiInferenceService.cs`)

### Audit
- Every AI call leaves a usage row with tenant, app, user, feature, model, tokens and outcome. It records no question, no records and no fields (`B/Services/AiUsageMeter.cs`).
- MCP calls are logged with sanitized arguments (object, fields, filter fields and operators, no values) and a SHA-256 hash, but not persisted (`B/Services/PublishedApplicationMcpTools.cs:37-55`).
- Knowledge chat writes a persisted `ai.request.completed` audit event with provider, source count and outcome (`B/Services/AiGatewayService.cs:49-52`).

### Admin screens
- The Builder client has the vocabulary and canonical-catalog editors only.
- The business-knowledge admin screens are in `SortePlatformPortal`, which joins the repo about a week after 2026-12-08. SL-18 and SL-19 are revisited then (Q-SL-2).

### Data the purchasing concepts need
The `purchase-starter` template:
- has statuses for requests, request lines and orders (order lines have none), and `quantity-received` on order lines (`B/Data/BuiltInPurchaseTemplate.cs:114-205`)
- has **no expected delivery date and no order date on purchase orders or order lines** (only the record's creation time), so "late order" and order-date ranges cannot be computed. The date-like fields that exist (`needed-by` on requests, `response-deadline` on quote requests, `lead-time-days` on quote lines) do not replace it
- has no budget object

Both must come with the canonical catalog v2 (E1; budget is platform-mastered, Q-CM-6).

## Answers to the source's assessment questions (§4)

| # | Question | Answer |
|---|---|---|
| 1 | Is the current infrastructure suitable? | Partly. The vocabulary model, its versioning, the tenant overlay and the editor are a good base and are kept. Missing pieces: evaluation of definitions, a query layer that can express them, and the intent catalog. |
| 2 | Can concepts, relationships, calculations and rules be managed centrally? | Concepts, yes (system release + tenant overlay). Calculations and rules not yet: they are embedded in concepts and never run. Proposal §3: one named definitions library. |
| 3 | Can the Formula Engine and Business Rules be linked to the Semantic Layer? | Not today: the "formula" is a per-field binary operation, rules are per-app event handlers, and workflow conditions use yet another condition language. Proposal: one expression language for definitions, form formulas and rule conditions, so concepts reference definitions instead of copying them (§3). |
| 4 | How will AI use standard and tenant knowledge? | Through the effective vocabulary (system + tenant overlay) for understanding, and through intents bound to definitions for execution (§5–6). The model chooses; the platform runs. |
| 5 | How are tenant, company, location, role and data permissions applied to AI? | AI runs through the same data-access service as screens (authorization design §1). Organization scopes come with authorization phase B (ADR-004, ADR-005 candidate). Aggregates are computed only over permitted rows (§8). |
| 6 | Is the infrastructure enough for tenant-specific definitions? | For terms, mostly. For definitions, the overlay needs merge instead of replace, survival across system releases (KI-67) and a compatibility check (§10). |
| 7 | What additional development does Phase 1 need? | See [Gap](#gap): 14 items (G-SL-01..14), sized S to M–L; the largest are the definitions library (G-SL-05), the semantic query service (G-SL-06) and the intent catalog (G-SL-07). Most of it lands in February–May. |
| 8 | Impact on plan and pilot? | Re-planned 2026-12-10 for launch and pilot at the end of January / early February 2027. It fits if three dependencies hold: canonical keys for purchasing objects (E1 + interim binding, §2), organization scopes (authorization phase B, early January) and the intent list from the Product Owner by the end of December (Q-SL-5). Risk: Turkish intent accuracy with a local 8B model (Q-SL-9). |

## Target design

```mermaid
flowchart TB
  subgraph Channels
    UI["In-app assistant<br/>(AG-UI)"]
    MCP["MCP clients<br/>(one tool per intent)"]
    SCR["Screens, control lists,<br/>reports, exports"]
  end
  UI --> RES
  MCP --> EXE
  RES["Intent resolver<br/>vocabulary match → LLM picks intent + slots<br/>or asks back"] --> EXE
  EXE["Intent executor<br/>validate slots · resolve values · check permissions"] --> SQS
  SCR --> SQS
  SQS["Semantic query service<br/>entity + segments + measures + filters"] --> PEP
  PEP["Data-access service<br/>tenant → role → data scope → record → field"] --> DB[(Records)]
  KB[("Semantic model release<br/>concepts · terms · definitions · intents<br/>system + tenant overlay")] -.-> RES
  KB -.-> EXE
  KB -.-> SQS
  EXE -- one record per execution --> AUD[(Audit)]
```

### 1. Semantic model
One release, made of a system part and a tenant overlay as today, holds four kinds of items:

| Item | What it is | Example |
|---|---|---|
| **Entity concept** | A business object, bound to a canonical entity | purchase order → `purchaseOrder` |
| **Definition** | A named calculation (value) or condition (predicate) on an entity, in the expression language | `purchaseOrderLine.remainingQuantity` = `quantity − quantityReceived`; `purchaseOrder.isLate` |
| **Term** | A word or abbreviation for a concept, a definition or a value, with a language and a verification state | "SAS" → purchase order; "onay bekleyen" → request status ∈ {Submitted, In approval} |
| **Intent** | A supported question, bound to an approved semantic query or business function | "my late orders" |

- **Status mappings** (MVP-14 item 3) are conditions over a status field ("open order" = status ∉ {Closed, Cancelled}). They are not text in a description.
- **Relationships** (SL-21) come from the canonical catalog v2 (E1). Terms can name them ("supplier of the order", "requester's department").
- The existing `BusinessConceptDefinition` is kept as the entity concept. Its embedded `Rule` and `Calculation` move into named definitions that concepts reference (SL-09: reference, never redefine).

### 2. Binding to data
- Every definition and intent refers to **canonical keys only**. A binding resolver maps them to storage:
  - Target: ADR-001 shared entities and app bindings.
  - Interim, until ADR-001 lands: an optional `canonicalEntityKey` on the app object and `canonicalFieldKey` on its fields — ADR-001 option B used as a stepping stone. The purchasing template is annotated (`products` → `material`, `suppliers` → `supplier`, `purchase-orders` → `purchaseOrder`, …).
- This fixes the vocabulary key mismatch (KI-68), and nothing else in this design waits for ADR-001.

### 3. Definitions library — one expression language
- The existing expression tree is promoted to the **one expression language** of the platform. It already has bounded size and depth and validated operators. Over time it replaces the rule conditions, the workflow transition conditions and the unwired `UppaFederation.Rules` evaluator, so one definition means the same thing everywhere.
- It gains:
  - `between` and relative dates ("last 30 days", "this month")
  - `sum` / `count` / `min` / `max` over a related collection, e.g. order lines of an order — needed for "remaining quantity of an order"
  - typed comparison of dates and numbers
- **One evaluator, two back ends**:
  - **record level**: forms, rules, workflow conditions
  - **query level**: a translation into the data-access service's predicate, in SQL over JSONB or typed columns
- Phase 1 may run the query level in memory behind the same interface, then move to SQL with KI-43.
- **Formula Engine and Business Rules (SL-09) are the owners and screens of these definitions**, not separate engines:
  - Form formulas become references to value definitions. The binary formula stays supported.
  - Rule conditions can reference condition definitions.
  - A definition changed once applies to forms, rules, screens, reports and AI (SL-10).

### 4. Semantic query service
A semantic query is one of these, compiled by the platform and never written by the model:
- **List**: an entity, plus
  - segments (condition definitions)
  - filters on fields, with slot values
  - selected attributes, which may be value definitions
  - sort and limit
- **Summary**: the same, plus group-by and measures (count, sum, avg).

It is the only query path for list screens, reports, exports, dashboards and AI. Saved control lists (MVP-16) are stored semantic queries, so the same definition drives the screen, the report and the AI answer (SL-03). `DynamicQueryService` becomes its single-object, filter-only special case, and dashboards and the ad-hoc report endpoint move onto it (today they filter the latest 1,000 records with their own code).

### 5. Intent catalog
An intent is versioned metadata, vendor-authored in Phase 1, that tenants can enable or disable and extend with their own example phrasings:

```json
{
  "key": "purchasing.lateOrders",
  "version": 1,
  "title": { "tr": "Geciken siparişler", "en": "Late purchase orders" },
  "examples": ["Geciken siparişlerim", "Termin geçmiş SAS'lar", "Which purchase orders are late?"],
  "slots": [
    { "key": "supplier", "type": "entityRef", "entity": "supplier", "required": false },
    { "key": "period", "type": "dateRange", "required": false }
  ],
  "query": {
    "kind": "list",
    "entity": "purchaseOrder",
    "segments": ["purchaseOrder.isLate"],
    "filters": [
      { "field": "supplier", "op": "eq", "slot": "supplier" },
      { "field": "orderDate", "op": "between", "slot": "period" }
    ],
    "select": ["number", "supplier", "expectedDeliveryDate", "purchaseOrder.remainingQuantity", "status"],
    "sort": [{ "field": "expectedDeliveryDate", "dir": "asc" }],
    "limit": 100
  },
  "output": "table",
  "requires": [{ "entity": "purchaseOrder", "action": "read" }],
  "status": "published"
}
```

Proposed Phase 1 list for the Product Owner to confirm (Q-SL-5). Each intent covers MVP-16 control lists and the SL-01 examples:

| Intent | Example question | Runs | Needs |
|---|---|---|---|
| `purchasing.myPendingRequests` | "Onay bekleyen taleplerim" | list: requests, requester = me, status ∈ pending set | MVP-16 acceptance example |
| `purchasing.requestsByStatus` | "Bu ay reddedilen talepler" | list: requests by status, period, department | department scope (phase B) |
| `purchasing.requestStatus` | "5 numaralı talep kimde bekliyor?" | function: workflow status + waiting user | workflow status API (MVP-09) |
| `purchasing.myApprovalTasks` | "Onayımı bekleyenler" | function: workflow inbox, incl. delegated | ADR-004 delegation |
| `purchasing.openOrders` | "ABC firmasına açık siparişler" | list: orders, segment `isOpen`, supplier slot | — |
| `purchasing.lateOrders` | "Termin geçmiş SAS'lar" | list: orders, segment `isLate` | expected delivery date in catalog v2 |
| `purchasing.remainingQuantities` | "Teslim alınmamış miktarlar" | list: order lines, `remainingQuantity > 0` | — |
| `purchasing.ordersBySupplier` | "Tedarikçi bazında bu yılki sipariş toplamı" | summary: orders, sum of total by supplier | price field permission |
| `purchasing.receiptsInPeriod` | "Geçen hafta gelen mal kabuller" | list: goods receipts, period | — |
| `purchasing.invoicesBySupplier` | "XYZ'nin faturaları" | list: purchase invoices, supplier, period | invoice in catalog v2 |
| `purchasing.quotesForRequest` | "12 nolu talebe gelen teklifler" | list: quotes of a request | — |
| `purchasing.availableBudget` | "Bilgi işlem departmanının kalan bütçesi" | value: available budget definition | budget entity (Q-CM-6) |

### 6. Resolving a question
1. **Normalize** the question for Turkish (culture-aware case folding, suffix-tolerant term matching: "SAS'larımı" → "SAS").
2. **Match terms** from the effective vocabulary and keep only verified terms the user may use.
3. **Candidate intents**: rank intents by terms and example phrasings. Only intents whose `requires` the user meets are candidates.
4. **LLM step**, with structured JSON output and no tool loop, so it works with small local models. The model gets the question, the candidates (key, title, slots, examples) and the matched terms. It returns one of:
   - `{intent, slots}` with slot values as **text**
   - `{clarify, question, options}`
   - `{unsupported}`
5. **Validate and resolve** slots on the platform. "ABC" is searched among suppliers the user can read. Several matches → a clarifying question with those options (SL-17). None → "not found", never a guess.
6. **Run** the intent's semantic query as the user (§8).
7. **Answer**: the platform renders the result (table, number, chart) with a sentence from the intent's template. The model is not called again, so **no record data goes to the model** (Q-SL-6).
8. **Unsupported or unclear questions** are stored as **candidate intents** for the catalog backlog, without record data.

### 7. Channels
- **In-app assistant**: the AG-UI endpoint gets an "intents" mode that runs §6.
- **MCP**: one tool per published intent the user may run. Tools are generated from the catalog, have typed slot parameters and the intent title as description. External AI clients (on-prem or SaaS) get exactly the same execution and audit.
- **Generic tools and widget-spec generation**: today's generic query tool and widget-spec generation stay for designers. For business users they are switched off by a tenant AI policy `assistantMode: intents-only | intents-and-explore`, default `intents-only` in MVP (MVP-14 criterion 3; Q-SL-7).

### 8. Permissions and data exposure
- An intent runs through the data-access service, so tenant, role and permission, data scope (department, company, location from authorization phase B), record grants and fields all apply, exactly as on screens (SL-14).
- **Aggregates count only permitted rows.** A summary over a sensitive field needs read permission on that field, or the measure is left out (SL-13 field).
- An intent the user cannot run is not offered and not exposed as an MCP tool.
- What the model sees:
  - the question
  - candidate intent descriptions
  - matched terms
  - no records, no IDs and no field values

  Slot values typed by the user are resolved by the platform.

### 9. Audit
One `ai.intent.executed` record per execution, from either channel:
- tenant, user, channel and AI client
- intent key and version, slot values (sanitized) and resolved IDs
- release versions of the semantic model
- authorization result, objects and fields returned, record IDs (capped) and row count
- outcome, duration, model and correlation ID

Denials also write `access.denied` (authorization design). This is the SL-15 record of epic S3. Retention: a scheduled export, then a purge after N months (Q-SL-4, deferred). Storing the **question text** depends on Q-SL-8.

### 10. Tenant adaptation, verification and versioning
- **Terms**
  - Tenants add terms and example phrasings freely.
  - A term is `proposed` until verified. Per Q-SL-3, the vendor verifies system terms and the tenant admin verifies tenant terms. Only verified terms are used for matching.
  - A term that points to two concepts in the same tenant is a conflict, and publishing is blocked.
- **Definitions**
  - A tenant overrides a system definition explicitly (same key, `override: true`), with a reason. A new key creates a tenant-only definition ("critical stock" for customer A or B, SL-16).
  - Merging replaces the replace-whole-concept rule.
- **Releases**
  - Concepts, definitions and intents are published together as one release.
  - The publish check resolves every reference: canonical keys, definitions, slots. A breaking change to a definition used by an intent, report or form is refused until it gets a new key or a migration (SL-12).
- **System upgrades**: a new system release **rebases** tenant overlays and reports conflicts, instead of dropping them on read; the admin screen warns about stale overlays (fixes KI-67).
- **Audit**: every publish writes an audit event (KI-70).

### 11. Admin screens
Phase 1 needs:
- concepts and terms, with verification
- definitions: calculations and conditions, with a test on sample records
- intents: enable or disable, and add example phrasings
- a **test console**: "ask as user X" shows the chosen intent, slots, compiled query and row count
- a conflict list and history

SortePlatformPortal already has business-knowledge screens. After it joins, map them to this list before building anything (Q-SL-2).

## Alternatives considered

| Option | For | Against |
|---|---|---|
| **A. Closed intent catalog over a semantic query layer** (this design) | Meets MVP-14 criteria 3–4 literally; same meaning on every channel; one audit unit; small models only classify | Every new question needs a catalog entry; authoring effort |
| B. Keep today's generic structured query + vocabulary grounding | Exists; flexible | The model composes filters each time, so the same question can give different answers; cannot express "late" or date ranges (KI-69); runs non-approved queries (fails MVP-14 criterion 3) |
| C. Text-to-SQL on a semantic view | Most flexible | Excluded by MVP-14 criterion 4 and SL-14; hard to secure |
| D. External semantic layer (Cube, dbt MetricFlow) | Mature metrics, caching, SQL generation | Another service in SaaS and on-prem; expects typed warehouse tables, not JSONB records; our grants and data scopes would need re-implementing; no vocabulary or intents |
| E. MCP tools only, no in-app assistant | Less to build | In-app assistant is MVP-16; on-prem customers need the local model path |

## Gap

| Gap | Requirement | Today | What is missing | Size | Epic |
|---|---|---|---|---|---|
| G-SL-01 | SL-08 | broken | Concepts reach prompts: canonical binding resolver with interim object/field annotations (KI-68) | S | S5 |
| G-SL-02 | SL-04, SL-06 | broken | Tenant overlay survives system releases: rebase + conflict report (KI-67); merge instead of replace | S | S4 |
| G-SL-03 | SL-05, SL-06, MVP-14 items 1–3 | missing | Purchasing release v1: terms, synonyms, abbreviations, status mappings, definitions (content work with the PO) | S–M | S5 |
| G-SL-04 | SL-07 | missing | Term verification states; conflict check at publish | S | S4 |
| G-SL-05 | SL-02, SL-09, SL-10, SL-11 | partial | Definitions library + evaluator (record level and query level); form formulas and rule conditions reference definitions | M–L | S1 |
| G-SL-06 | SL-03, MVP-16 | partial | Semantic query service: segments, value definitions, joins over relationships, group-by and measures, typed date and number comparison (KI-69); dashboards and ad-hoc reports move onto it | M | S1 |
| G-SL-07 | MVP-14 items 4–5, MVP-16 items 4–5 | missing | Intent catalog model, executor, per-intent MCP tools, `intents-only` policy | M | S5 |
| G-SL-08 | SL-17 | missing | Resolver with clarification and unsupported answers; candidate-intent log | S–M | S5 |
| G-SL-09 | SL-08 | partial | Turkish normalization; slot value resolution against authorized records | S–M | S5 |
| G-SL-10 | SL-15 | partial | `ai.intent.executed` audit record; persisted MCP audit | S | S3 |
| G-SL-11 | SL-21 | missing | Relationship terms on top of catalog v2 relationships | S | S4 |
| G-SL-12 | SL-12 | partial | One release for concepts, definitions and intents; reference and compatibility check at publish; audit of publishes (KI-70) | S–M | S1 |
| G-SL-13 | SL-16, SL-18, SL-19 | partial | Admin screens incl. test console (after the SortePlatformPortal merge) | M | S4 |
| G-SL-14 | SL-03, MVP-16 items 1–2 | missing | Control lists, reports and exports run as stored semantic queries | M | S1 |
| G-SL-15 | SL-20 | missing | AI-suggested definitions with approval | M | Later |

## Phased plan

| Phase | When | Content | Depends on |
|---|---|---|---|
| S-0 — Make what exists work | Now – end of December | G-SL-01, 02, 10 (persisted MCP audit), KI-69 fix; start G-SL-03 content with the PO | Interim binding annotations |
| S-1 — Intents for MVP-14 (MVP cut) | Late December – mid-January | G-SL-03 (v1 published), 04, 07, 08, 09. Each intent is a **parameterized server-side query handler** that runs through the data-access service and uses a small set of named definitions in code (`isOpen`, `isLate`, `remainingQuantity`); fix KI-69 | Catalog v2 purchasing entities (E1); authorization phase B (January) for department scope; intent list (Q-SL-5); app-user access (KI-71) |
| S-2 — MVP-16 | January, before launch | G-SL-14 (control lists and reports call the same handlers, so one meaning holds for the MVP), 13 (with portal screens), SQL push-down for the handlers (with KI-43); acceptance test set of Turkish questions per intent | S-1; SortePlatformPortal merged |
| Later | After pilot | G-SL-05 (one expression language replacing the condition languages), 06 (general semantic query compiler behind the same handlers), 11, 12; tenant-editable definitions; G-SL-15; tenant-authored intents; explore mode; embedding-based matching; cross-app concepts | — |

**Revised 2026-12-10 after the documentation audit.** Unifying four condition languages and building a general query compiler before the pilot is too much for the February–May window. The MVP builds intents as approved query handlers that share named definitions in code; control lists and reports reuse the same handlers. The target design (§3–4) stays the direction and replaces the handlers' internals after the pilot.

## Open questions for product

- **Q-SL-5:** Confirm the Phase 1 intent list above (add, remove, rename). Do the "AI catalog documents" mentioned in MVP-14 (Q-MVP-4) already have one?
- **Q-SL-6:** Answers are rendered from the platform's results without sending record data to the model (proposed). Is a natural-language summary written by the model over the results wanted? If so, only with a tenant policy that allows data in prompts (cloud model, KVKK).
- **Q-SL-7:** In the MVP, business users get intents only (proposed). Should the existing free-form assistant (widget generation) stay visible to them, for example as "explore"?
- **Q-SL-8:** May the audit record keep the user's question text (useful for catalog growth), or only intent, slots and a hash?
- **Q-SL-13:** With a cloud model, questions go to a provider abroad (KVKK). Pilot with the local model only, and a cloud model only with the customer's written consent (proposed)? Note that AI cannot be switched off today (KI-75).
- **Q-SL-1 (open):** §2.4 of page 03 is still missing (page unchanged since 2026-12-07).

## Open technical questions

- **Q-SL-9:** Pilot model and accuracy target: local `qwen3:8b` vs a cloud model for intent selection in Turkish. Proposed: an evaluation set of 20 Turkish phrasings per intent, run in CI as part of MVP-18.
- **Q-SL-10:** Catalog v2 (E1) must carry an order date and an expected delivery date on purchase orders and lines, and quantity received, or `isLate`, `remainingQuantity` and date-range intents cannot be defined. Invoice and budget are already in the Phase 1 entity set (Q-CM-4, Q-CM-6).
- **Q-SL-11:** Query level in SQL over JSONB records vs typed tables for shared entities (ties to Q-T1 of ADR-001).
- **Q-SL-12:** Dynamic MCP tool lists per user: confirm the C# ModelContextProtocol SDK supports a per-session tool list handler (UNVERIFIED); fallback is one `run_intent` tool with an enum of allowed intents.
