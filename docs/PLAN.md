# Documentation Plan & Tracker

Read this first in every documentation session (human or agent). Update the inventory and the log at the end of each session.

## Rules

- Never read anything under `D:\Work\uppaplatform\exclude` (outside the repos). Skip `code/_to_delete`.
- Docs are in English. Confluence (Turkish) is upstream and read-only for us.
- Jira: the gap matrix only *suggests* epics/stories; the team creates issues.
- The old `design-docs/` folder is discarded. Existing `AGENTS.md` files are hints only, until replaced by `CLAUDE.md`.
- Agent tooling: Claude Code (`CLAUDE.md`). Others later.
- Every claim about code cites a file path; unchecked claims are marked **UNVERIFIED**.

## Upstream sources

| Source | Confluence ID | Version read | Read on |
|---|---|---|---|
| 01. Ürün Vizyonumuz ve Hedefimiz | 1703937 | v2 | 2026-12-08 |
| 02. Canonical Model – İhtiyaç Analizi | 3768321 | v1 | 2026-12-08 |
| 03. Semantic Layer ve Business Vocabulary – İhtiyaç Analizi | 4423683 | v1 | 2026-12-08 |
| Şekil 1 – ERP Bağımsız Ortak Veri Modeli (whiteboard) | 3866625 | v6 | 2026-12-08 |
| Reference architecture v3.1 (PNG) | `code/docs/reference-architecture-v3.1.png`, outside git | — | 2026-12-08 |
| AI Platform MVP Detaylı Kapsam.xlsx (Product Owner) | claude.ai project file, uploaded 2026-12-08; gone from the project by 2026-12-10 — master location TBD (Q-MVP-5) | — | 2026-12-09 |

Sync routine: check page versions → re-read only changed pages → update requirement IDs (add / change / deprecate) → list affected design docs and gaps → deliver as one reviewable change.

## Inventory

Status: `not started` · `in progress` · `draft` · `review` · `current`

