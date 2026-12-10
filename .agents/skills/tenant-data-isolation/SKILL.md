---
name: tenant-data-isolation
description: Design or review database-per-tenant PostgreSQL data access, provisioning, migrations, and pgvector retrieval in ANTSoftFederation.
---

# Tenant data isolation

Use this skill when changing tenant provisioning, tenant database access, Builder runtime persistence, knowledge ingestion, embeddings, or vector search.

## Required invariants

- `PortalDb`/MasterDb is the control plane and stores tenant registry, users, roles, memberships, templates, and provisioning metadata.
- Each tenant has a dedicated PostgreSQL database. The Portal provisions it, applies tenant migrations, enables pgvector, seeds it, and records success/failure.
- Builder runtime contexts resolve the tenant from authenticated claims plus the Portal registry. A client-supplied tenant id cannot override the authenticated tenant unless the caller is an explicitly authorized system administrator.
- Tenant runtime entities, issue/document content, chunks, and embeddings use the tenant runtime context and never the shared Builder metadata context.
- Vector searches filter by authorized tenant and permission scope before ranking. Preserve source URI, document id, chunk ordinal, and indexing status.

## Safe implementation pattern

- Reuse `TenantRuntimeContextFactory` and the existing per-tenant migration lock.
- Configure Npgsql with `UseVector`, map vectors to an explicit dimension, and create an appropriate vector index in a tenant migration.
- Make provisioning idempotent and observable. Do not silently fall back to a shared database.
- Keep embedding-provider integration behind an abstraction. Do not add an arbitrary outbound URL or API-key pass-through for tenant content without a documented provider and governance decision.

## Validation checklist

- Build the affected project and the solution.
- Verify tenant migration generation and model snapshot.
- Verify a vector query rejects a mismatched tenant claim and returns only indexed rows for the authorized tenant.
- Verify Portal provisioning failure leaves a visible failed/inactive status and does not expose a partially initialized tenant as active.
