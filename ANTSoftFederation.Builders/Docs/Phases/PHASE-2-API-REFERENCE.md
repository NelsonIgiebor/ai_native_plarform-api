# Phase 2 API reference

The endpoints below are relative to the Builder API/gateway route prefix. Most require authenticated workspace or application access; tenant and application IDs are checked against authenticated identity and stored ownership.

## AI workflows

- `POST /applications/{applicationId}/workflows/ai-propose`: request body contains `tenantId` and a 1–5,000 character `prompt`; returns a stored proposal ID, name/key/summary and native `definitionJson`.
- `GET /applications/{applicationId}/workflows/ai-proposals/{proposalId}?tenantId=...`: fetches only the pending proposal for the authenticated owner.
- `POST /applications/{applicationId}/workflows/ai-accept`: body contains matching tenant/application/proposal IDs; creates a workflow draft. Duplicate acceptance returns the previously created resource.

## Workflow management and runtime

Workflow CRUD, publish/deactivate/reactivate, simulation, task inbox, task completion, instance history, cancellation, failure inspection/retry, approval policy management, and delegation management are defined in `Endpoints/WorkflowsEndpoints.cs`, `WorkflowRuntimeEndpoints.cs`, `WorkflowSimulationEndpoints.cs`, `WorkflowApprovalPoliciesEndpoints.cs`, and `WorkflowDelegationsEndpoints.cs`.

Workflow simulation accepts sample record JSON and optional approval outcomes. For a single-assignee, single-level approval, the node ID may be used as the outcome key; otherwise use `nodeId|levelIndex|assignee`. Outcome keys must match an approval in the workflow, and values must be `approved`, `rejected`, or `returned` (case-insensitive). Simulation validates the decisions and evaluates the graph without sending notifications, calling connectors, or persisting runtime state.

Retrying a permanently failed action also reactivates sibling actions and approval tasks that were cancelled when the workflow failed, allowing parallel branches to continue. External side effects are at least once; see the implementation report for retry implications.

Workflow start and task completion return `403` when the caller lacks access and `404` when the referenced workflow, record, or task is absent. Task completion returns `400` for invalid decisions (including return without a configured correction route) and `409` for conflicting/inactive task state. AI proposal timeout/provider/validation statuses are documented in the AI generation reference.

### Workflow task notification recovery

- `GET /applications/{applicationId}/workflow-task-notifications/issues?tenantId=...`: lists up to 100 active workflow tasks whose assignment notice is awaiting delivery/retry. Requires application edit access and returns safe issue categories, not provider exception text.
- `POST /applications/{applicationId}/workflow-task-notifications/{taskId}/retry?tenantId=...`: clears the pending notification error and queues an immediate retry. Requires application edit access, verifies the task belongs to the requested tenant/application and is still active, and records an audit event. It does not change workflow or approval state.

The worker also retries these assignment notices with capped backoff. Manual retry is intended for cases where membership or email settings were corrected. Notification delivery and recovery have not been operationally verified in this work session.

## Rule trigger recovery

- `GET /applications/{applicationId}/rule-trigger-events/failed?tenantId=...`: lists up to 100 failed record-created/record-updated/record-deleted rule events for an application; requires application edit access.
- `POST /applications/{applicationId}/rule-trigger-events/{eventId}/retry?tenantId=...`: resets a failed event for worker processing and records an audit event; requires application edit access.
- `GET /applications/{applicationId}/rule-action-events/failed?tenantId=...`: lists up to 100 failed rule actions attributed to the application; requires application edit access.
- `POST /applications/{applicationId}/rule-action-events/{eventId}/retry?tenantId=...`: resets a failed rule action and records an audit event; the stored event's application and rule ownership are checked before retry.

Rule triggers are queued in the tenant runtime database transaction with the record change. Deletion events carry the pre-delete record snapshot and cannot start workflows. AI rule proposals support the same three record lifecycle triggers. Rule actions are written to the platform event queue with deterministic IDs per rule and record event, so replay does not create a second set of platform events. Rule action events now carry indexed nullable application/rule references; the migration backfills these references from existing valid rule payloads.

## Dashboards

- `POST /applications/{applicationId}/dashboards/ai/propose` and `/accept`: create and accept an owner-scoped dashboard proposal containing supported KPI, grouped bar-chart, or table widgets; all object and field references are validated against readable application metadata.
- `GET /dashboards/{dashboardId}/runtime?tenantId=...`: returns the dashboard, permission-filtered widget values, grouped chart series (at most 50 groups), and table rows (at most 100 records). Table columns, chart grouping/metric fields, and saved-filter fields are checked against the current viewer's field permissions on each request.

Manual dashboard widgets are created with `POST /dashboard-widgets` using the existing configuration JSON contract. `bar-chart` requires a numeric `field` and readable categorical/date `groupBy`; `table` requires 1–8 `fields`. Scalar widget types remain `record-count`, `sum`, `average`, `min`, and `max`.
