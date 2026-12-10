# Inventory: organization structure, delegation and approval-workflow routing

> Status: working note (input for design docs), written 2026-12-10 from code inspection only (no build, no run, no DB).
> Scope: `Api/UppaFederation.Builders` (branch `master`) and `Clients/AntsoftBuilder`. Sibling notes: `builder-runtime.md`, `clients.md`, `platform-core.md`.
> Path convention: `B/` = `Api/UppaFederation.Builders/`, `C/` = `Clients/AntsoftBuilder/src/app/`; other paths are relative to `code/`.
> Labels: **verified** = read in code; **inferred** = reasoned from code, not executed; **UNVERIFIED** = not checked.

## Summary

- There are **two unrelated organization models** and neither is linked to a platform user entity. The HR module (typed EF tables) has the org chart but is used by no approval. The purchase template (JSONB records) drives purchase approvals but has no org chart and no department hierarchy.
- There are **two unrelated approval engines**: the generic workflow graph (`WorkflowGraphInterpreter` + `TenantWorkflowRuntimeService`) and the hard-coded purchase runtime (`PurchaseApprovalRuntimeService`). They also use **two unrelated delegation models** (`BuilderWorkflowDelegation` table vs. `approval-delegations` records).
- The generic engine has no "manager" assignee, no reminder time, and no manager delay notice. When a task's `DueAt` passes, the **whole workflow instance fails**.
- Creating a purchase `approval-delegations` record looks impossible because of a lookup bug (Q3). So purchase substitute routing is probably unreachable.

## Q1. Two organization models

### 1a. HR module (typed EF entities, tenant-wide, not per application) — verified
- `Department`: `Code`, `Name`, `ManagerId` (→ Personnel), `ManagerName` (encrypted free text, duplicates the manager), `ParentId` (department hierarchy), `EmailAddress[]`, shift settings (`B/Data/Entities/Hr/Department.cs:5-27`).
- `Personnel`: `Name`, `Code` (encrypted), `PersonnelCode`, `DepartmentId`, `JobTitleId`, `ManagerId` (self-reference), `EmailAddress` (encrypted), `AllowMobileAccess` + `MobilePassword` (encrypted, i.e. reversible, not hashed), `VacationApprovalList[]`, `AdvanceApprovalList[]` (`B/Data/Entities/Hr/Personnel.cs:5-58`).
- `JobTitle` (`Name`, `Code`, `DepartmentId`, `CoverJobTitles[]`) (`B/Data/Entities/Hr/JobTitle.cs:5-25`). The HR module also has `Vacation` and `VacationApprovalStep` (`ApproverId` → Personnel, `Status`, `ActionDate`, `Comments`, `StepOrder`) (`B/Data/Entities/Hr/VacationApprovalStep.cs:5-19`). These are plain data with CRUD only and no engine (inferred: no service reads them; `VacationApprovalList`/`AdvanceApprovalList` are referenced only in the field list, `B/Endpoints/Hr/HrManagementEndpoints.cs:131`).
- **Link to platform users: none.** `Personnel` has no `UserId`. Matching is possible only by e-mail, and no code does that (verified: entity fields; `db.Personnels` is used only in `B/Endpoints/Hr/*`).
- Deactivation: none. Delete is a soft delete (`RecordState.Deleted`) with no reference check (`B/Endpoints/Hr/HrManagementEndpoints.cs:332-343`; `B/Data/Entities/BuilderEntity.cs:12`).
- Manager validation: the manager must exist and cannot be the person themselves. There is **no cycle check** (`HrManagementEndpoints.cs:138`). The department parent cannot be itself, but there is also no cycle check (`:88-90`).
- API: `/api/v1/hr/{departments|personnel|job-titles|...}` (`HrManagementEndpoints.cs:24,82-193`; prefix `B/Program.cs:261-267`). Access is TenantAdmin of the same tenant or SystemAdmin only (`:520-526`).
- Org chart: `GET /api/v1/manager-children?tenantId=` builds a tree from `Personnel.ManagerId` only. Roots are people with `ManagerId == null`. Department and job title are optional filters (`B/Endpoints/Hr/ManagerChildrenEndPoints.cs:11-55`). **It does not filter `RecordState`, so deleted personnel appear** (`:16-17`, verified). People in a manager cycle never appear (inferred). The department hierarchy (`ParentId`) is not used. It is TenantAdmin/SystemAdmin only (`:76-83`).
- Client: 10 HR pages plus the org chart, all behind `tenantAdminGuard` (`Clients/AntsoftBuilder/src/app/app.routes.ts:69-80`). The org chart calls `manager-children` (`C/pages/builders/hr-management/resources/organization-charts/organization-chart.component.ts:59`).

