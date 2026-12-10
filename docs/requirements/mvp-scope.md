---
title: Requirements — MVP Scope (MVP)
status: draft
owner: TBD
last_verified: 2026-12-10
sources:
  - file: "AI Platform MVP Detaylı Kapsam.xlsx" (Product Owner, uploaded to the claude.ai project "uppaplatform" on 2026-12-08; no longer listed there on 2026-12-10 — master location TBD)
requirements: [MVP-01, MVP-02, MVP-03, MVP-04, MVP-05, MVP-06, MVP-07, MVP-08, MVP-09, MVP-10, MVP-11, MVP-12, MVP-13, MVP-14, MVP-15, MVP-16, MVP-17, MVP-18]
---

# MVP Scope (MVP)

The Product Owner's detailed MVP scope: 18 work areas, each with what the MVP delivers, its acceptance criteria ("done when"), target period and calendar. **Pilot target in the spreadsheet: 31 May 2027. Superseded on 2026-12-10 by the team: launch and first customer pilot at the end of January / first weeks of February 2027.** The spreadsheet's calendar windows are kept below as the source but no longer drive the plan; work runs in parallel streams with agent support. This file translates the spreadsheet faithfully and links each area to the requirement catalog (PV, CM, SL), the design docs and the gaps and known issues found in code. **Dev-team notes** are our addition, not the Product Owner's.

