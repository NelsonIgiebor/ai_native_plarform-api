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

### Workflow data-update node

The native graph node type is data-update. Its settings contain an updates JSON object with 1–20 data-object field keys and string, number, or boolean literal values. Save/publish binding validation requires every key to be a writable, non-calculated field on each object the trigger can target; execution rechecks that the workflow and source record belong to the same tenant and application, plus field ownership and type. It applies values only to the record that started the workflow, then runs normal form, relationship, record-rule, and aggregate validation. The record write and rule/workflow trigger outboxes share a transaction and the tenant/object advisory lock. The currently executing workflow is excluded from its own record-updated event to prevent a self-restart loop; other matching published workflows receive the event. After a data-update action completes, downstream workflow steps use the persisted updated record data, including after an approval pause. Retries are safe when the same requested values have already been committed. Dynamic expressions, JSON/collection values, and targeting other records are not supported by this node.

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

### Cross-record aggregate validation

Rule definitions may include `aggregateValidations` to cap a numeric field's total for records sharing one or more group fields. Example:

```json
{
  "objectId": "<data-object-guid>",
  "trigger": "record.created",
  "aggregateValidations": [
    {
      "field": "amount",
      "groupBy": ["departmentId", "fiscalYear"],
      "maximum": 50000,
      "message": "Budget limit exceeded."
    }
  ]
}
```

The rule must target one object, use `record.created` or `record.updated`, and contain only aggregate validations. Each rule can declare at most 20 checks; a check sums an Integer or Decimal field, groups by 1–4 distinct scalar fields, and has a non-negative numeric maximum. File, upload, and multi-choice fields cannot be grouping keys. Enabled parseable aggregate rules fail closed if their object-bound definitions or referenced fields are invalid. Malformed JSON is logged and skipped because its target object cannot be reliably determined.

Enforcement runs synchronously in the shared tenant record create/update endpoints, signed webhook record intake, and rule-driven `record.field.set` writes. An object-scoped PostgreSQL transaction advisory lock serializes these writes across instances before the current total is read and the proposed write is committed. The current record is excluded during updates. Exceeding the cap rejects the write with the configured validation message. This lock is cooperative: direct SQL and specialized domain code that writes runtime records without the shared service do not participate. The rule simulator validates that the sample includes a numeric sum value and populated scalar grouping values, but it does not query existing records or verify the live total; it reports that limitation in the UI.

## Dashboards

- `POST /applications/{applicationId}/dashboards/ai/propose` and `/accept`: create and accept an owner-scoped dashboard proposal containing supported KPI, grouped bar-chart, or table widgets; all object and field references are validated against readable application metadata.
- `GET /dashboards/{dashboardId}/runtime?tenantId=...`: returns the dashboard, permission-filtered widget values, grouped chart series (at most 50 groups), and table rows (at most 100 records). Table columns, chart grouping/metric fields, and saved-filter fields are checked against the current viewer's field permissions on each request.

Manual dashboard widgets are created with `POST /dashboard-widgets` using the existing configuration JSON contract. `bar-chart` requires a numeric `field` and readable categorical/date `groupBy`; `table` requires 1–8 `fields`. Scalar widget types remain `record-count`, `sum`, `average`, `min`, and `max`.