### 1b. Purchase template org objects (metadata objects, JSONB records, per application) — verified
- `departments`: `name`, `department-code`, `department-head` (lookup → employees), `active` (bool). There is **no parent department** (`B/Data/BuiltInPurchaseTemplate.cs:260-265`).
- `employees`: `name`, `surname`, `personnel-code`, `department` (lookup), `job-title` (**free text**), `manager` (lookup → employees, "Reports to"), `work-email`, `portal-user-id` (**free text, admin-only**), `approval-limit` (decimal, admin-only), `active` (`:266-277`; admin-only config `:63-64`).
- `employee-absences` (`employee`, `absence-type` Vacation/Sick/Other, dates, `status` Scheduled/Active/Cancelled) and `approval-delegations` (`absent-employee`, `substitute-employee`, `start-date`, `end-date`, `status` Active/Cancelled, `notes`) (`:278-293`). Relationships are listed at `:384-388`.
- Link to users: `portal-user-id` is a typed string that becomes the task assignee (`B/Services/PurchaseApprovalRuntimeService.cs:112,318`). The approver is matched against the JWT `NameIdentifier` (`B/Services/PurchaseApprovalRecordRules.cs:50-51`). For Builder app and workspace users that value is `BuilderApplicationUser.Id` (`B/Services/BuilderApplicationUserService.cs:54`). Despite the label, the value must therefore be whatever ID the approver logs in with (inferred). Task notifications resolve recipients only through application memberships. A real Portal-user ID would end in "The assignee is not an active member of this application." (`B/Services/WorkflowExecutionWorker.cs:356`) (inferred).
- Validation (`B/Services/PurchaseOrganizationService.cs`): it runs only for apps whose template key is `purchase-starter` (`:15-16`). It checks the manager chain for self-reference and cycles, up to depth 64 (`:60-79`), absence date order (`:20-26`), and delegation rules (`:27-59`, see Q3). Deactivation is the `active` flag. Routing checks it for employees (`PurchaseApprovalRuntimeService.cs:286,303`) but **not for departments** (`:287-290`, verified).

### 1c. Platform users — verified
- `BuilderApplicationUser` (`Email`, `DisplayName`, `IsActive`, `DisabledAt`) and `BuilderApplicationMembership` (`ApplicationId`, `UserId`, `Role`, `IsActive`) have **no department, manager or job title** (`B/Data/Domain/BuilderApplicationUser.cs:4-14`, `BuilderApplicationMembership.cs:4-10`). Update and deactivate: `PUT/DELETE /api/v1/tenant-access/users/{id}` (`B/Endpoints/TenantAccessEndpoints.cs:69-92`).
- Portal and Identity users have no org fields either (grep for `ManagerId|DepartmentId|JobTitle` in Portal, Identity.Api, Models and Shared finds nothing).

### 1d. Which model approvals use — verified
- Purchase approvals use **only** the template records (1b) (`PurchaseApprovalRuntimeService.cs:271-324`). The generic graph engine uses **neither** org model. Assignees are user IDs, role keys, or `{{field}}` values from the record (Q2). The HR module is used by nothing outside `B/Endpoints/Hr/*`.
- **Conflict:** the org chart (MVP-06) exists only in the HR model, and approval routing (MVP-08/09) exists only in the purchase model. The two have different department, manager and job-title fields and no shared keys. A tenant would have to maintain both.

## Q2. Approval routing in the generic workflow graph

