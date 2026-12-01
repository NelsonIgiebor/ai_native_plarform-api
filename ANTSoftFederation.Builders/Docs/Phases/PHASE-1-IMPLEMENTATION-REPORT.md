# Phase 1 implementation report

## Scope and architecture

Phase 1 adds AI-assisted application proposals to the existing `ANTSoftFederation.Builders` modular monolith. Generated applications use the existing Builder application, object, field, form, screen, menu, dashboard, workflow and publication models. The AI response is proposal data; it is not executable code and is never published automatically.

## Implemented flow

1. An authenticated user submits a prompt to the Builder AI scaffold endpoint.
2. The server checks tenant context, calls the configured AI provider, normalizes the response and validates generated objects, fields, native object relationships/cardinality, pages, navigation, dashboards, record-validation rules and workflow references.
3. The server stores a short-lived, tenant and owner scoped proposal with provider/model/prompt hash provenance.
4. An authorized user accepts that server-stored proposal. Acceptance creates Builder metadata and records an audit event. Generated object relationships use the native `BuilderRelationship` model and cardinality rules. Optional generated record-validation rules are bound to their proposed objects, saved disabled and versioned; they contain no actions. Repeated acceptance is idempotent for the same proposal.
5. Generated pages use native Builder definitions and existing validation. The user edits the draft through the existing Designer and must explicitly publish through the existing publishing flow.

The Angular entry point is the existing AntsoftBuilder application creation UI. Existing pre-built templates remain available alongside prompt-based generation.

## Security and validation

- Tenant users are constrained to the tenant claim; system administrators may select a tenant.
- Proposal reads and acceptance are scoped to tenant, owner and purpose.
- Proposal acceptance requires application-creation authorization.
- Generated keys, types, counts, page/object bindings, dashboard fields and workflow graphs are validated server-side.
- Generated record-validation rule operators, condition fields and typed values are validated against the proposed object fields. Rule actions and side effects are rejected, and accepted rules remain disabled pending explicit review.
- AI output cannot create arbitrary code, SQL, permissions, URLs, or unsupported workflow actions.
- When no tenant-specific provider is configured, AI features resolve to the platform's local Ollama model (`qwen3:8b` by default), including AI features outside the original designer allowlist. Explicit tenant policy settings remain applicable.
- The export runtime uses the existing published snapshot and API authorization. Paid-plan source-export authorization is checked server-side.

These are source-level findings. The required negative tenant-isolation and lifecycle tests have not been run in this work session; Phase 1 is therefore not certified complete.

## Database topology discrepancy

`docs/architecture/target-architecture.md` describes a PostgreSQL database per tenant. The current `TenantRuntimeContextFactory` instead opens the configured shared Builders PostgreSQL connection and passes the tenant ID into `TenantRuntimeDbContext`, which applies tenant query filters and write guards. This work did not change that topology. The discrepancy must be resolved through an approved architecture decision; cross-tenant negative tests are required before treating the shared-database model as proven isolated.

## Known limits and verification

- AI proposal generation and Builder metadata creation are implemented, but runtime behavior and cross-tenant denial require the user's verification.
- AI scaffolds may include bounded dashboards, validation-only rules, and simple approval workflows when useful to the request; all are reviewed in the proposal UI and the generated rules/workflows remain disabled/draft. Scaffold generation does not create permissions or integrations.
- The downloadable Angular source includes a documented Docker deployment path. It needs a reachable compatible API gateway and existing backend/data services; it does not export those services.
- Exported forms now render `User` fields as selectors populated by a published-application-scoped endpoint. It returns only active application member IDs and display names, and rechecks the caller's tenant and current application membership before returning options. This source change is unbuilt and unverified.
- Exported `File` and `UploadFile` fields upload files up to 10 MB through the gateway to Blob API storage scoped by the signed tenant and application claims. The generated client uses bearer-authenticated requests for upload and download, and the Compose Blob API service persists uploaded files in a named volume. This source change is unbuilt and unverified; the user's verification is still required.
- Generated Angular, Vue and React page buttons navigate only to visible menu destinations; external links require absolute HTTPS URLs with no embedded credentials. Invalid links and unsupported actions are disabled. Source-only and unverified.
- Builds and automated tests were not run, at the user's request. No production resources were changed in this work session.
