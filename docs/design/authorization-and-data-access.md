---
title: Authorization and Data Access — Design
status: draft
owner: TBD
last_verified: 2026-12-10
code_snapshot:
  api: master 9c9a34e (2026-12-09)
sources:
  - requirements: ../requirements/mvp-scope.md (MVP-01, MVP-07, MVP-14, MVP-16, MVP-17)
  - requirements: ../requirements/semantic-layer.md (SL-13, SL-14, SL-15)
  - inventory: ../_work/inventory/authorization.md, organization-workflow.md (2026-12-10)
requirements: [MVP-07, MVP-17, MVP-01, MVP-14, MVP-16, SL-13, SL-14, SL-15, PV-12]
---

# Authorization and Data Access — Design

**Where we stand:** tenant isolation, CRUD permissions per app and object, record grants and field rules exist and are enforced on the server for records, queries, dashboards and AI. AI reads already run as the user through one query service. What is missing for MVP-07: an **organization dimension** (company, department, location, owner), a link between Portal users and app permissions, recording of **denied attempts**, and several defects that weaken what exists — revoked grants still work, the "Tenant Admin" role name does not match, and scheduled report exports bypass record rules.

**Proposal:** one data-access enforcement point in Builders that every channel uses (screens, API, reports, exports, AI, scheduled jobs); records carry owner and organization attributes; grants get a **data scope** (own, department, department subtree, company, location, all); every denial and every permission change is audited. Ship the defect fixes now (MVP-07 window, 10–24 December 2026); the organization dimension follows the organization-model decision (ADR-004 candidate).

## Requirements covered

| Source | Requirement (short) | Acceptance it must pass |
|---|---|---|
| MVP-07 | Roles with screen view / create / view / edit / delete permissions | A role limits the screens and actions a user reaches |
| MVP-07, MVP-01, SL-13 | Tenant isolation through screen and API | A user of A cannot reach B's records or files, even by direct link |
| MVP-07, SL-13 | Organization-based access within a tenant | Users cannot reach departments or purchasing records they are not authorized for |
| MVP-07, MVP-14, MVP-16, SL-13, SL-14 | AI uses the user's permissions, enforced by the platform | AI does not query, answer with, or act on unauthorized records; the same question returns different results for users with different permissions |
| MVP-07, MVP-16 | Reports and exports respect permissions | Report screens and Excel/PDF exports contain no unauthorized records |
| MVP-07, MVP-17 | Denied attempts are blocked and recorded | Unauthorized attempts through screen, API, AI and reporting appear in the history |
| MVP-17 | Attachments only for authorized users | An unauthorized user cannot open or download an attachment |
| MVP-17, SL-14 | Enforcement server-side everywhere | Tenant ID and permissions are applied on the server for screen, API, report and AI access |
| SL-13 | Permission dimensions | tenant, company/business unit, location, department, role, application, record, field, action |
| SL-15 | AI access is auditable | Each AI query or action produces an audit record |
| MVP-07 | Job title per user | A title can be assigned and shown |

## Current state

Facts from `master` (`9c9a34e`). `B/` = `Api/UppaFederation.Builders/`, `P/` = `Api/UppaFederation.Portal/`. Details and more evidence: [`_work/inventory/authorization.md`](../_work/inventory/authorization.md).

### Three kinds of login

| | Portal users | Builder workspace users | Builders application users |
|---|---|---|---|
| Who | Platform operators, tenant admins, designers | Individual designers in a builder workspace (self-signup) | End users of published apps |
| Table / login | `User` in Portal DB; `/auth/login` | `BuilderApplicationUser` + `BuilderWorkspaceAccess`; workspace login | `BuilderApplicationUser`; app-user login, separate credentials |
| Roles | Global roles (SystemAdmin, Admin, Tenant Admin, Designer, Integrator, User…) — no tenant scope | BuilderAdmin, BuilderEditor, BuilderViewer | Tenant-wide app roles + groups + memberships per app |
| Revocation | Portal re-checks user, lock and company on every Portal request (`P/ApplicationServiceExtensions.cs:105-145`); Builders does not (KI-55) | `SecurityVersion` and access-row check on every request (`B/Bootstraping/ApplicationServiceExtensions.cs:229-272`) | `SecurityVersion` bump revokes at once (`B/Services/BuilderApplicationUserService.cs:109,204`) |
| Data rights in apps | **None** — grants can name only app users, groups or app-role keys (`B/Endpoints/TenantAccessEndpoints.cs:306-323`) | Design rights; cannot write records outside designer paths | Through grants |