- Node types: trigger, condition, approval, email, alert, connector, data-update, delay, parallel-fork/join, end. Approval output ports are `approved`, `rejected` (exactly 1) and `returned` (0..1) (`B/Services/WorkflowGraphInterpreter.cs:493,524,527`) — verified.
- **Assignee types** — verified. An assignee is (a) a user GUID, (b) an application role key, or (c) `{{FieldKey}}`, which reads one or more user GUIDs from the record (`:97-103,145-174`). There are 1–20 distinct assignees per level (`:171-172,1224-1225`). Groups work only indirectly, through roles assigned to groups (`B/Services/TenantWorkflowRuntimeService.cs:326-327`, `IsActiveRoleMember`). **There is no manager, department-head or org-relative assignee type.** A manager can be targeted only if the record already holds the manager's user ID in a User field.
- **Multi-level:** an approval node has `approvalLevels` (1–20). Each level has `Name`, `AssignedTo`, `DueHours`, `EscalationHours`, `EscalateTo`, `PreventRequesterApproval` (default true) and `Mode` all/any (`WorkflowGraphInterpreter.cs:1188-1226`). Approval advances to the next level, and only the last level leaves via a port (`:834-845`) — verified.
- **Parallel:** within a level, `all` waits for every assignee and `any` finishes on the first approval. Under `any`, one rejection waits for the others while some are still pending (`:871-882`). Leftover tasks are closed as `cancelled` (`TenantWorkflowRuntimeService.cs:363-395`). Graph-level fork/join is also supported — verified.
- **Revision/return:** outcome `returned` is allowed only if the node has a `returned` edge (`TenantWorkflowRuntimeService.cs:342-343,350-351`). Where the item goes next is whatever node the designer connects; there is no built-in "back to requester and resubmit" (inferred).
- **Additional approval ("ek onay"):** missing. The only related function is manual reassignment, `PUT /workflow-tasks/{id}/assignment`, which is limited to app editors (`B/Endpoints/Workflow/WorkflowRuntimeEndpoints.cs:175-191`; `TenantWorkflowRuntimeService.cs:465-500,1585-1597`).
- **Approval policies:** `BuilderWorkflowApprovalPolicy {Key, Name, StepsJson}` (`B/Data/Entities/BuilderWorkflowApprovalPolicy.cs:6-12`; CRUD for app editors `B/Endpoints/Workflow/WorkflowApprovalPoliciesEndpoints.cs:13-95`). Saving checks that each static assignee is an active member or a role with members (`:31-35,130-169`). The runtime **never reads** the policy table. The client copies `policy.steps` into the node's `approvalLevels` (`C/pages/builders/workflows/workflows.component.ts:383-394`), so later policy edits do not reach workflows that already applied the policy (verified by grep: only the DbSet and the endpoints reference `WorkflowApprovalPolicies`).
- The state-machine `BuilderWorkflowTransition` (`FromState/ToState/Action/ConditionJson`) has no assignee concept (`B/Data/Entities/BuilderWorkflowTransition.cs:5-9`).
- The modular `Api/UppaFederation.Workflows` engine supports user/group/role principals (`Processes.cs:38,198`), but it is not hosted (`builder-runtime.md`). Identity.Api `GET /api/v1/approval-principals/me` (`Api/UppaFederation.Identity.Api/AppPrincipalEndpoints.cs:10-23`) also exists but is not running (`platform-core.md`).

## Q3. Delegation

### 3a. Generic: `BuilderWorkflowDelegation` — verified
- Fields: `ApplicationId`, `DelegatorUserId` **or** `DelegatorRole`, `DelegateUserId`, `StartsAt`, `EndsAt`, `Reason`, `IsActive` (`B/Data/Domain/BuilderWorkflowDelegation.cs:4-14`). There is **no scope field** (workflow, step or authority); a delegation covers every workflow in the application (`TenantWorkflowRuntimeService.cs:1298-1301`).
- API: `GET/POST/DELETE /api/v1/applications/{appId}/workflow-delegations` (`B/Endpoints/Workflow/WorkflowDelegationsEndpoints.cs:10-145`). **Only app editors** may create one (TenantAdmin, BuilderAdmin/Editor, or the app creator) (`:63`; `B/Services/ApplicationEditingPolicy.cs:7-15`). A user cannot delegate their own authority unless they are an editor. "Delete" sets `IsActive=false` (`:136-139`). The UI is in the workflow studio (`C/pages/builders/workflows/workflows.component.html:547-590`).
- Validation (`:64-103`):
  - Exactly one of user or role.
  - Self-delegation is blocked for user delegations (`:68`).
  - `EndsAt > StartsAt`.
  - The delegate, and the delegator user if any, must be active app members (`:72-79`).
  - A role delegation needs the role to have at least one active member (`:81-97`).
  - Overlap is checked only for the **same delegator** (`:99-103`).
