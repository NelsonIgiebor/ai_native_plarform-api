# Uppa Platform — Documentation

Platform-wide documentation for the Uppa AI-native enterprise application platform.
Repo-specific notes live in each repository's `CLAUDE.md`.

## Start here

| Doc | Answers | Status |
|---|---|---|
| [PLAN.md](PLAN.md) | What exists, what is next, in which order (documentation work tracker) | current |
| [product/glossary.md](product/glossary.md) | Turkish business term ↔ English term ↔ name in code | draft |
| [requirements/README.md](requirements/README.md) | Every product requirement with an ID, phase, maturity and source — Confluence pages and the MVP scope (MVP-01..18) | draft |
| [architecture/overview.md](architecture/overview.md) | How the platform fits together; reference layers mapped to real projects ([whiteboard](https://claude.ai/artifact/PezYeMPM2QN58A3ziuXzoC)) | draft |
| [architecture/deployment-models.md](architecture/deployment-models.md) | SaaS, on-premise and hybrid: one codebase with deployment profiles, release bundle, secrets, upgrades, integration agent | draft |
| [design/canonical-model.md](design/canonical-model.md) | ERP-independent common data model: current state, target design, gap | draft |
| [design/authorization-and-data-access.md](design/authorization-and-data-access.md) | Who may see and do what: tenant, roles, organization scopes, AI, reports, audit of denials | draft |
| [design/semantic-layer.md](design/semantic-layer.md) | Business concepts, vocabulary, one expression language, semantic queries and the closed AI intent catalog | draft |
| [status/gap-matrix.md](status/gap-matrix.md) | Requirement → design doc → gap → suggested epic/story | draft |
| [status/known-issues.md](status/known-issues.md) | Defects and traps found in the code (security, broken flows, drift) | draft |
| [adr/README.md](adr/README.md) | Architecture decisions: ADR-001 shared entities, ADR-002 standard operations, ADR-004 organization and delegation | proposed |

## Sources of truth

- **Product intent:** Confluence space `AIN` (Turkish), maintained by the Product Owner. Never edited from here; we adapt when it changes.
- **Technical truth:** this folder and the code. A code change that affects a doc updates it in the same PR.

## Conventions

- English, plain and specific. Small files, one capability per design doc.
- Every requirement, design and ADR doc starts with front matter (see [templates/](templates/)); index pages (this README, `PLAN.md`, `adr/README.md`) do not.
- Claims about code cite a file path. Anything not checked against code is marked **UNVERIFIED**.
- Requirement IDs (`PV-`, `CM-`, `SL-`) are never reused. Removed requirements are marked `deprecated`, not deleted.
- Diagrams are Mermaid, so they render on GitHub and agents can read them as text.
- `_work/` holds working notes (e.g. raw code inventory). Not authoritative; facts move into real docs.
