---
title: Requirements Catalog
status: draft
owner: TBD
last_verified: 2026-12-10
sources:
  - confluence: 1703937 (v2)
  - confluence: 3768321 (v1)
  - confluence: 4423683 (v1)
---

# Requirements Catalog

English, ID-based requirements derived from the Product Owner's Turkish Confluence pages (space `AIN`). Confluence stays the source of product intent; this catalog makes it precise, traceable and usable by developers and agents. Jira tasks reference these IDs.

| File | Prefix | Source page | Count |
|---|---|---|---|
| [product-vision.md](product-vision.md) | `PV` | 01. Ürün Vizyonumuz ve Hedefimiz (1703937 v2) | 13 |
| [canonical-model.md](canonical-model.md) | `CM` | 02. Canonical Model – İhtiyaç Analizi (3768321 v1) | 21 |
| [semantic-layer.md](semantic-layer.md) | `SL` | 03. Semantic Layer ve Business Vocabulary – İhtiyaç Analizi (4423683 v1) | 21 |
| [mvp-scope.md](mvp-scope.md) | `MVP` | "AI Platform MVP Detaylı Kapsam.xlsx" (Product Owner, 2026-12-08) — 18 MVP work areas with acceptance criteria, pilot 31 May 2027 | 18 |

## Fields

Each requirement has: **Statement** (what the platform shall do), **Why** (when the source gives a reason), **Acceptance criteria (proposed)** (added by the dev team to make the statement testable; to be confirmed), **Phase**, **Maturity**, **Source** (page ID, version, section), **Related**.

**Phase**
- `P1` — delivered in Phase 1 (Purchasing app on Logo ERP).
- `P1-foundation` — the Phase 1 architecture must make it possible; full delivery later.
- `Later` — explicitly deferred by the source.
- `Vision` — product direction without a phase; detailed by CM/SL requirements.

**Maturity**
- `guideline` — taken from a Confluence page that is still a guideline and may change.
- `agreed` — confirmed by product and tech; safe to build against.

All requirements are `guideline` today. Agents and developers must not treat `Vision` or `Later` items as committed work.

## Rules

- IDs are never reused or renumbered. A removed requirement keeps its ID and is marked `deprecated` with the source version that removed it.
- When a Confluence page changes, update the affected requirements and the version in the file's front matter, and note which design docs and gaps are affected.
- Examples in the source (field lists, formulas, ERP table names) stay examples unless the source makes them normative.

## Open questions for product

The Product Owner answers in Confluence; we update the catalog after. Answers given in chat on 2026-12-08 are recorded in each file and still need to reach Confluence.

| ID | Question | State |
|---|---|---|
| Q-CM-1 | Customer-specific data fields in Phase 1? | answered: yes |
| Q-CM-2 | Simulated ERP adapter acceptable as the "different ERP" test? | answered: yes |
| Q-CM-3 | Which system masters which Purchasing data? | answered: Logo masters material and account; platform masters purchase requests; purchase orders created in the platform and pushed to Logo |
| Q-CM-4 | Phase 1 entities? | answered (widened 2026-12-10): the 8 MVP business objects + unit, warehouse, company, budget; more later |
| Q-SL-1 | Missing §2.4 on page 03? | in progress at product |
| Q-SL-2 | Minimum admin-screen capabilities for Phase 1? | suspended until the admin screens are merged |
| Q-SL-3 | Who verifies that two terms mean the same concept? | answered: both vendor and tenant admin |
| Q-MVP-1…8 | MVP scope questions (MVP-11/12 overlap, MVP-03 purpose, organization model, missing source docs, spreadsheet location, Jira vs Linear, calendar re-baseline) | open — see [mvp-scope.md](mvp-scope.md#open-questions) |
| Q-SL-5…8, 13 | Intent list, model sees record data or not, explore mode, question text in audit, cloud model and KVKK | open — see [semantic-layer.md](semantic-layer.md) |
| Q-SL-4 | AI audit record content and retention? | partly answered: MCP tool calls are the audit unit; a scheduled job exports and purges after N months — N and export target deferred (not urgent) |