- **Not checked:** whether the delegator holds the authority (a role delegation has no individual principal at all); re-delegation (the delegate may be a delegator elsewhere; the runtime honours only one hop, `TenantWorkflowRuntimeService.cs:1442-1445`); a past start date.
- Activation and expiry: a **time check at access time**, with no job. Inbox (`:1264-1301`), completion (`IsActiveDelegate`, `:1414-1474`), and new-task and due-soon notifications (`B/Services/WorkflowExecutionWorker.cs:300,482,516-524`) all compare `StartsAt <= now <= EndsAt`.
- Routing: tasks are **not re-routed**. `AssignedTo` keeps the principal. During the window the delegate also sees the task and can complete it, and so can the principal (inbox `:1309-1314`). Delegates are notified of new tasks while active. If a delegation starts after a task was created, the delegate gets no assignment notice for that task but does see it in the inbox (inferred). When the window ends, the delegate loses access automatically.
- Record of a delegated decision: the task keeps `AssignedTo` (principal) and `DecidedByUserId` (actor) (`:344-346`). The audit event `workflow.task.completed` stores `actedAsDelegate` and `originalAssignee` (`:378,435,286-287`). The task row has no explicit "on behalf of" column, and the inbox response has no delegation flag (`:1404-1409`).
- Purchase tasks: the inbox shows them to generic delegates, but `Decide` does not check delegations (`PurchaseApprovalRuntimeService.cs:467-475`), so a delegate who opens one gets 403 (inferred).

### 3b. Purchase: `approval-delegations` records — verified
- Validation (`PurchaseOrganizationService.cs:27-59`):
  - Start must not be after end; absent and substitute must be different employees (`:31-34`).
  - Coverage must fall inside a non-cancelled **Vacation** absence (`:48-52`).
  - The substitute must be active (`:57-58`).
  - Shortening or cancelling the vacation is blocked while coverage exists (`:81-107`).
- **BUG (verified by inspection, not run):** the absence is looked up as an `employee-absences` record **whose `Id` equals the absent employee's record ID** (`:43-45`), instead of an absence whose `employee` field equals that ID. That lookup can never match, so every save fails with "The absent employee has no matching absence record." (inferred). The same check runs on record create and update and through rule and workflow writes (`B/Services/TenantRecordService.cs:134,202`; `RuleRecordActionService.cs:71`; `WorkflowRecordUpdateService.cs:116`).
- Activation: evaluated **once, at submission** (`PurchaseApprovalRuntimeService.cs:298-317`). The substitute's own `approval-limit` must cover the amount (`:318`), which is the substitute's authority, not the principal's. There is no re-route when coverage ends, and only one hop (if the substitute is also absent, the walk moves up the manager chain, `:310-315`). No overlap check exists.
- Record: the task's `AssignedTo` is the substitute's `portal-user-id`. The routing metadata (substitute employee ID, name and limit) is written into **`LastError`** (`:111-113`). **The principal is not recorded** (verified).

## Q4. Self-approval prevention — verified
- Generic: an `approved` decision is blocked when the actor equals `instance.CreatedByUserId` and the level has `PreventRequesterApproval` (default true; always true for single-level nodes) (`TenantWorkflowRuntimeService.cs:353-359`; `WorkflowGraphInterpreter.cs:884-890,1210,1213`). This covers "via delegation" as well, because the check uses the actor. Gaps:
  - `rejected`/`returned` by the requester are allowed.
  - **SystemAdmin/TenantAdmin bypass** the check (`:358`).
  - The requester is `CreatedByUserId`, which for record triggers is the user who caused the event (`:81`), so an editor of a `record-updated` trigger counts as the "requester" (inferred).
  - Nothing at task creation stops the requester from being an assignee, so such a task can only be completed by an admin (inferred).