Where the spreadsheet and the Confluence pages differ, the spreadsheet is the newer and more concrete source for Phase 1 (see [Differences](#differences-from-the-confluence-pages)).

## Summary

| ID | Area | Target period | Calendar | Main links | Main risk in code |
|---|---|---|---|---|---|
| MVP-01 | Platform architecture and multi-tenant management | Dec–Jan | from 2026-11-30 | PV-12, SL-13 | File access paths broken (KI-21, KI-23) |
| MVP-02 | On-premise installation | — | last item of the MVP | new | Four divergent deployment descriptors (KI-41) |
| MVP-03 | Customer database connection management | Dec–Feb | done per source; not done per code | CM-10 | Decrypted credentials exposed (KI-02); no connection test in the UI on master; scoped per app |
| MVP-04 | Metadata and version management | Dec–Feb | from 2026-12-01 | PV-05 | Runtime reads live definitions (KI-42) |
| MVP-05 | Builder, templates and runtime | Jan–Mar | — | PV-02, PV-03, ADR-001 | Same as MVP-04 |
| MVP-06 | User and organization management | Jan–Feb | 02–09.12.2026 (passed) | SL-13 (department) | Organization modelled twice (ADR-004); app users cannot sign in through the gateway (KI-71) |
| MVP-07 | Roles and data access permissions | — | 10–24.12.2026 | SL-13, SL-14, SL-15 | Permissions not enforced (KI-07, KI-11) |
| MVP-08 | Delegation | — | 25–31.12.2026 | new | Two delegation models; the purchase one cannot be saved (KI-58, KI-61); ADR-004 |
| MVP-09 | Workflow and business rules | Jan–Mar | 01–30.01.2027 | SL-09 | No manager assignee or reminder time; a passed due time fails the workflow (KI-59); ADR-004 |
| MVP-10 | Logo ERP SQL data reading | Dec–Mar | Feb–Mar | CM-04…09, ADR-002 | MaliAdaptör has no purchase-side endpoints yet |
| MVP-11 | Creating documents via Logo REST | Feb–Apr | Feb–Mar | CM-13, ADR-002 | Same |
| MVP-12 | Order transfer to Logo and status tracking | — | Feb–Mar | CM-06, CM-09 | Same |
| MVP-13 | Canonical Business Model | Jan–Apr | Feb–Mar | CM-01…11, ADR-001 | Entities per app today |
| MVP-14 | Business Vocabulary and Semantic Layer | Feb–May | Feb–Mar | SL-01…08, SL-13, SL-14 | No intent catalog |
| MVP-15 | Purchase request and approval process | Feb–Mar | Feb–Mar | ADR-001 | Approval logic hard-coded (KI-45) |
| MVP-16 | Reporting and AI Assistant | Apr–May | — | SL-08, SL-13…15 | Reports aggregate in memory (KI-43) |
| MVP-17 | Common services, security and release | Jan–May | — | SL-14, SL-15 | Realtime pushes nothing (KI-32) |
| MVP-18 | End-to-end test and pilot acceptance | May | pilot 31 May 2027 | all | No automated tests in CI (KI-40) |

## Decisions recorded on 2026-12-10

- **Phase 1 entity set** is the union of the spreadsheet's 8 business objects and the answer to Q-CM-4: supplier (account), material, service, purchase request, quote, purchase order, goods/service receipt, purchase invoice, plus unit, warehouse, company and budget.
- **Schedule (2026-12-10):** the target moved to the end of January / first weeks of February 2027 for launch and pilot together. Foundations still missing: secrets and keys (KI-01, KI-05), app-user access (KI-71), tests in CI (KI-40); a few MaliAdaptör purchase operations (being added in parallel, Q-T4). The pace limit is decisions, not code: scope, pilot environment and the AI question list are needed by end of December. Proposal for the team: split the MVP into a **pilot core** (request → approval → purchase order → transfer to Logo, plus the read-only AI intents) and **pilot+** (quotes, receipts, invoice matching, unit conversions, budgets). Q-MVP-8.
- **Rules engine:** MVP-09's "Rules Engine not developed yet" is superseded. Builders has a rules engine (`Api/UppaFederation.Builders/Services/RulesRuntimeService.cs`); extend it where the MVP needs more.
- **Logo path:** Uppa uses **MaliAdaptör**, which already reads Logo with SQL and writes with REST, and deploys it at the customer. Uppa's Logo adapter talks to MaliAdaptör's HTTP API, so changes inside MaliAdaptör affect Uppa as little as possible. "Mali" in the spreadsheet notes means MaliAdaptör. See [ADR-002](../adr/ADR-002-standard-operations-server-side.md).

---

### MVP-01 — Platform architecture and multi-tenant management
- **MVP delivers:**
  1. A separate customer account per customer in the SaaS environment.
  2. A unique Tenant ID per customer.
  3. Users, app definitions, purchasing records and files linked to the Tenant ID.
  4. Users access only the data of the customer they belong to.
  5. The platform admin can deactivate a customer account.
- **Done when:**
  1. Two customer accounts A and B are created with different Tenant IDs.
  2. A user of A can sign in to A.
  3. A user of A cannot list or open — not even by direct link — B's records and files.
  4. An app change in A does not change B's app.
  5. Users of a deactivated customer cannot start new sessions.
- **Status (source):** Tenant ID structure started; per-customer data separation and admin screens decided.
- **Target:** Dec–Jan · calendar from 2026-11-30 · note: "Platform Tenant".
- **Links:** PV-12, SL-13; [overview › Tenancy](../architecture/overview.md#tenancy).
- **Dev-team notes:** Criterion 5 is largely covered: Portal re-checks on every request that the company is active (`Api/UppaFederation.Portal/ApplicationServiceExtensions.cs:105-145`). Criterion 3 for files is at risk: BlobApi takes the tenant from the query string and its routes and token settings do not match (KI-21, KI-23). Portal data has no database-level tenant filter.

### MVP-02 — On-premise installation
- **MVP delivers:**
  1. The web app, the microservices the MVP needs and the databases packaged to run on a customer server.
  2. Operating system, network, storage and other prerequisites documented.
  3. Customer database, service addresses and secure connection settings definable during installation.
  4. The installation runs without depending on the central SaaS infrastructure.
  5. Installation and version-upgrade steps written down.
- **Done when:**
  1. The platform is installed on a customer-like test server that meets the prerequisites.
  2. Web UI, authentication, metadata, workflow, file and purchasing services come up on that server.
  3. A purchase request is created, sent for approval and viewed again.
  4. The customer installation keeps its data in the customer's database.
  5. With access to the central SaaS closed, local sign-in and basic purchasing work.
  6. An installation and one version upgrade are completed in a test environment by following the documented steps.
- **Status (source):** Full installation on a customer server is not a validated capability; its technical design, infrastructure and effort will be evaluated separately.
- **Target:** agreed as the last item of the MVP calendar.
- **Links:** none in Confluence — new scope. Note the project principle "SaaS First".
- **Dev-team notes:** Deployment today is described four different ways (KI-41). A local LLM (Ollama) already exists. The branch's outbound guard has an `AllowPrivateNetworks` switch intended for on-prem installs (`feature/logo-b2b-v2:Api/UppaFederation.IntegrationsApi/Drivers/OutboundUrlGuard.cs:17-22`). Architecture note: [deployment models](../architecture/deployment-models.md) — one codebase with an on-prem profile, release bundle, migrator, signed template import. Blocker first: secrets are baked into the images (KI-01) and all installs would share keys (KI-05). Open: Q-OP-1..7.

### MVP-03 — Customer database connection management
- **MVP delivers:**
  1. A screen where the platform admin defines a SQL Server connection for a customer.
  2. Fields: server address, database name, user name, password.
  3. "Test connection" shows success or failure.
  4. The connection is saved with the Tenant ID.
  5. Data reads use only the signed-in customer's connection.
  6. The password is never shown in plain text on screen or in logs.
- **Done when:**
  1. A connection for customer A is saved and the test succeeds.
  2. A different connection for customer B is saved.
  3. Reads in A use A's connection; reads in B use B's.
  4. A user of B cannot see A's connection settings or data.
  5. A wrong password or unreachable server gives a failure message.
  6. The saved password is not shown in plain text.
- **Status (source):** Planned; separate from installing the whole platform at the customer. Note: "This was done. Open a Linear task. Done or pull it."
- **Target:** Dec–Feb.
- **Links:** CM-10, PV-12.
- **Dev-team notes:** Connections are `TenantIntegrationConfiguration` rows with encrypted credentials, scoped per tenant **and app** (`Api/UppaFederation.Builders/Data/Entities/TenantIntegrationConfiguration.cs`); a connection test exists on branch `feature/logo-b2b-v2`. Before calling this done: an endpoint returns decrypted credentials to user tokens (KI-02, conflicts with criterion 6), and the column encryption is deterministic (KI-04). Its role once Logo goes through MaliAdaptör is open (Q-MVP-2).

### MVP-04 — Metadata and version management
- **MVP delivers:**
  1. Form definitions store field name, data type, required flag and data source.
  2. Form and process definitions are stored as metadata records in PostgreSQL.
  3. Draft and published form versions are managed separately.
  4. Each form change records a version number and publish date.
  5. Publishing a form is limited to authorized users.
- **Done when:**
  1. A new form definition is saved, and the same definition loads after a restart.
  2. Changing a field and saving the draft does not change the published screen.
  3. After a new version is published, users see the new field.
  4. The previous version number and publish date are visible.
  5. An unauthorized user cannot publish a metadata definition.
- **Status (source):** Metadata is stored as JSON in PostgreSQL; version and publish behaviour to be tested.
- **Target:** Dec–Feb · calendar from 2026-12-01 · note: "To be tested. 1–2 hours of testing — Caner".
- **Links:** PV-05, CM-20.
- **Dev-team notes:** Publishing writes a snapshot and bumps the version (`Api/UppaFederation.Builders/Services/BuilderMetadataService.cs:828-946`). Risk for criterion 2: runtime validation reads the live field and rule rows, not the snapshot (KI-42). Criterion 4: a versions API exists but no screen calls it. Publishing does not require the approval step.

### MVP-05 — Builder, templates and runtime
- **MVP delivers:**
  1. Forms with text, number, date and choice fields built in Builder.
  2. Required flag and data source of each field defined in Builder.
  3. A ready purchasing form template that can be copied.
  4. The copied template can be changed per customer.
  5. A published form opens on the user screen and entered data is saved.
  6. When a new form version is published, a user working in an already open form can finish on the current version without losing data.
- **Done when:**
  1. A form with text, number, date and choice fields is built.
  2. The purchasing template is copied; a change in the copy does not change the original.
  3. Leaving a required field empty blocks saving and points to the field.
  4. The published form opens on the user screen; an entered record is saved and shown again.
  5. Customer A's template change does not appear in customer B's form.
  6. A user who opened the form before a new version finishes on that version without data loss; a user who opens it after publishing sees the new form.
- **Status (source):** Designer and runtime foundation exist; end-to-end use and per-customer template adaptation to be tested. Note: "To be tested. Waiting for the Linux installation — Demet".
- **Target:** Jan–Mar.
- **Links:** PV-02, PV-03; [ADR-001](../adr/ADR-001-tenant-wide-shared-entities.md) — shared entities change how *data objects* are reused; forms and screens are still copied per app, which matches this item.
- **Dev-team notes:** Criterion 6 is at risk for the same reason as MVP-04 (KI-42).

### MVP-06 — User and organization management
- **MVP delivers:**
  1. Create, update and deactivate users.
  2. Create, update and deactivate departments.
  3. Assign users to departments.
  4. Assign a manager to each user.
  5. Organization data usable in purchasing processes.
  6. An organization chart generated from department and manager data and shown in the platform.
- **Done when:**
  1. A user is created and updated; a deactivated user cannot sign in.
  2. A department is created, updated and deactivated.
  3. A department and a manager are assigned to a user, saved and shown again.
  4. The user's department and manager are usable in the purchase request approval.
  5. The organization chart shows department and manager relations as a hierarchy and reflects changes.
- **Status (source):** User management infrastructure exists; department and manager data and their use in purchasing to be checked and completed.
- **Target:** Jan–Feb · calendar 02–09.12.2026.
- **Links:** SL-13 (department dimension). Not in the Confluence pages.
- **Dev-team notes:** Organization exists in two forms: Builders' fixed HR module with its own org chart (`Api/UppaFederation.Builders/Data/Entities/Hr/*`) and the purchasing template's `departments` and `employees` objects (`Data/BuiltInPurchaseTemplate.cs`). A decision on which one the platform uses is needed (Q-MVP-3); proposal: [ADR-004](../adr/ADR-004-organization-and-delegation.md) evolves the HR module tables and links people to users.

### MVP-07 — Roles and data access permissions
- **MVP delivers:**
  1. Roles are created and assigned to users.
  2. Per role: screen view, record create, view, edit and delete permissions.
  3. Data access is checked in this order: Tenant ID, role, organization, AI Assistant, record.
  4. In SaaS and on-premise, users reach only the data and actions they are authorized for.
  5. AI Assistant queries and actions check the user's data access and action permissions.
  6. Report creation, viewing and export check data access permissions.
  7. Users can be given a job title.
- **Done when** (source numbering kept; it skips 5):
  1. A role is assigned and the user reaches only the screens and actions the role allows.
  2. In SaaS, a user of A cannot reach B's records through the screen or the API.
  3. On-premise, a user sees only their own customer's records they are authorized for.
  4. Users of the same customer cannot reach departments or purchasing records they are not authorized for.
  6. The AI Assistant does not query, use in answers, or act on records the user is not authorized for.
  7. Created, viewed or Excel-exported reports contain no records the user is not authorized for.
  8. Unauthorized attempts through screen, API, AI Assistant and reporting are blocked and recorded in the history.
- **Status (source):** Role and user authorization infrastructure exists; tenant, organization and record checks and their use in AI Assistant and reporting to be checked and completed.
- **Calendar:** 10–24.12.2026.
- **Links:** SL-13, SL-14, SL-15, PV-12; epics A0, S2, S3; [authorization design](../design/authorization-and-data-access.md).
- **Dev-team notes:** Portal permission claims are not enforced (KI-07); the Builder client treats standard roles as having every permission (KI-11). Builders has app-level permissions, record grants and field rules, and AI queries already run with the user's permissions. Organization is not a permission dimension yet, and denied attempts are not recorded (criterion 8). For item 7, the HR module already has a `JobTitle` entity (`Api/UppaFederation.Builders/Data/Entities/Hr/JobTitle.cs`).

### MVP-08 — Delegation
- **MVP delivers:**
  1. A user can delegate approval authority to another user for a period.
  2. Each delegation records delegator, delegate, start date, end date and delegated authorities.
  3. It becomes active on the start date and ends automatically on the end date.
  4. While active, new approval tasks go to the delegate.
  5. Self-delegation, delegating an authority one does not have, and re-delegation by the delegate are prevented.
  6. Approvals under delegation record both the principal and the delegate.
- **Done when:**
  1. A delegation with start and end dates can be created.
  2. It cannot be used before its start date and ends automatically on its end date.
  3. An approval task created during an active delegation goes to the delegate.
  4. The delegate cannot approve a purchase request they created themselves.
  5. Unauthorized delegations and re-delegation are blocked.
  6. An approval by the delegate shows principal, delegate and date.
- **Calendar:** 25–31.12.2026.
- **Links:** not in the Confluence pages.
- **Dev-team notes:** Builders has two delegation models: the generic workflow delegation (`Api/UppaFederation.Builders/Endpoints/Workflow/WorkflowDelegationsEndpoints.cs`) and the template object `approval-delegations`, which cannot be saved (KI-58). Checked 2026-12-10: no authority scope, no self-service, no re-delegation or held-authority check, principal not recorded for purchase (KI-61). Proposal: [ADR-004](../adr/ADR-004-organization-and-delegation.md) keeps one, extended.

### MVP-09 — Workflow and business rules
- **MVP delivers:**
  1. Approval, rejection, revision and additional-approval steps in processes.
  2. Approval tasks routed to a user, a role or the manager in the organization structure.
  3. The current status of a process, its step and the user it waits on are visible.
  4. A completion time and an automatic reminder time per approval step.
  5. An automatic reminder to the user when not acted on in time.
  6. An automatic delay notification to the user's manager when the completion time passes.
  7. Tasks routed to the delegate when a delegation is active.
  8. A user cannot approve a process they started, directly or through delegation.
- **Done when:**
  1. A process with approval, rejection, revision and additional-approval steps can be created.
  2. The approval task goes to the defined user, role or manager.
  3. The process screen shows current status, pending step and the expected user.
  4. Reminder time and completion time can be set per approval step.
  5. When the reminder time comes and the task is open, the user is notified automatically.
  6. When the completion time passes and the task is still open, the user's manager gets a delay notification.
  7. With an active delegation the task goes to the delegate; when the delegation ends, a pending task returns to the principal.
  8. A user cannot approve a process they started, directly or through delegation.
  9. The process history shows the user, date, result and comment of each action.
- **Status (source):** "Workflow Engine exists; Rules Engine not developed yet." Superseded on 2026-12-10: the rules engine exists and is extended where needed.
- **Target:** Jan–Mar · calendar 01–30.01.2027.
- **Links:** SL-09 (partly).
- **Dev-team notes:** Builders' workflow supports multi-level, parallel and returned approvals, approval policies and delegations (`Api/UppaFederation.Builders/Services/WorkflowGraphInterpreter.cs`). Checked 2026-12-10: no manager assignee, no reminder-time field, a passed due time fails the whole workflow (KI-59), escalation is an unaudited reassignment (KI-62). Org-relative assignees: [ADR-004](../adr/ADR-004-organization-and-delegation.md) §8.

### MVP-10 — Logo ERP SQL data reading
- **MVP delivers:**
  1. A read-only SQL connection to Logo Tiger 3 and Tiger 3 Enterprise databases.
  2. Supplier, material, service, unit and warehouse records are read.
  3. Stock, purchase order and purchase invoice headers and lines are read.
  4. For each record read from Logo, the company it belongs to and its Logo record id are stored.
  5. Reading the same source record again creates no duplicate; changed values are updated.
  6. Read and connection errors are reported to the user and recorded in the history.
- **Done when:**
  1. Data is read over a read-only connection from Tiger 3 and Tiger 3 Enterprise test databases.
  2. Supplier, material, service, unit and warehouse records are verified with sample Logo data.
  3. Stock, purchase order and purchase invoice headers and lines are verified against Logo.
  4. Re-reading a Logo record creates no duplicate; fields changed at the source are updated.
  5. The SQL read account cannot INSERT, UPDATE or DELETE Logo tables.
  6. Connection or read errors are reported to the user and visible in the history.
- **Status (source):** Logo adapter not developed; SQL tables and columns to be verified in both products' test environments (the two products share one table structure).
- **Target:** Dec–Mar · calendar Feb–Mar · note: "Mali" (= MaliAdaptör).
- **Links:** CM-04 to CM-09; [ADR-002](../adr/ADR-002-standard-operations-server-side.md); epics E4, E5, E6.
- **Dev-team notes:** Per the 2026-12-10 decision, the SQL reading happens inside MaliAdaptör; Uppa calls its HTTP API. The MaliAdaptör definition on branch `feature/logo-b2b-v2` covers customers, products (with stock), sales orders, financial documents, brands, currencies and price cards — **no purchase orders, purchase invoices, services, units or warehouses yet** (`Definitions/LogoB2B/LogoB2BDefinitionV1.cs`). Company and record id map to external references (design §5).

### MVP-11 — Creating documents via Logo REST
- **MVP delivers:**
  1. Approved purchase orders are created in Logo through REST.
  2. The document number and record data returned by Logo are linked to the platform order.
  3. Resending the same order does not create a duplicate document.
  4. REST request and response fields are verified on Tiger 3 and Tiger 3 Enterprise.
  5. REST error messages are recorded and shown to the user clearly.
- **Done when:**
  1. An unapproved order cannot be sent to Logo.
  2. An approved order is created through Logo REST; the Logo document number is shown in the platform.
  3. Resending the order does not create a second Logo document.
  4. Required order fields and REST responses are tested on Tiger 3 and Tiger 3 Enterprise.
  5. Failed sends show the Logo error and the history.
- **Status (source):** Logo REST request/response structures and supported document types to be verified in real test environments.
- **Target:** Feb–Apr · calendar Feb–Mar · note: "Mali".
- **Links:** CM-13; ADR-002 (`purchaseOrder.create`).
- **Dev-team notes:** Largely overlaps MVP-12 (Q-MVP-1). Duplicate prevention needs MaliAdaptör to support an idempotency key or a duplicate lookup — to verify.

### MVP-12 — Order transfer to Logo and status tracking
- **MVP delivers:**
  1. Approved purchase orders are sent to Logo through the Logo REST integration.
  2. The success or failure of each transfer is shown in the platform.
  3. The Logo document number and record id of a transferred order are stored.
  4. On failure the error is shown and an authorized user can resend.
  5. Orders already transferred cannot create duplicate documents when resent.
- **Done when:**
  1. An approved purchase order is transferred through Logo REST; an unapproved one cannot be.
  2. The transfer result (success or failure) is shown in the platform.
  3. The Logo document number and record id are saved and shown.
  4. On failure the error is shown; an authorized user resends after fixing it.
  5. Resending an already transferred order creates no duplicate.
- **Status (source):** Not started.
- **Calendar:** Feb–Mar · note: "Mali".
- **Links:** CM-06, CM-09, CM-13; ADR-002.

### MVP-13 — Canonical Business Model
- **MVP delivers:**
  1. Common data structures for supplier, material, service, purchase request, quote, purchase order, goods/service receipt and invoice, used in purchasing.
  2. Fields, required fields and relations of each structure defined.
  3. Data from Logo Tiger 3 and Tiger 3 Enterprise mapped to the platform fields.
  4. For each record from Logo, the source system, company and Logo record id stored.
  5. Purchasing screens and platform services use the common structures, not Logo table and field names.
- **Done when:**
  1. Fields, data types and relations of the 8 MVP business objects are documented and used in the application.
  2. Logo supplier, material and order samples are mapped to the common model with correct values.
  3. Source system, company and record id fields exist in the common model; records of two companies do not mix.
  4. Purchasing screens use the common business objects; no Logo SQL table names appear in screens.
- **Status (source):** Defined in the architecture scope; object/field catalog and Logo mappings to be validated in the application. Note: "to be clarified in the work with Mali".
- **Target:** Jan–Apr · calendar Feb–Mar.
- **Links:** CM-01 to CM-11; [ADR-001](../adr/ADR-001-tenant-wide-shared-entities.md), [ADR-002](../adr/ADR-002-standard-operations-server-side.md); [design](../design/canonical-model.md).
- **Dev-team notes:** Entity set per the 2026-12-10 decision (above). Today the canonical seed has only `material` and `supplier`, not linked to app objects (G-CM-01, G-CM-02).

### MVP-14 — Business Vocabulary and Semantic Layer
- **MVP delivers:**
  1. Core purchasing terms, their synonyms and descriptions defined.
  2. Terms linked to the common business objects and their fields.
  3. Business meaning, status mappings, relations and calculations of the queried fields defined.
  4. The user questions and query purposes (intents) the AI Assistant supports defined in a limited catalog.
  5. Each intent mapped only to a pre-approved query or business function; the AI is prevented from generating SQL.
  6. Tenant, role, organization and record permissions applied to AI queries; MVP queries are read-only.
- **Done when:**
  1. Terms such as "pending request", "purchase order" and "supplier" are mapped to defined business objects.
  2. A term and its synonyms are interpreted with the same meaning in supported queries.
  3. A supported intent is routed to its approved query or function; an undefined intent runs no arbitrary query.
  4. The AI Assistant generates no SQL and does not query raw Logo tables.
  5. The same question asked by two users with different permissions returns only each user's authorized records.
- **Status (source):** Approach defined in the architecture and AI catalog documents; MVP terms, semantic fields and the supported intent list to be completed in the application.
- **Target:** Feb–May · calendar Feb–Mar.
- **Links:** SL-01 to SL-08, SL-13, SL-14; epic S5 (intent catalog).
- **Dev-team notes:** Today the assistant and the MCP server run a **generic** structured query over the user's authorized catalog (no SQL, permissions applied) — not a closed intent catalog. Implementing each intent as a dedicated MCP tool fits the Q-SL-4 direction: one audit record per tool call. The "architecture and AI catalog documents" are not available to us (Q-MVP-4). Design: [semantic-layer.md](../design/semantic-layer.md) — proposed Phase 1 intent list in §5 (Q-SL-5).

### MVP-15 — Purchase request and approval process
- **MVP delivers:**
  1. A purchase request with several material or service lines.
  2. Lines hold material or service, quantity, unit, unit conversions, need date and justification.
  3. Requester, department and the current status of the request are shown.
  4. Requests can be saved as draft, edited and sent for approval.
  5. Approval, rejection and revision run through the workflow, and their results update the request.
  6. Who the request is waiting on, and its history, are shown.
- **Done when:**
  1. A request with several material or service lines is created, saved and reopened.
  2. Line data (material or service, quantity, unit, need date, justification) is shown correctly.
  3. Requester, department and current status are shown.
  4. A draft request can be edited and sent for approval.
  5. Sending for approval creates an approval task for the right user.
  6. Approval, rejection and revision results change the request's status.
  7. Who the request waits on and the actions taken, with dates and users, are shown.
- **Status (source):** Purchasing process diagrams exist; request creation, lines and approval are built based on them. Notes: "Review the existing purchasing template — Demet", "Waiting for the Linux server installation".
- **Target:** Feb–Mar · calendar Feb–Mar.
- **Links:** ADR-001 (lines reference shared `material` and `unit`).
- **Dev-team notes:** The `purchase-starter` template already has `purchase-requests`, `request-lines` and `approval-tasks`; purchase approval is partly hard-coded in the engine (KI-45). Unit conversion is not in the canonical seed. The process diagrams are not available to us (Q-MVP-7).

### MVP-16 — Reporting and AI Assistant
- **MVP delivers:**
  1. Control lists for purchase requests, quotes, orders, receipts and invoices.
  2. Filters by date, status, supplier and organization.
  3. Authorized users export reports to Excel and PDF.
  4. The AI Assistant answers purchasing questions in the intent catalog through the Semantic Layer.
  5. The AI Assistant runs only approved read-only queries and shows no data outside the user's permissions.
  6. Creating forms or apps with AI is out of MVP scope.
- **Done when:**
  1. Request and order lists filter by date, status and supplier.
  2. The report screen and the Excel export contain only records the user is authorized for.
  3. The AI Assistant answers a defined question such as "my pending requests" correctly, with authorized records.
  4. Undefined or unauthorized queries are not run; the AI generates no SQL.
  5. AI form creation is not part of MVP acceptance tests.
- **Status (source):** Reporting started; a local LLM trial exists; intent, semantic and access controls to be completed.
- **Target:** Apr–May.
- **Links:** SL-08, SL-13 to SL-15; epics S2, S3, S5.
- **Dev-team notes:** Reports and dashboards aggregate all records in memory (KI-43). The AI designer features already in Builders (app, page, workflow, rule, dashboard proposals) are outside MVP acceptance. Control lists as stored semantic queries and the intent path: [semantic-layer.md](../design/semantic-layer.md) §4–7. Date filters do not work in today's query service (KI-69).

### MVP-17 — Common services, security and release
- **MVP delivers:**
  1. An in-app notification to the user when a workflow task is created.
  2. Reminder and delay notifications run automatically at the defined times.
  3. Attachments viewable only by authorized users.
  4. Important user and business actions recorded in the audit history.
  5. Installation, configuration and version-verification steps for SaaS and on-premise releases.
  6. Tenant ID and user permissions enforced server-side for screen, API, report and AI access.
- **Done when:**
  1. Creating an approval task sends a notification to the user.
  2. Reminder and delay notifications are sent automatically at the defined times.
  3. An unauthorized user cannot open or download an attachment.
  4. Important actions appear in the audit history with user and time.
  5. SaaS and on-premise installations are verified in test with checklists.
  6. Access to another tenant's data through screen, API, report and AI is blocked.
- **Status (source):** Most common services exist; integrated verification of notification, security and release flows needed.
- **Target:** Jan–May.
- **Links:** SL-14, SL-15.
- **Dev-team notes:** Notifications are database rows; the Realtime push currently delivers nothing (KI-32). File access depends on BlobApi, whose gateway route and token settings are broken (KI-21, KI-23). Builders has an audit event table.

### MVP-18 — End-to-end test and pilot acceptance
- **MVP delivers:**
  1. End-to-end tests of request, approval, quote, order, receipt and invoice-matching flows.
  2. Tests of Logo Tiger 3 and Tiger 3 Enterprise reading and REST order-writing scenarios.
  3. Tests of the Canonical Business Model, Semantic Layer, Vocabulary and approved AI intent scenarios.
  4. Tests that users in SaaS and on-premise cannot reach other customers' data, screens and records, and cannot act under an invalid delegation.
  5. Pilot users complete the critical scenarios; open bugs are recorded.
- **Done when:**
  1. A pilot user completes request, approval, quote, order, receipt and invoice matching.
  2. The agreed Logo SQL reading and REST order-writing tests pass.
  3. Defined AI intents return correct results with authorized records only.
  4. Tenant and role isolation is verified in SaaS and on-premise.
  5. Critical and high-priority bugs are closed before pilot acceptance; the rest are recorded.
- **Status (source):** Pilot target 31 May 2027. Prerequisites: Logo test access, business rules, test data.
- **Target:** May.
- **Dev-team notes:** CI runs no tests today (KI-40); an automated test suite is a prerequisite for repeatable acceptance.

---

## Differences from the Confluence pages

| Topic | Confluence (PV, CM, SL) | MVP spreadsheet | Resolution |
|---|---|---|---|
| Phase 1 entities | Purchasing entities, examples only | 8 business objects (MVP-13) | Union, decided 2026-12-10 |
| On-premise installation | Not mentioned | MVP-02, last item | New scope; architecture note needed |
| Organization and delegation | Department only as an AI permission dimension | MVP-06, MVP-08 | New scope |
| AI query model | AI uses vocabulary and permissions | Closed intent catalog, read-only, no SQL (MVP-14, MVP-16) | Narrows SL for the MVP; epic S5 |
| AI form/app creation | Later (SL-20 for definitions) | Out of MVP (MVP-16) | Consistent |
| Logo integration | Integration layer, mappings | SQL read + REST write through MaliAdaptör | ADR-002 updated 2026-12-10 |

## Open questions

| ID | Question | For |
|---|---|---|
| Q-MVP-1 | MVP-11 and MVP-12 largely repeat each other. Merge them? | Product |
| Q-MVP-2 | What is MVP-03's SQL Server connection for once Logo goes through MaliAdaptör: MaliAdaptör's own settings, other customer databases, or both? | Product, tech |
| Q-MVP-3 | Which organization model does the platform use: Builders' HR module or the template's `departments`/`employees` objects? Proposal: [ADR-004](../adr/ADR-004-organization-and-delegation.md) — HR module tables, evolved. | Tech |
| Q-MVP-4 | Where are the "architecture and AI catalog documents" (MVP-14)? Not found in Confluence on 2026-12-10. | Product |
| Q-MVP-5 | Where is the master copy of this spreadsheet now? It is no longer listed in the claude.ai project. | Product |
| Q-MVP-6 | Task tracking: the notes mention Linear, the project instructions say Jira. Which one holds MVP tasks? | Team |
| Q-MVP-7 | Where are the "purchasing process diagrams" (MVP-15)? | Product |
| Q-MVP-8 | Re-baseline the calendar: split into pilot core and pilot+ (see "Schedule risk")? | Product, team |
