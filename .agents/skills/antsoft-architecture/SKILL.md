---
name: antsoft-architecture
description: Maintain and extend the ANTSoftFederation metadata-driven platform across its Portal control plane, Builder tenant runtime, Aspire AppHost, and Angular native-federation clients.
---

# ANTSoftFederation architecture

Use this skill for architecture, planning, or cross-cutting changes in the ANTSoftFederation repository.

## Non-negotiable boundaries

- Keep the solution name and domain `ANTSoftFederation`; do not introduce sample domains.
- `ANTSoftFederation.Portal` owns the control plane: tenants, memberships, roles, applications, modules, and tenant database registry.
- `ANTSoftFederation.IdentityServer` owns SSO/OIDC, token management, external identity providers, and MFA.
- `ANTSoftFederation.Builders` owns metadata-driven building and tenant runtime data.
- Tenant runtime data must resolve to the requesting tenant's dedicated PostgreSQL database. Do not place tenant records, issues, knowledge chunks, or embeddings in a shared control-plane database.
- `ANTSoftFederation.AppHost` is the only Aspire composition root. Preserve RabbitMQ, Redis, PostgreSQL/pgvector, observability, and existing service boundaries.
- Preserve the existing Angular Portal, native Module Federation shell/remotes, and Builder clients. This is not a micro-frontend rewrite.

## Data and AI rules

- PostgreSQL is the relational store and pgvector is the embedding store. Every vector query must enforce tenant and permission scope and retain document/chunk provenance.
- Tenant creation is a Portal operation: register the tenant in the master/control-plane database, provision a dedicated database, run the tenant migrations including the `vector` extension, seed the tenant, and record provisioning status.
- RabbitMQ is used for cross-service events and asynchronous work; do not hide cross-boundary writes in UI code.
- Never send tenant content to a configurable external embedding endpoint without an explicit provider, data-governance, and secret-management design.

## Frontend rules

- Target the repository's current Angular baseline; use standalone components, signals, Signal Forms where supported, TailwindCSS, and the ng-forge dynamic forms packages.
- Do not add or reintroduce Formly. Native federation remains the integration mechanism.
- Keep metadata-driven UI contracts compatible with `@ng-forge/dynamic-forms`, Material integration, and WebMCP safety boundaries.

## Change workflow

1. Read `AGENTS.md` and the relevant documents under `docs/architecture` and `docs/plans`.
2. Identify whether the change belongs to Portal/control plane, Identity, Builder/tenant runtime, AppHost, or a client.
3. Update the plan and architecture notes before broad implementation.
4. Validate with the narrowest relevant build/test, then the solution build. For distributed changes use Aspire commands and report unhealthy optional resources separately from application failures.