- Purchase: the requester field must equal the submitting user unless that user is privileged (`PurchaseApprovalRuntimeService.cs:459-462`). Routing skips the requester employee (`:318`). `Decide` blocks the actor if they match `requester` or the requester-employee's `portal-user-id` (`:180-190`). Admins bypass (`:187,477`). Risk: `requester-employee` is not cross-checked against `requester` (`:454-465`), so a user can pick another employee and route through that employee's department (inferred).

## Q5. Reminders and escalation — verified
- Per-step fields: `DueHours`, `EscalationHours` and `EscalateTo` per level (`WorkflowGraphInterpreter.cs:1200-1213`). These become `DueAt`, `EscalateAt` and `EscalateTo` on the task (`:1176-1180`; `B/Data/Entities/BuilderWorkflowTask.cs:10-12`). Escalation must come **before** due (`:1207-1209,1222`). There is **no reminder-time field**.
- Worker: `WorkflowExecutionWorker` runs every 10 s over all tenants (`WorkflowExecutionWorker.cs:18,29-32`).
  - At `EscalateAt` the task is **reassigned** to `EscalateTo`, the notification state is reset, and no audit event is written; the original assignee is lost from the row (`:130-145`).
  - At `DueAt` the **workflow instance is set to Failed** and its other tasks are cancelled (`:157-161,573-590`). This is the opposite of a reminder or escalation.
- Reminder: a single "Workflow task due soon" **in-app** notification, fixed at **1 hour before `DueAt`**, sent to the assignee, role members and active delegates (`:415-419,482,490-492`). It can be switched off per user (`B/Services/NotificationService.cs:60-61`; `B/Data/Domain/BuilderNotificationPreference.cs:8-9`).
- **Manager delay notification: missing.** No code resolves "the assignee's manager", and escalation targets only a static user, role or `{{field}}`.
- Delivery:
  - New task: in-app `BuilderNotification` row plus an e-mail queued as a `WorkflowAction` (`WorkflowExecutionWorker.cs:306,323`).
  - Notifications are DB rows plus a `notification.created` platform event, and that event is a **no-op** (`NotificationService.cs:64-79`; `B/Services/PlatformActionDispatcher.cs:55-57`). So there is no realtime push (inferred; Builders references Realtime only in bootstrap and tenant sync).
  - Requester outcome e-mails go through `WorkflowActions` (`TenantWorkflowRuntimeService.cs:1853-1914`; purchase `PurchaseApprovalRuntimeService.cs:326-406`).
- Purchase: routed tasks get **no `DueAt`** (`:108-115`), so they get no reminder or escalation. Step-mode tasks do get `DueAt` from `dueHours` (`:125`; `B/Services/PurchaseApprovalDefinition.cs:41-42`). The worker would then fail the instance while the record stays "In approval" and cannot be resubmitted (`:56-58`) (inferred).

## Q6. Status and history visibility — verified
- `GET /api/v1/workflow-instances?tenantId=` returns `Status`, `CurrentState` and tasks (`AssignedTo`, `DueAt`, `DecisionOutcome`, `DecisionComment`, `DecidedByUserId`, `CompletedAt`), filtered by record access (`WorkflowRuntimeEndpoints.cs:49`; `TenantWorkflowRuntimeService.cs:4-11,1120-1162`).
  - For graphs, `CurrentState` is a **node ID** or outcome, not a label (`:425-427`). The purchase runtime uses "In approval" and "Approval n of m" (`PurchaseApprovalRuntimeService.cs:87,230`).
  - "Waiting user" is the raw `AssignedTo` (a GUID or role key) with no display name (inferred from the DTO).
- `GET /api/v1/workflow-tasks/inbox` returns the caller's active tasks, including delegated ones (`:1257-1410`). It has no requester or record summary fields (`:1404-1409`).
- `GET /api/v1/workflow-instances/{id}/history` combines audit events (`EventType`, `ActorId`, `CreatedAt`, `DataJson` with outcome, comment, `actedAsDelegate`, `originalAssignee`) with completed tasks that have no audit row (`:1164-1255`). Purchase events go under `ResourceType = "purchase-approval"` (`PurchaseApprovalRuntimeService.cs:479-483`). Up to 200 entries are returned.
- UI: the inbox shows due date and a comment box and offers approve/reject/return (`C/pages/builders/workflow-inbox/workflow-inbox.component.ts:40-50`). History appears on the studio workflow page (`C/pages/builders/workflows/workflows.component.ts:193-215`), which is designer-facing. A requester-facing status page was not found (UNVERIFIED for published-app runtime screens).

