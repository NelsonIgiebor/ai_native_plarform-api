---
title: Requirements — Semantic Layer, Business Vocabulary and AI Access (SL)
status: draft
owner: TBD
last_verified: 2026-12-08
sources:
  - confluence: 4423683 (v1)   # 03. Semantic Layer ve Business Vocabulary – İhtiyaç Analizi
requirements: [SL-01, SL-02, SL-03, SL-04, SL-05, SL-06, SL-07, SL-08, SL-09, SL-10, SL-11, SL-12, SL-13, SL-14, SL-15, SL-16, SL-17, SL-18, SL-19, SL-20, SL-21]
---

# Semantic Layer, Business Vocabulary and AI Access (SL)

The Canonical Model standardizes data; it does not say what the data *means* to the business. The Semantic Layer defines business concepts and links them to data, relationships, calculations and rules. The Business Vocabulary maps the words people actually use to those concepts. The goal: AI understands not only the data fields but what they mean and how the business uses them. Phase 1 builds the foundation for the **Purchasing app**.

| Structure | Need it covers | Example |
|---|---|---|
| Canonical Model | Common data definition | Stock quantity, reserved quantity |
| Semantic Layer | Business meaning and link to calculations | Available stock = stock quantity − reserved quantity |
| Business Vocabulary | Different words for the same business concept | Available stock, free stock, sellable stock |

## Business concepts (Semantic Layer)

### SL-01 — Business concepts are defined centrally
- **Statement:** The business meaning and purpose of data shall be definable centrally as business concepts. Examples: open order (delivery not completed, not cancelled); late order (due date passed, delivery not completed, not cancelled); available stock (on-hand minus reserved); remaining order quantity (ordered minus received); available budget (budget minus actual and committed spend).
- **Why:** For "Which of my purchase orders are late?" the AI must know which conditions define "late".
- **Phase:** P1 (Purchasing concepts)
- **Maturity:** guideline (definitions are examples; businesses differ)
- **Source:** 4423683 v1, §1, §2.1

### SL-02 — Concepts link to data, relationships, calculations and rules
- **Statement:** A business concept shall be linkable to its data fields, data relationships, calculation definitions and business rules.
- **Phase:** P1
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.1

### SL-03 — One meaning everywhere
- **Statement:** Concept definitions shall be used in common by apps, reports and AI, so the same concept never gives different results in different apps, reports or AI queries.
- **Acceptance criteria (proposed):**
  - "Late purchase orders" returns the same set in the Purchasing screen, a report and an AI answer for the same user and moment.
- **Phase:** P1
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.1
- **Related:** PV-04

### SL-04 — Standard concepts can be adapted per tenant, in isolation
- **Statement:** Standard business concepts shall be adaptable to a customer's way of working, and customer-specific concepts shall not affect other customers.
- **Phase:** P1-foundation (see SL-16)
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.1
- **Related:** PV-12

### SL-21 — Business relationships between concepts
- **Statement:** Relationships between business concepts shall be definable (managed in the "Business Relationships" admin screen).
- **Phase:** P1 (basic Purchasing relationships); comprehensive cross-app relationships Later
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.7, §3

## Business Vocabulary

### SL-05 — Platform-standard vocabulary
- **Statement:** The platform shall provide a standard business vocabulary.
- **Phase:** P1 (Purchasing terminology)
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.2

### SL-06 — Tenants define their own terms and abbreviations
- **Statement:** Customers shall be able to define their own terminology and abbreviations. Examples: purchase request = "SAT", "Malzeme Talebi"; purchase order = "SAS", "Alım Siparişi"; account = "Cari Kart", "Cari"; material card = "Stok Kartı", "Ürün Kartı"; available stock = "Serbest Stok", "Kullanılabilir Miktar"; late order = "Termin Geçmiş Sipariş", "Gecikmiş Sipariş".
- **Phase:** P1-foundation (standard Purchasing terms in P1; tenant-defined terms per SL-16)
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.2

### SL-07 — Terms link to concepts only when the meaning is the same
- **Statement:** Terms shall be linked to the related Semantic Layer concepts. Different expressions shall be linked to one concept only when it is verified that their business meaning is the same. Tenant terminology shall not affect other tenants.
- **Phase:** P1
- **Maturity:** guideline
- **Source:** 4423683 v1, §1, §2.2
- **Answered (Q-SL-3, 2026-12-08):** both the vendor and the tenant admin verify.

