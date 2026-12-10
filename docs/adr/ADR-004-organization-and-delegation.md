---
title: ADR-004 One organization model and one delegation model
status: proposed         # proposed | accepted | superseded by ADR-NNN
date: 2026-12-10
deciders: TBD
code_snapshot: api master 9c9a34e
requirements: [MVP-06, MVP-07, MVP-08, MVP-09, SL-13, PV-02, PV-04]
related: [ADR-001, ADR-005 (candidate), ../design/authorization-and-data-access.md, ../status/known-issues.md]
---

# ADR-004 One organization model and one delegation model

**Proposal:** each tenant has **one organization model**: departments, job titles, people and managers. It is built by evolving the HR module's `Department`, `JobTitle` and `Personnel` tables and linked to user logins. Every platform service reads it through **one directory service**. Delegation also moves to **one model**: the generic workflow delegation, extended for MVP-08. The purchase template no longer carries its own organization objects.

## Context

MVP-06, MVP-08 and MVP-09 need departments, managers, delegations and routing to a manager. MVP-07 and the [authorization design](../design/authorization-and-data-access.md) (phase B) need department and company as permission dimensions. Organization data exists today in two unrelated models. In the table below, paths are relative to `Api/UppaFederation.Builders/`; details are in `_work/inventory/organization-workflow.md`.

| | HR module | Purchase template objects |
|---|---|---|
| Storage | Typed EF tables, tenant-wide (`Data/Entities/Hr/Department.cs`, `Personnel.cs`, `JobTitle.cs`) | JSONB records **per app** (`Data/BuiltInPurchaseTemplate.cs:260-293`) |
| Department hierarchy | `Department.ParentId` | none |
| Manager | `Personnel.ManagerId`, `Department.ManagerId`; no cycle check (`Endpoints/Hr/HrManagementEndpoints.cs:88-90,138`) | `employees.manager`, `departments.department-head`; cycle check (`Services/PurchaseOrganizationService.cs:60-79`) |
| Job title | `JobTitle` entity | free text |
| Link to a login | none | `portal-user-id`, free text; notifications work only if it holds a Builders application-user id (KI-66) |
| Deactivation | delete only (soft delete, no reference check) | `active` flag; routing ignores it for departments |
| Org chart | `GET /api/v1/manager-children`: admin only, includes deleted people, ignores department hierarchy (KI-63) | none |
| Used by | nothing outside the HR endpoints | purchase approval routing only (`Services/PurchaseApprovalRuntimeService.cs:271-324`) |
| Who can manage | strict `TenantAdmin` role name, so it is affected by KI-52 (`Endpoints/Hr/HrManagementEndpoints.cs:520-526`) | admin-only fields |
| Other content | shifts, attendance tracking, vacations, mobile access, personal data (date and place of birth, home address, phone); `Name` and `EmailAddress` are column-encrypted (`Personnel.cs`) | absences, approval limits, substitute assignments |

Other facts that shape the decision:

- **There are two delegation models.**
  - `BuilderWorkflowDelegation` (`Data/Domain/BuilderWorkflowDelegation.cs`; `Endpoints/Workflow/WorkflowDelegationsEndpoints.cs`):
    - Per app, between app users or from a role.
    - Only app editors can create one.
    - Has no scope.
    - Checked at access time.
  - The template's `approval-delegations` records can never be saved (KI-58).
  - Generic delegates see purchase tasks but are refused when they decide (KI-61).
- **The generic workflow engine has no assignee relative to the organization.** An assignee is a user id, a role key, or a `{{field}}` that holds user ids (`Services/WorkflowGraphInterpreter.cs:145-174`).
- **No user entity carries a department, manager or title** (`Data/Domain/BuilderApplicationUser.cs`).
- **"Company" means two different things.** In Portal it is the tenant (`Services/PortalCompanyTenantSyncHandler.cs:21-31`). A company *inside* a tenant (a Logo firm) is a canonical entity (Q-CM-4).
- **The unwired `Identity.Api` and `Workflows` projects have principal concepts but no organization structure.** Their future is the ADR-006 candidate.

As a result, a tenant would maintain two lists with no shared keys. The org chart and approval routing read different data, and neither list can feed permissions.

## Decision

1. **One organization model per tenant, owned by the platform**, not by an app or a template. It holds structure only:
   - department: code, name, parent, head, company, active
   - job title: code, name
   - person: name, personnel code, work e-mail, one primary department, job title, manager, company, location (later), active, and the **user link**

   Apps reference departments and people through read-only system lookups instead of defining their own objects.