Only companies are synced from Portal to Builders, not users (`B/Services/PortalCompanyTenantSyncHandler.cs:12-35`). No user table has a department, manager, location or job title; those exist only as business data in the two organization models described under [How a data request is checked today](#how-a-data-request-is-checked-today).

### How a data request is checked today

```mermaid
flowchart LR
  R[Request] --> T{Tenant claim<br/>= request tenant?}
  T -- no --> D1[403]
  T -- yes --> A{SystemAdmin or<br/>tenant admin?}
  A -- yes --> OK[Allowed: all records, all fields]
  A -- no --> G{Grant on app/object<br/>for the action?}
  G -- yes --> F[All records of the object]
  G -- no --> RG{Record-scoped grants?}
  RG -- yes --> S[Only granted records]
  RG -- no --> D2[403]
  F --> FF[Field filter: readRoles / writeRoles]
  S --> FF
```

- Tenant: JWT claim, `TenantAccessEndpointFilter` (`B/Services/TenantAccessEndpointFilter.cs:55-59`), EF query filters (`B/Data/BuilderDbContext.cs:461-495`; runtime tables `B/Data/TenantRuntimeDbContext.cs:22-29`). One shared database, no row-level security.
- Permissions: `BuilderPermission` (app or object, action `read|create|update|delete`, optional record id) + `BuilderPermissionGrant` (subject `user|group|role`) (`B/Services/BuilderAuthorizationService.cs`). Default deny for non-admins.
- Records: visible by table-wide grant, or one permission row **per record** assigned by hand. No owner rule: records inherit a `CreatedByUserId` column (`B/Data/Entities/BuilderEntity.cs:10-11`), but record creation never sets it (`B/Services/TenantRecordService.cs:30`); the creator survives only as the audit actor. So a user with only `create` cannot re-read their record later (inferred).
- Fields: `readRoles`/`writeRoles` on the field configuration; empty means open (`B/Services/FormRuntimeService.cs:191-221`).
- Organization: **no company, department or location filter anywhere** in data access. Organization data exists in two unconnected models — the HR module (`B/Data/Entities/Hr/Department.cs`, `Personnel.cs`, `JobTitle.cs`: department hierarchy, manager, job title, an org chart at `B/Endpoints/Hr/ManagerChildrenEndPoints.cs:11-55`) and the purchase template's `departments`/`employees` records (department, job title, manager, approval limit, and `portal-user-id` linking an employee to a login; `B/Data/BuiltInPurchaseTemplate.cs:260-276`). Neither is used for authorization; the template data only routes purchase approvals. ADR-004 decides which to build on.

### Enforcement by channel

| Channel | Enforced on the server | Gap |
|---|---|---|
| Records (create, read, update, delete, links) | Yes (`B/Services/TenantRecordService.cs:127-262`; links `B/Services/TenantRelationshipService.cs:29-30,78-79,95-96`) | List reads only the latest 1,000 records, then filters |
| `/records/query` | Yes, grants pushed into SQL (`B/Services/DynamicQueryService.cs:13-57`) | — |
| Published menus and app definition | Menus by `PermissionKey`; the whole app returns 403 if **any** object is unreadable (`B/Endpoints/PublishedApplicationEndpoints.cs:9-79`) | No screen permission; all-or-nothing app load |
| Reports | Run goes through the query service; definitions of published apps visible to every tenant user (`B/Endpoints/ReportingEndpoints.cs:11-51`) | No report permission |
| Exports (Excel, CSV, PDF) | Client-side, from rows the server already filtered | No export permission or audit |
| **Scheduled report CSV** | **Built as a synthetic SystemAdmin**; full CSV downloadable by app editors and e-mailable to any address in the job (`B/Services/ScheduledJobActionDispatcher.cs:292-345`). Today the job always fails before writing, because the runtime context factory needs an HTTP user and there is no run-now endpoint (`B/Services/TenantRuntimeContextFactory.cs:9-18`) | Would bypass record and field rules as soon as the failure is fixed |
| Workflow tasks | Assignee, role member or delegate; **unassigned tasks can be decided by anyone who can read the object** — even with a read grant on a single record of it (`B/Services/TenantWorkflowRuntimeService.cs:307-359`; `B/Services/BuilderAuthorizationService.cs:71-78`) | No `approve` permission |
| AI: published assistant, AG-UI, MCP | Run as the user through the query service; MCP read-only, ≤ 8 fields, ≤ 100 rows (`B/Services/PublishedApplicationAiService.cs`, `PublishedApplicationMcpTools.cs`) | Usage rows and MCP log lines exist, but which records the AI read is not audited |
| Knowledge chat | Tenant only; any tenant user can add, publish, search (`B/Endpoints/KnowledgeEndpoints.cs:12-24`) | No document access control |
| Files | BlobApi: tenant match, app-user token for app files (`Api/UppaFederation.BlobApi/BlobApi.cs`) | Not tied to record access; routes and tokens broken (KI-21, KI-23) |
| Automation (workflows, rules, webhooks, jobs) | Workflow connector actions and scheduled reports run as a synthetic SystemAdmin; rule-triggered `connector.execute` actions run with no user and most likely fail the permission check (KI-74) | Acceptable for system writes, not for user-visible output |

### Denials and audit

- Denials return 403. Thrown denials are logged as errors with path and trace id only — **no user or tenant** (`B/Program.cs:55-90`); plain `Forbid()` results are not logged. **No denial reaches the audit table.**
- `BuilderAuditEvent` (TenantId, EventType, ResourceType, ResourceId, ActorId, DataJson, CorrelationId, CreatedAt) records record changes, workflow and purchase decisions, delegations and approval policies, rules, connectors, publishing, app activation and deletion requests, source export, knowledge documents, HR changes and AI proposal accepts. AI calls also leave a usage row (`B/Services/AiUsageMeter.cs:100-117`) and MCP tool calls a log line with user and argument hash (`B/Services/PublishedApplicationMcpTools.cs:49-55`) — building blocks for SL-15, but neither says which records were read. **Not** recorded: record reads, report runs, client-side exports, logins, and every permission, grant, role or membership change.
- `POST /audit-events` lets any tenant user write events and `GET` returns all of them (`B/Endpoints/AuditEndpoints.cs:10-16`).

### Defects found (added to known issues)

| KI | Sev | Defect |
|---|---|---|
| KI-51 | High | Revoked grants and deleted permissions keep granting access: delete only marks `RecordState`, and authorization does not filter it — except permission state in `HasMenuPermission` (`B/Endpoints/TenantAccessEndpoints.cs:291-297,326-332`; `B/Services/BuilderAuthorizationService.cs:23-148`; also `B/Services/BuilderMetadataService.cs:1246,1253`) |
| KI-52 | High | Portal role "Tenant Admin" vs 29 strict `IsInRole("TenantAdmin")` checks in 21 files (8 other checks already accept both spellings): tenant admins get 403 on access and app-user administration while the UI offers it (`B/Services/BuilderAuthorizationService.cs:165`, `B/Endpoints/TenantAccessEndpoints.cs:335`) |
| KI-53 | High | Scheduled report CSV is built as SystemAdmin and can be e-mailed anywhere; today the job always fails first, so scheduled reports are broken and the exposure goes live once that is fixed (`B/Services/ScheduledJobActionDispatcher.cs:292-345`) |
| KI-54 | Medium | Any tenant user can write arbitrary audit events under their own identity and read all of them (`B/Endpoints/AuditEndpoints.cs:10-16`) |
| KI-55 | Medium | Builders does not re-check a Portal user's lock or deactivation; access lasts until the token expires (≤ 60 min) |
| KI-56 | Medium | Unassigned workflow tasks can be decided by any reader of the object, even one with a single record grant |
| KI-57 | Low | Knowledge documents have no access control |

## Target design

### 1. One enforcement point for data access

Every read and write of business data — screens, REST API, reports, exports, dashboards, AI tools, scheduled jobs — goes through **one data-access service** in Builders, the evolution of today's `DynamicQueryService` + `BuilderAuthorizationService`. It answers one question: *for this principal, this action and this object, which records and which fields?* It returns a query predicate and a field set, never a yes/no on loaded data.

```mermaid
flowchart LR
  subgraph Channels
    UI[Screens / API]
    REP[Reports and exports]
    AI[AI intents / MCP tools]
    JOB[Scheduled jobs<br/>run as their owner]
  end
  UI --> PEP
  REP --> PEP
  AI --> PEP
  JOB --> PEP
  PEP["Data-access service<br/>tenant → role/permission → data scope → record → field"] --> DB[(Records)]
  PEP -- every denial --> AUD[(Audit: access.denied)]
```

Check order, matching MVP-07: **tenant → role and permission → organization (data scope) → record → field**. AI is not a separate dimension but a **channel**: it gets exactly the user's rights, enforced by the same service (SL-14).

### 2. Identity: who the users are (decision for MVP)

- **Builder workspace users** keep their own login; they design apps and need no business-data rights.
- **Business users of apps** (requesters, approvers, buyers) are Builders application users: they already have per-app memberships, roles, groups and instant revocation. They get an **organization profile**: company, department, manager, location, job title (MVP-06, MVP-07 item 7). **This path does not work today (KI-71):** the gateway blocks app-user sign-in, and workflow, approval, report, dashboard and notification endpoints accept only Portal and workspace tokens. Phase A opens sign-in at the gateway and gives those runtime endpoints a policy that accepts app users, with the same app and tenant checks the published-runtime endpoints use. The profile's source is the organization model of [ADR-004](../adr/ADR-004-organization-and-delegation.md): a person record linked to the user.
- **Portal users** are platform operators, tenant admins and designers. Their role names are normalized once, at token validation in Builders (claims transformation), so "Tenant Admin", "TenantAdmin" and similar map to one role, or every check uses the tolerant helper `BuilderRoleNames.IsTenantAdmin` that 8 checks already use (fixes KI-52). Builders re-checks a Portal user's status through a short-lived cache fed by a Portal event (user locked or deactivated), instead of waiting for token expiry (KI-55).
- Long term (not MVP): one tenant user directory for both, the role intended for `Identity.Api`. Open question Q-AU-1.

### 3. Organization dimension: record attributes and data scopes — ADR-005 candidate

**Record attributes.** Every record gets system columns, not JSON keys, so they can be indexed and filtered in SQL:

| Column | Set from | Used for |
|---|---|---|
| `OwnerUserId` | creator (populate the existing `CreatedByUserId`; backfill old records from audit events), or a mapped user field | "own records" scope; owner can always read what they created |
| `CompanyId` | creator's profile, or a mapped field; for ERP records the source company (MVP-10, MVP-13) | company / business unit scope |
| `DepartmentId` | creator's profile, or a mapped field (e.g. a purchase request's requesting department) | department scope |
| `LocationId` | creator's profile, or a mapped field | location scope |