### SL-08 — AI interprets questions with the tenant's vocabulary
- **Statement:** When evaluating a user's question, the AI shall use that customer's vocabulary. Example: for "Açık SAS'larımı listele" (list my open SAS), the AI understands that SAS means purchase order and which conditions define an open order.
- **Why:** Users talk to the AI in their own terms, without learning the platform's technical terms.
- **Phase:** P1
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.2

## Calculations and business rules

### SL-09 — Concepts reference central formulas and rules; they never redefine them
- **Statement:** Calculations shall be managed in the Formula Engine and business rules in Business Rules — shared platform capabilities. Semantic Layer concepts shall link to these central definitions and shall not redefine them. Examples: available stock = on-hand − reserved; remaining order quantity = ordered − received; available budget = total budget − actual spend − open commitments; late order (condition); budget overrun = request amount > available budget.
- **Phase:** P1 (Purchasing calculations and basic rules)
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.3, §2.7
- **Related:** PV-04

### SL-10 — A central change applies everywhere at once
- **Statement:** When a central calculation changes, every consumer shall use the updated definition. Example: a customer wants stock pending quality inspection also deducted from available stock; the calculation is updated once, and Purchasing, Inventory, Production, reports and AI all use the new definition.
- **Phase:** P1
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.3

### SL-11 — Tenant-specific calculations and rules
- **Statement:** Customer-specific calculation and business rules shall be definable.
- **Phase:** P1-foundation (see SL-16)
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.3

### SL-12 — Changes to central definitions are compatibility-managed
- **Statement:** Changes to central calculation and rule definitions shall be managed with compatibility for the apps that use them.
- **Phase:** P1-foundation
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.3

## AI data security and authorization

### SL-13 — AI is limited to the user's existing permissions
- **Statement:** Queries, analyses and actions performed through AI shall be limited to the user's existing platform permissions, on every dimension below.
- **Acceptance criteria (proposed):** each dimension is enforced on AI paths exactly as on normal screens.

  | Permission dimension | Expected control |
  |---|---|
  | Tenant | Only the user's own organization's data |
  | Company / business unit | Only authorized companies and business units |
  | Location | Only authorized locations |
  | Department | Department-based data access applied |
  | Role and permission | The user's roles and permissions applied |
  | Application | Only data of apps the user may use |
  | Record | Only records the user may access |
  | Field | Restricted fields (cost, price, salary…) hidden |
  | Action | Create, update, delete and approve only within existing permissions |
- **Phase:** P1 — tenant isolation, data security and permission checks are mandatory in Phase 1
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.5, §3

### SL-14 — Enforcement is done by the platform, never by the AI
- **Statement:** Permission checks shall not be left to the AI's interpretation; they shall be enforced at platform level across querying, reporting, analysis and actions. A user shall not be able to reach through AI any data they cannot reach in the normal app screens. Example: a user authorized only for the Ankara location asks "list all purchase orders" and sees only Ankara records.
- **Why:** AI must not become an access channel that bypasses data security, tenant isolation and authorization.
- **Phase:** P1 (mandatory)
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.5

### SL-15 — AI queries and actions are auditable
- **Statement:** Queries and actions performed through AI shall be recorded in an auditable way.
- **Phase:** P1 (as part of data security)
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.5
- **Direction (Q-SL-4, 2026-12-08):** AI data access goes through MCP tools; each tool call produces one persisted audit record. A scheduled job exports and then purges records after a fixed number of months (period to confirm).

## Tenant business knowledge

### SL-16 — Tenants manage their own business knowledge
- **Statement:** Authorized customer users shall be able, through admin screens, to define customer-specific business concepts, terminology and relationships; adapt standard definitions; link new definitions to existing data fields, calculations and rules. Changes are recorded; customer-specific definitions do not affect other customers or the platform standard; AI works with both standard and customer-specific definitions. Example: customer A defines critical stock as on-hand below minimum level; customer B as available stock not covering the next 15 days' material need; both ask "list materials in critical stock" and get results by their own definition.
- **Phase:** P1-foundation (basic definitions in P1; advanced management Later)
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.6

### SL-17 — AI asks instead of guessing
- **Statement:** When business definitions are missing or conflict, the AI shall ask the user for clarification instead of producing results based on assumptions.
- **Phase:** P1
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.6

## Admin screens