## Q7. Purchasing template approval flow end to end — verified unless marked

1. **Seed:** template `purchase-starter` (`BuiltInPurchaseTemplate.cs:6`). The workflow `purchase-request-approval` has a `purchaseApproval` block: object and status fields, a `routing` map of object and field keys, and statuses, plus `tasks: [{name, assignedTo: "TenantAdmin"}]` (`:395-421`). Its parser requires 1–10 tasks even when routing is used (`PurchaseApprovalDefinition.cs:17-24`).
2. **Create request:** any object with key `purchase-requests`, **in any app**, is forced to `status = Draft`, and its status cannot change through record editing (`B/Services/TenantRecordService.cs:133,201`; `PurchaseApprovalRecordRules.cs:9-32`). This is a platform-wide hard-code with no template check.
3. **Submit:** `POST /api/v1/purchase-approvals/submit` (`WorkflowRuntimeEndpoints.cs:192`) has no try/catch, unlike its siblings. The generic start and complete routes refuse purchase workflows (`:12-14,20-22`). The client method `submitPurchaseApproval` (`C/core/builders/builders-api.service.ts:632-633`) **has no caller** in the Builder client or `Api/PublishedAppTemplate/src` (grep), so no UI path to submit was found (UNVERIFIED for other runtimes).
4. **Route** (`PurchaseApprovalRuntimeService.cs:271-324`): requester-employee → department → `department-head` → walk up the head's `manager` chain. The walk stops at the first active candidate (or their vacation substitute) with `approval-limit >= total-estimate`, who is not the requester and has a `portal-user-id`. The **requester's own manager is not the starting point.** If nobody qualifies, the request becomes `Cancelled` and the requester is e-mailed (`:88-104`).
5. **Task:** exactly **one** task, so the routed path is single-level (`:106-116`). Without `routing`, static steps with `dependsOn` and `dueHours` are used instead (`:117-128`).
6. **Decide:** `POST /api/v1/purchase-approvals/tasks/{id}/decision` accepts `approve|reject` only; a comment is required to reject (`:150-154`). The template's "Send back" and "Sent back" options are not supported (`BuiltInPurchaseTemplate.cs:161,163`). A reject closes the other tasks; the last approve sets `Approved` (`:201-230`).
7. **Hard-coded vs metadata:**
   - Metadata: object keys and some field keys come from `routing` (`PurchaseApprovalDefinition.cs:51-62`).
   - Hard-coded despite configuration: `active`, `approval-limit`, `portal-user-id`, `name`, `surname` (`PurchaseApprovalRuntimeService.cs:428-431`); `total-estimate`, `title`, `request-type`, `justification` (`:63,456`); absence and delegation field names (`:437-451`); `work-email` (`:343`); the statuses `Draft`, `In approval`, `Approved` in record rules (`PurchaseApprovalRecordRules.cs:16-31`).
   - Detection: by substring `"purchaseApproval"` (`:18-20`; `TenantWorkflowRuntimeService.cs:1402`) and by template key (`PurchaseOrganizationService.cs:16`).
   - AI scaffolding refuses `purchaseApproval` (`B/Endpoints/AI/AiApplicationScaffoldEndpoints.cs:470-471`).
   - The template's `approval-tasks` object and its "Approval inbox" screen are **never written** by the runtime (grep: only `BuiltInPurchaseTemplate.cs:154,321,467`). Real tasks live in `builders_runtime.WorkflowTasks`.

## MVP-06, MVP-08, MVP-09 coverage