Which field sets each attribute is declared per object in metadata (default: the creator's profile). For shared entities (ADR-001) the same columns apply.

**Data scopes on grants.** A grant keeps its subject (user, group, role) and permission (object + action), and gains a scope:

| Scope | Records visible |
|---|---|
| `own` | `OwnerUserId` = me |
| `department` | `DepartmentId` = my department |
| `department-tree` | my department and its sub-departments |
| `company` | `CompanyId` in my companies |
| `location` | `LocationId` in my locations |
| `all` | all records of the object in the tenant (today's table-wide grant) |

The service combines a user's grants with OR and turns them into one SQL predicate. Manual record grants stay for exceptions (sharing one record). This covers MVP-07 criterion 4 without one permission row per record.

**Actions.** Add `approve` and `export` to `read|create|update|delete`; connector `execute` becomes creatable too. A workflow task can be decided only by its assignee or a valid delegate, never by any reader (fixes KI-56).

**Sensitive fields.** The canonical catalog marks fields such as cost, price and salary `sensitive`; sensitive fields are **hidden by default** unless a field permission grants them. Non-sensitive fields keep today's open default.

### 4. Reports, exports and scheduled jobs

- Report runs and exports go through the data-access service. Export becomes a **server-side** endpoint that needs the `export` permission and writes an audit event (MVP-07 criterion 7).
- Scheduled jobs that produce user-visible output run **as their owner**, with the owner's permissions; e-mail recipients must be users with access to the result, or the job sends a link instead of an attachment (fixes KI-53).
- Automation that changes data (workflow and rule actions) keeps a system identity, and every change is audited with the triggering user.

### 5. AI

- AI tools (MCP tools, which MVP-14 calls intents) call the data-access service as the signed-in user; they never get credentials, SQL or a system identity. Existing paths already do this.
- Each tool call writes one audit record: user, tenant, app, tool, sanitized arguments, scope applied, objects and fields returned, record ids, row count, outcome (SL-15, Q-SL-4).
- Knowledge documents get an access list (role or group) before the AI assistant may use them; until then, knowledge chat is limited to tenant admins (KI-57).

### 6. Denials and audit

- The data-access service and the tenant filter write **`access.denied`** events: actor, tenant, app, channel (screen, API, report, export, AI, job), resource, action, reason, correlation id. A small middleware logs every other 403 with user and tenant. This meets MVP-07 criterion 8.
- Permission, grant, role, group and membership changes are audited (`access.grant.created`, `access.grant.revoked`, …).
- `/audit-events`: no client writes; reads for tenant admins only (fixes KI-54). Audit rows are append-only.

### 7. Files

Attachments belong to a record. Reading or downloading one requires **read on that record**, checked by Builders; BlobApi serves files only for a short-lived token that Builders issues after the check (MVP-17 criterion 3). Fix the BlobApi routes and token settings (KI-21, KI-23) as part of this.

### 8. Tenant isolation at the database

Keep today's three layers (claim, filter, EF query filters) for the MVP. Add PostgreSQL row-level security on runtime tables later, following the pattern already written in `Identity.Api` (`Persistence/001_initial.sql`). Not needed for MVP acceptance, but it is the defence against a missed filter.

## Alternatives considered (organization-based access)

| Option | For | Against |
|---|---|---|
| Manual record grants (today) | Exists | One permission row per record; does not scale; nothing automatic on create |
| **Record attributes + data scopes on grants** (proposed) | Covers own/department/company/location in SQL; reuses today's grant model; indexable | New columns and metadata for attribute mapping; depends on the organization model |
| Policy engine (OPA, Cedar) with attribute-based rules | Very expressive | New runtime and language; hard to turn into SQL predicates for large lists; heavy for the MVP |
| PostgreSQL row-level security for everything | Strong, enforced by the database | Hard with per-user org scopes over JSONB and dynamic objects; better kept for tenant isolation |

## Gap

| Gap | Requirement | Today | What is missing | Size | Epic |
|---|---|---|---|---|---|
| G-AU-01 | MVP-07 c1, SL-13 role | partial | Revocation honoured (KI-51); role-name normalization (KI-52); Portal status re-check (KI-55) | S | A0 |
| G-AU-02 | MVP-07 c7 | partial | Scheduled reports work again and run as their owner (KI-53 — fix the failure and the identity together); server-side export with `export` permission and audit | S–M | A0, S2 |
| G-AU-03 | MVP-07 c8, MVP-17 c4 | missing | `access.denied` events; logging of all 403s with user and tenant; audit of permission changes; audit endpoints locked down (KI-54) | S–M | A0 |
| G-AU-04 | SL-13 action | partial | `approve`, `export`, `execute` actions; unassigned tasks closed (KI-56) | S | A0 |
| G-AU-05 | MVP-07 c4, SL-13 company/department/location | missing | Record attributes, attribute mapping per object, data scopes on grants, SQL predicate | M–L | S2 |
| G-AU-06 | MVP-06, MVP-07 item 7 | missing | Organization profile on app users (company, department, manager, location, title) | M | G1 ([ADR-004](../adr/ADR-004-organization-and-delegation.md)) |
| G-AU-07 | SL-13 field | partial | `sensitive` fields hidden by default; field permissions in grants | S–M | S2 |
| G-AU-08 | SL-15, MVP-14 | partial | Audit record per AI tool call | S | S3 |
| G-AU-09 | MVP-17 c3 | broken | Attachment access through record read; BlobApi fixes | M | A0 |
| G-AU-10 | MVP-07 c1 | partial | Screen-level visibility instead of all-or-nothing app load | S | S2 |
| G-AU-11 | — | missing | Knowledge document access list (KI-57) | S | S3 |
| G-AU-13 | MVP-06–09, Q-AU-1 | broken | App users can sign in through the gateway and reach workflow inbox and decisions, purchase approvals, reports, dashboards and notifications (KI-71); route tenant id honoured (KI-72) | S–M | A0 |
| G-AU-12 | MVP-01, SL-13 tenant | exists | Database-level isolation (RLS) | M | later |

## Phased plan

| Phase | When (MVP calendar) | Content | Depends on |
|---|---|---|---|
| A — Fix what exists | Now, MVP-07 window (10–24.12.2026) | G-AU-01, 02 (owner-run CSV), 03, 04, 09, 13; merge `feature/logo-b2b-v2` for KI-02 | — |
| B — Organization dimension | Late December – mid-January, with MVP-08/09 | G-AU-05, 06, 07, 10 | [ADR-004](../adr/ADR-004-organization-and-delegation.md) organization model |
| C — AI and reporting | January, before launch, with MVP-14/16 | G-AU-02 (server export), 08, 11 | Intent catalog (S5) |
| D — Hardening | After pilot | G-AU-12; one tenant user directory | — |

## Open questions

- **Q-AU-1:** Business users of apps = Builders application users, as proposed? Or should Portal users get app permissions directly (and the two user lists be merged sooner)?
- **Q-AU-2:** Company dimension: is a "company" inside a tenant the same as a Logo firm (MVP-10, MVP-13)? Can a user belong to several companies?
- **Q-AU-3:** Default scope for business users on purchase objects: `own` for requesters, `department-tree` for managers, `all` for buyers — confirm per role.
- **Q-AU-4:** Which fields are sensitive in the purchasing MVP (unit price, total, budget)?
- **Q-AU-5:** Retention and visibility of `access.denied` events (ties to Q-SL-4).