### SL-18 — Authorization-controlled admin screens
- **Statement:** The platform shall offer authorization-controlled admin screens for standard and customer-specific business knowledge: Business Concepts, Business Vocabulary, Business Relationships, Formula Engine (calculation management), Business Rules. Formula Engine and Business Rules are shared platform capabilities and shall not be rebuilt inside the Semantic Layer. Screen names and whether they are separate or combined are decided in technical/functional design.
- **Phase:** P1 (basic creation and management of definitions); advanced screens Later
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.7, §3

### SL-19 — Admin screen capabilities
- **Statement:** The admin screens shall support: viewing standard definitions; creating and editing customer-specific definitions; linking to existing data fields, calculations and rules; testing definitions; detecting missing, wrong or conflicting definitions; managing authorization, change history and versions of definitions.
- **Phase:** Partly P1 — not all capabilities are expected in Phase 1 (source note). Q-SL-2 is suspended: the admin screens exist and will be merged soon; revisit then.
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.7

### SL-20 — AI-assisted definition with human approval
- **Statement:** AI shall be able to suggest new business concepts, terms and links based on existing data models and definitions. Suggested definitions go live only after an authorized user validates them.
- **Phase:** Later
- **Maturity:** guideline
- **Source:** 4423683 v1, §2.7, §3

## Phase 1 scope (from source §3)

| Area | Phase 1 target | IDs |
|---|---|---|
| Semantic Layer | Core Purchasing business concepts | SL-01, SL-02, SL-03 |
| Business Vocabulary | Purchasing terminology and alternative expressions | SL-05, SL-06, SL-07, SL-08 |
| Business relationships | Core Purchasing relationships | SL-21 |
| Formula Engine | Purchasing calculations used through shared definitions | SL-09, SL-10 |
| Business Rules | Basic rules used through shared definitions | SL-09 |
| AI | Defined business knowledge usable by AI | SL-08, SL-17 |
| Data security and authorization | Existing data access permissions applied to AI queries | SL-13, SL-14, SL-15 |
| Admin screens | Basic definitions can be created and managed | SL-18, SL-19 (partly) |
| Extensibility | Foundation for new apps and customer-specific definitions | SL-04, SL-11, SL-12, SL-16 |

Later: advanced admin screens, AI-suggested definitions, comprehensive cross-app relationships. Not deferrable: tenant isolation, data security and permission checks.

## Architecture assessment questions (source §4)

Answered in the [Semantic Layer design](../design/semantic-layer.md#answers-to-the-sources-assessment-questions-4).

1. Is the current infrastructure suitable for building the Semantic Layer and Business Vocabulary?
2. Can business concepts, data relationships, calculations and rules be managed centrally?
3. Can Formula Engine and Business Rules be linked to the Semantic Layer?
4. How will AI use standard and customer-specific business knowledge?
5. How will tenant, company, business unit, location, role and data access permissions be applied to AI queries?
6. Is the current infrastructure sufficient to manage customer-specific business definitions?
7. What additional development does Phase 1 need?
8. What is the impact on the project plan and pilot date?

## Open questions for product

Answers of 2026-12-08 from the team. Not yet reflected in Confluence.

| ID | Question | Answer |
|---|---|---|
| Q-SL-1 | Is a §2.4 missing on page 03? | **In progress** — the Product Owner is still writing it. Re-sync page 03 when it appears. |
| Q-SL-2 | Minimum admin-screen capabilities for Phase 1 (SL-19)? | **Suspended.** The admin screens already exist and will be merged in the coming days; revisit SL-18 and SL-19 after the merge. |
| Q-SL-3 | Who verifies that two terms mean the same concept (SL-07)? | **Both** the vendor and the tenant admin. |
| Q-SL-4 | Content and retention of the AI audit record (SL-15)? | **Partly answered:** AI data access will go through MCP tools, and each tool call is the unit of audit. Record content is proposed in the gap matrix (epic S3). Retention: a scheduled job exports the records and then purges them after a fixed number of months — **the number of months and the export target are deferred** (decision later, not urgent). |

New questions from the design (2026-12-10), details in the [design doc](../design/semantic-layer.md#open-questions-for-product):

| ID | Question | Answer |
|---|---|---|
| Q-SL-5 | Confirm the proposed Phase 1 intent list | open |
| Q-SL-6 | Render answers from platform results without record data going to the model (proposed), or allow a model-written summary under a tenant policy? | open |
| Q-SL-7 | Business users get intents only in the MVP (proposed); keep the free-form assistant as "explore"? | open |
| Q-SL-8 | May the AI audit record keep the question text? | open |
| Q-SL-13 | Pilot with the local model only; cloud model only with the customer's written consent (KVKK)? | open |