| ID | Doc | Path | Status | Depends on | Next action |
|---|---|---|---|---|---|
| D0 | Setup: map, plan, templates | `README.md`, `PLAN.md`, `templates/` | current | — | — |
| D1 | Code inventory (working notes) | `_work/inventory/{platform-core,builder-runtime,integration-knowledge-ai,clients}.md` | current (2026-12-08) | — | Re-run for an area when its code changes a lot |
| D2 | Glossary | `product/glossary.md` | draft | D1 | Fill remaining `TBD` code names |
| D3 | Requirements catalog (PV 13, CM 21, SL 21, MVP 18) | `requirements/*.md` | draft | — | Q-CM-1..4 and Q-SL-3 answered in chat; check they reach Confluence at next sync. Open: Q-SL-1 (§2.4 in progress), Q-SL-2 (suspended until the portal joins), Q-SL-4 retention period and export target (deferred, not urgent) |
| D4 | Platform overview + whiteboard | `architecture/overview.md`, [whiteboard](https://claude.ai/artifact/PezYeMPM2QN58A3ziuXzoC) | draft | D1, D3 | Team review |
| D5 | Canonical Model design | `design/canonical-model.md` | draft | D1, D3, D4 | Team decides ADR-001 and ADR-002 (written, proposed); answer Q-T1..6 |
| D6 | Gap matrix + suggested epics | `status/gap-matrix.md` | draft | D5 | Team creates Jira epics; add keys |
| D6b | Known issues and traps | `status/known-issues.md` | draft | D1 | Triage High items (KI-01, 02, 03, 20, 21, 22) |
| D7 | `CLAUDE.md` for api, builder, designstudio | repo roots; old `AGENTS.md` now point to them | draft | D1, D4 | Commit in builder and designstudio; Api blocked by `.gitignore` |
| D10 | Authorization and data access design | `design/authorization-and-data-access.md` | draft (verified 2026-12-10: 55 claims, 13 corrected) | D1, MVP-07 | Team reviews phase A (MVP-07 window 10–24.12.2026); decide Q-AU-1..5 |
| D1b | Inventory: authorization; organization and workflow | `_work/inventory/{authorization,organization-workflow}.md` | current (2026-12-10, master 9c9a34e) | — | — |
| D13 | Deployment models (SaaS, on-prem, hybrid) | `architecture/deployment-models.md` | draft (2026-12-10) | D1, D4 | Verify; product answers Q-OP-1..4, 6, 7 (Q-OP-1 decides whether the integration agent is on the critical path) |
| D12 | Semantic Layer + AI intent catalog design | `design/semantic-layer.md` | draft (verified 2026-12-10: ~55 claims, 13 corrected) | D1, D3, D10 | PO answers Q-SL-5..8 (intent list by mid-January); team review |
| D11 | ADR-004 organization and delegation | `adr/ADR-004-organization-and-delegation.md` | proposed (2026-12-10) | D1b, D10 | Team decision; answer Q-ORG-1..6; then G1 stories for MVP-06/08/09 |
| D9 | ADR-001 shared entities, ADR-002 standard operations | `adr/` | proposed | D5 | Team decision; then set status `accepted` and update D5 |
| D8 | Independent verification of D4–D7 | — | current | D4–D7 | Done 2026-12-08: ~170 claims checked, 22 corrections applied |

Next, when a task needs them: ADR-005 record attributes and data scopes (from authorization design §3, after ADR-004 is decided) · ADR-007 integration agent (if Q-OP-1 says SaaS) · ADR-003 (one connector framework) · ADR-006 (modular projects) · AI Gateway and AI authorization · Metadata repository/runtime · Multi-tenancy and security · project READMEs · getting-started guide.

## Open items

- `Api/.gitignore` ignores `*.md`, `docs/` and `AGENTS.md`, so nothing in this folder is committed yet. Needs a team decision before docs can go into PRs.
- Team decision list (Turkish, Claude Doc): [uppaplatform — Karar Bekleyen Konular](https://claude.ai/artifact/8GMY3J6WDxAmRYFX6uPQy2). Collects the open questions for the PO and the team, each with our proposal and a Karar dropdown. When an item is decided, record it in the English docs (requirements answers, ADR status, gap matrix) and set the row in the doc.
- Team approval of the documentation strategy (Claude Doc "uppaplatform — Dokümantasyon Stratejisi Önerisi").
- Owner of the English doc set: TBD.
- Branch `feature/logo-b2b-v2` (adapter SDK, Logo B2B, tests, KI-02 and KI-22 fixes) is not merged; docs describe `master` and mark branch facts.
- `Clients/SortePlatformPortal` (admin portal, incl. business-knowledge admin screens) joins the project about a week after 2026-12-08. Then: inventory it, add its `CLAUDE.md`, update the overview, and revisit SL-18/SL-19 (Q-SL-2).
- Reference architecture PNG lives outside git (`code/docs/`): copy into `architecture/` when docs are committed.

## Session log

- 2026-12-08 — Strategy drafted and shortened for the team (Claude Doc). Created this structure. Code inventory by 4 parallel agents (platform core, builder/runtime, integration/knowledge/AI, clients). Wrote requirements catalog, glossary, platform overview + whiteboard, Canonical Model design, gap matrix, known issues, 3 × `CLAUDE.md`. Independent verification: ~170 claims checked against code, 3 wrong and 16 imprecise claims and 2 omissions fixed. Code snapshot moved to master 5aa9099.
- 2026-12-08 (evening) — Wrote ADR-001 and ADR-002 (proposed); they had only been named as candidates. Checked master ff0cbee: package versioning and PortalWeb cleanup only, no change to documented facts.
- 2026-12-08 (late) — Recorded team answers to Q-CM-1..4 and Q-SL-1..4 in requirements, design, ADRs and gap matrix. New open: Q-CM-6 (budget ownership), Q-SL-4 retention.
- 2026-12-08 (late) — Q-CM-6 answered (budget mastered in platform). Q-SL-4: scheduled export + purge, period open. SortePlatformPortal confirmed as the admin portal, joining in about a week.
- 2026-12-10 — Added requirements/mvp-scope.md (MVP-01..18 from the PO's spreadsheet). Decisions: Phase 1 entity set = union of MVP-13 objects and Q-CM-4; rules engine exists and is extended; Logo via MaliAdaptör (ADR-002 updated). New epics S5, M1, G1, O1. Open: Q-MVP-1..6, Q-T4 (MaliAdaptör purchase-side endpoints), Q-T7 (SaaS reachability), Q-T8 (MaliAdaptör ownership/licensing).
- 2026-12-10 — Wrote design/authorization-and-data-access.md from two new inventories (authorization; organization and workflow). Added KI-51..65; epics A0 (authorization fixes, now) and S2 rewritten; G1 widened. Next: ADR-004 organization model.
- 2026-12-10 — Applied the authorization design verification (55 claims, 13 corrected). Wrote ADR-004 (one organization model from the HR module tables, one delegation model; proposed) with Q-ORG-1..6; added KI-66. Renumbered ADR candidates: ADR-005 record attributes and data scopes, ADR-006 modular projects (was "ADR-004" in the ADR index).
- 2026-12-10 — Wrote design/semantic-layer.md (semantic model, one expression language, semantic query service, closed intent catalog with 12 proposed purchasing intents, per-intent MCP tools, audit). Checked Confluence: pages unchanged since 2026-12-07; no AI catalog document found (Q-MVP-4 stays open). Added KI-67..70. Noted: a staged, uncommitted `Api/.gitignore` change removes the `*.md`, `/docs/*` and `AGENTS.md` ignores (unblocks docs) and also the `appsettings*.json` ignores (KI-01 risk).
- 2026-12-10 — Wrote architecture/deployment-models.md (one codebase with SaaS/on-prem profiles, release bundle, per-install secrets, migrator, signed template import, local AI, integration agent for hybrid). Blocker found: secrets in images and shared keys make any on-prem delivery unsafe until KI-01/KI-05 are fixed. New epic H1 (candidate), ADR-007 candidate; Q-T7 has a proposal.
- 2026-12-10 — Created the Turkish decision list as a Claude Doc (6 priority items, 20 product questions with the proposed AI question list, 13 team questions, 5 security items, deferred items).