2. **Evolve the HR module's three tables instead of starting new ones.**
   - Add `UserId` and `IsActive` to `Personnel`, and `IsActive` and `CompanyId` to `Department`.
   - Add cycle checks for manager and parent.
   - The org chart leaves out inactive and deleted people and can follow the department hierarchy (KI-63).

   Shifts, attendance, vacations, mobile access and personal data are **not** part of the organization model. Platform services never read them, and they move to an HR application package later (PV-02, Q-ORG-5).
3. **Link each person to a user.** `Personnel.UserId` is nullable and unique per tenant, and points to a Builders application user. Business users are app users, as in the authorization design §2.
   - A person without a login still appears in the chart and can be a manager.
   - A user without a person has no organization profile, so only the `own` and `all` scopes apply.
   - The user's **organization profile** (MVP-06, MVP-07 item 7) is read through this link. The admin UI shows and edits it from the user screen and creates the person record when needed.
   - The link replaces the free-text `portal-user-id`.
4. **One directory service.** Every consumer reads organization data only through `IOrganizationDirectory` in Builders, never from the HR tables directly. Consumers:
   - data scopes (ADR-005 candidate)
   - workflow routing, escalation and delay notices
   - delegation checks
   - AI context, reports and the org chart

   The directory answers:
   - a user's profile
   - a user's manager
   - a department's head
   - a department subtree
   - the people of a department

   If the directory later moves to an identity service (ADR-006 candidate), its consumers do not change.
5. **Manager rule.**
   - A user's manager is the person's `ManagerId`.
   - If that is empty, it is the head of the user's department.
   - If the user is that head, it is the head of the parent department.
   - People who are inactive or have no login are skipped on the way up, and each skip is recorded on the task.
   - If nobody is found, the workflow's fallback assignee (a role) gets the task. The request is no longer cancelled.
6. **Approval limits are authorities, not organization fields.** The amount a person may approve lives in the approval policy, keyed by job title or by person (Q-ORG-3). The organization model stays generic, and delegation can check which authority a person holds.
7. **One delegation model: the generic workflow delegation, extended.**
   - **Self-service:** users delegate their own authority. A tenant admin can create a delegation on someone's behalf.
   - **Scope:** all approvals, or chosen workflows.
   - **Checks at creation:**
     - The delegate is not the delegator and is active.
     - The delegator holds an authority in scope: an assignment, a role membership or an approval limit.
     - That authority does not itself come from a delegation, so re-delegation is blocked.
     - No other delegation overlaps it for the same scope.
   - **Evaluated at access time, as today.** During the window, new and open tasks are shown and notified to the delegate. When the window ends they are the principal's again, without re-routing (MVP-09 criterion 7). The delegate acts with the **principal's** authority, including the approval limit. Today's purchase routing uses the substitute's own limit.
   - **Both principal and actor are recorded.** A new `OnBehalfOfUserId` on the task is shown in history (MVP-08 criterion 6).
   - **Role delegations** (`DelegatorRole`) stay an admin tool and are not offered to users.
   - **Purchase tasks honour it** (fixes KI-61). The template's `approval-delegations` and `employee-absences` objects are retired, so KI-58 is closed by removal rather than fixed.
8. **Workflow uses the directory.**
   - The generic engine gets assignee types relative to the organization:
     - `manager-of-requester`
     - `department-head` (of a department field)
     - `manager-chain`: walk up until an authority covers an amount
   - Escalation and delay notices can target "the assignee's manager" (MVP-09 criteria 2 and 6).
   - Purchase routing reads the directory instead of template records.
   - The follow-up step retires the separate purchase runtime and runs purchasing on the generic engine (Q-ORG-6).
9. **Data entry and sources.**
   - MVP: tenant admins, and a new organization-admin permission, maintain the data in the existing HR pages, with a CSV import.
   - Later: sync from an HR system, the ERP or Entra ID through the integration layer (ADR-002). Synced fields become read-only.
   - Every change is audited; the HR endpoints already write audit events.
10. **Visibility.**
    - All business users of the tenant can read the structure (names, titles, departments, managers) for the org chart and pickers.
    - Personal HR fields are never exposed through the directory.
    - Name and work e-mail are stored unencrypted so they can be searched and sorted in SQL.
    - Personal fields stay encrypted, with KI-04 fixed for them.