| Criterion | Status | Evidence | What is missing |
|---|---|---|---|
| 06 Create/update/deactivate users | exists | `B/Endpoints/TenantAccessEndpoints.cs:69-92` (Builder users) | Not linked to any org record |
| 06 Create/update/deactivate departments | partial | HR CRUD `HrManagementEndpoints.cs:82-93,332-343`; purchase `departments.active` `BuiltInPurchaseTemplate.cs:264` | HR has delete only (no deactivate); routing ignores department `active`; two separate department lists |
| 06 Assign users to departments | partial | `Personnel.DepartmentId`; `employees.department` | Links personnel or employee records, not users; purchase links users only through free-text `portal-user-id` |
| 06 Manager per user | partial | `Personnel.ManagerId` (no cycle check); `employees.manager` (cycle check `PurchaseOrganizationService.cs:60-79`) | Not on the user entity; two models |
| 06 Org data usable in purchasing approvals | partial | `PurchaseApprovalRuntimeService.cs:271-324` | Only template records; HR data unused; generic workflows have no org access |
| 06 Org chart from department and manager data | partial | `ManagerChildrenEndPoints.cs:11-55` | HR only, admin only, includes deleted personnel, ignores department hierarchy; no chart for purchase data |
| 07.7 Job title per user | partial | HR `JobTitle` entity; purchase `job-title` is text | Not on the user; two models |
| 08 Define delegation (delegator, delegate, start, end, authorities) | partial | `BuilderWorkflowDelegation.cs:4-14`; purchase `approval-delegations` | No authority or workflow scope; editors only, no self-service; purchase records cannot be saved (bug, Q3b) |
| 08 Active from start, ends automatically | exists (generic) / partial (purchase) | access-time checks `TenantWorkflowRuntimeService.cs:1268-1270,1442-1445` | Purchase checks once at submission, by date |
| 08 New tasks go to delegate while active | partial | generic: inbox, completion and notices `:1309-1314`, `WorkflowExecutionWorker.cs:300`; purchase: substitute at submit `:308-319` | Generic tasks are not reassigned (principal and delegate share them); purchase ignores generic delegations |
| 08 Prevent self-delegation | exists | `WorkflowDelegationsEndpoints.cs:68`; `PurchaseOrganizationService.cs:33` | — |
| 08 Prevent delegating authority not held | missing | — | No check that the delegator holds the role or assignments or the limit |
| 08 Prevent re-delegation | missing | — | Not validated; runtime honours one hop only |
| 08 Record principal and delegate on approval | partial | `AssignedTo` + `DecidedByUserId`; audit `actedAsDelegate`/`originalAssignee` `:378,435` | No explicit column or UI; purchase does not record the principal |
| 08 Delegate cannot approve own request | exists (caveats) | `TenantWorkflowRuntimeService.cs:353-359`; `PurchaseApprovalRuntimeService.cs:187-190,318` | Admin bypass; approve-only check |
| 09 Approve/reject/revise/additional-approval steps | partial | ports `WorkflowGraphInterpreter.cs:493`; outcomes `TenantWorkflowRuntimeService.cs:342-351` | No additional approval; purchase is approve/reject only |
| 09 Route to user, role or org manager | partial | user/role/`{{field}}` `WorkflowGraphInterpreter.cs:145-174`; purchase head chain | No manager or department-head assignee in the generic engine |
| 09 Show status, step, waiting user | partial | `TenantWorkflowRuntimeService.cs:1120-1162,425-427` | Step is a node ID; waiting user is a raw ID or role; no requester view found |
| 09 Completion time and reminder time per step | partial | `DueHours`/`EscalationHours` `WorkflowGraphInterpreter.cs:1200-1213` | No reminder-time field; due time fails the workflow (`WorkflowExecutionWorker.cs:157-161`) |
| 09 Automatic reminder to user | partial | `WorkflowExecutionWorker.cs:415-492` | Fixed 1 h before due; in-app only; none for routed purchase tasks |
| 09 Delay notification to user's manager | missing | escalation is a reassignment `:130-145` | No manager resolution; no notification on delay |
| 09 Route to delegate, back to principal on end | partial | generic access-time window; purchase snapshot | No reassignment; purchase never returns |
| 09 Requester cannot approve own process, directly or via delegation | exists (caveats) | see Q4 | Admin bypass; reject/return allowed; requester = trigger user |
| 09 History: user, date, result, comment | exists | `TenantWorkflowRuntimeService.cs:1164-1255`; task fields `BuilderWorkflowTask.cs:26-30` | Studio UI only; escalations are not audited |