```mermaid
flowchart LR
  ADM["Tenant / organization admin<br/>HR pages · CSV import"] --> ORG
  SYNC["Later: HR system / ERP / Entra sync<br/>(ADR-002)"] -.-> ORG
  ORG[("Organization model<br/>Department · JobTitle · Person<br/>Person.UserId → app user")] --> DIR["IOrganizationDirectory"]
  DIR --> AUTH["Data scopes<br/>(ADR-005)"]
  DIR --> WF["Workflow routing,<br/>escalation, delay notices"]
  DIR --> DEL["Delegation checks"]
  DIR --> AI["AI context, reports,<br/>org chart"]
  HR["HR app, later package<br/>shifts · vacations · personal data"] -. uses .-> ORG
```

## Consequences

**Positive**
- MVP-06 is met with tables and pages that already exist. The chart, routing and permissions all read one list.
- Authorization phase B (data scopes, ADR-005 candidate) gets department, department subtree and company from one place.
- MVP-08 and MVP-09 build on one delegation model and one manager rule. This closes KI-58, KI-61, KI-63 and KI-66.
- New apps reuse the organization model instead of defining their own employees (PV-04).

**Negative / cost**
- Migration:
  - Tenants with template organization records must import them and set the user link (Q-ORG-6).
  - The `purchase-starter` template and its routing configuration change.
  - The purchase runtime's hard-coded field names (`active`, `approval-limit`, `portal-user-id`, `name`, `surname`) go.
- Until HR is extracted, its tables mix structure with private HR data. The boundary holds only because consumers go through the directory.
- The HR admin pages need:
  - user linking
  - deactivate instead of delete
  - acceptance of the Portal "Tenant Admin" role (KI-52)
- Records keep the department they had at creation (ADR-005 candidate). After a reorganization, old records stay with the old department unless reassigned. Organization history with effective dates is not in the MVP.
- Each person has one primary department. Matrix organizations need a later extension (Q-ORG-2).

Size:
- **M** for the organization model and directory (December–January).
- **S–M** for delegation (MVP-08).
- **M–L** for workflow assignees, reminders and delay notices (MVP-09, together with KI-59 and KI-62).

## Alternatives considered

| Option | For | Against |
|---|---|---|
| **A. Evolve the HR module tables** (this decision) | Already exists: tenant-wide, typed, with hierarchy, chart and admin pages; fastest path to MVP-06 | Tables mix structure with private HR data until HR is extracted |
| B. Template `departments` / `employees` objects | Already drive purchase routing; metadata-driven | Per app, so every app has its own organization; no hierarchy; JSONB records are slow for subtree checks in the permission path |
| C. New lean organization tables, HR module untouched | Cleanest boundary from day one | Rebuilds tables, API and pages that exist; two lists again until HR moves over |
| D. Organization fields directly on the app user | Smallest change; matches the MVP wording "assign a manager to each user" | People without a login cannot appear; user and employee lifecycles merge; departments still need their own table |
| E. Canonical shared entities for department and employee (ADR-001) | Metadata-driven; tenant extension fields; ERP mapping | Depends on ADR-001 (size L, not started); platform services need fixed semantics; JSONB in the permission path |

## Verification

- The same department and manager appear in the org chart, in purchase routing and in a department-scoped grant.
- A deactivated person no longer appears in the chart, and new tasks skip them.
- During a delegation from A to B, B sees and decides A's new tasks. History shows "B on behalf of A". After the end date, A sees the open tasks again.
- A delegation is refused if the user holds no approval authority in scope. B cannot pass A's authority on to someone else.
- A purchase request is routed up the requester's manager chain from the organization model, not from template records.

## Open questions

- **Q-ORG-1** (= Q-AU-2): Is a company inside a tenant the same as a Logo firm? Can a person belong to several companies?
- **Q-ORG-2:** Is one primary department per person enough for the pilot, or is a matrix organization needed?
- **Q-ORG-3:** Are approval limits per job title, per person, or both? In which currency?
- **Q-ORG-4:** During a delegation, may the principal still act on their own tasks? Today they can.
- **Q-ORG-5:** Is HR (shifts, attendance, vacations) a product to keep as a packaged app, or should its tables be removed?
- **Q-ORG-6:** For existing `purchase-starter` apps, do we migrate organization records automatically or recreate them (test data only)? When does the purchase runtime give way to the generic engine?
