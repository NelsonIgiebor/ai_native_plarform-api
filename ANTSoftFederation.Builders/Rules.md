# Rules metadata contract

Rules are tenant-scoped metadata records created through `POST /api/v1/rules` and evaluated through `POST /api/v1/rules/{ruleId}/evaluate`.

The `DefinitionJson` document supports:

```json
{
  "trigger": "record.created",
  "all": [
    { "field": "status", "operator": "eq", "value": "Approved" },
    { "any": [
      { "field": "amount", "operator": "gte", "value": 1000 },
      { "field": "priority", "operator": "eq", "value": "High" }
    ] }
  ],
  "validations": [
    { "when": { "field": "amount", "operator": "lte", "value": 0 }, "message": "Amount must be greater than zero." }
  ],
  "actions": [
    { "type": "notification.send", "recipientId": "user-id", "title": "Approval needed", "message": "A high-value request needs review." },
    { "type": "workflow.start", "workflowId": "00000000-0000-0000-0000-000000000001" },
    { "type": "record.field.set", "field": "status", "value": "Ready" }
  ]
}
```

`validations` is optional and accepts 1–20 entries. It is available only on object-bound `record.created` and `record.updated` rules. The root `all`/`any` condition first determines whether the rule applies; each validation's `when` describes an invalid state. If it matches, the record write is rejected with that entry's `message`. Every validation field and operator is checked against the selected object's schema. In the rule preview response, these messages are returned in `validationErrors`; preview never writes a record or runs actions.

Supported operators are `eq`, `neq`, `contains`, `startswith`, `endswith`, `gt`, `gte`, `lt`, `lte`, `isnull`, and `isnotnull`. `all` and `any` may be nested. Ordered comparisons parse numeric and date/time values using invariant formats before falling back to case-insensitive text comparison for legacy unbound definitions. Bound rules validate ordered operators and values against the selected field type. Evaluation returns `matched`, evaluation `errors`, `validationErrors`, and deduplicated action types. Use `event.audit` or `event.publish` as string actions; notification, workflow and field-set actions are objects with required fields. A `record.field.set` action can set a non-null primitive value on an active writable field of the rule's active bound object; it applies only to the matching persisted record, checks normal form and business-rule validation, and cannot target read-only, calculated, lookup, file, multichoice or user fields. It emits workflow triggers and audit records, but does not recursively enqueue another rule-trigger event. Replaying a field-set action is a no-op if the value is already present. Direct/manual rule execution rejects rules containing field-set actions so caller-supplied sample JSON cannot authorize changing an arbitrary record. Workflow actions may omit `recordId` when the triggering/execution data supplies a valid `recordId`. Connector calls are not available as background rule actions; invoke them through the authenticated connector endpoint.

Matched record-triggered actions are persisted as platform events before dispatch. Invalid legacy rule definitions are recorded as failed `rule.invalid` events and skipped so a stale automation does not turn an already-saved record write into an API error.

Rule changes require SystemAdmin, TenantAdmin, or Developer authorization and are protected by tenant ownership, optimistic version checks, JSON validation, size limits, and audit events. Every create, update, enable/disable, AI acceptance, restore, and delete records an immutable revision in `RuleVersions`.

Use `GET /api/v1/rules/{ruleId}/versions?tenantId={tenantId}` to view up to the most recent 100 revisions. Use `POST /api/v1/rules/{ruleId}/versions/{revision}/restore` with `{ "tenantId": "...", "expectedVersion": 3 }` to restore a revision. Restores always create a new revision with the rule disabled, preserving history and requiring a separate review before enabling it. Restoring fails with a conflict if the rule has changed since the caller loaded it, or if another rule now owns the historical key. Deleted rules retain their revision snapshots for audit, but are not recreated by this restore endpoint.

The `BuilderRule.Version` value is an EF concurrency token, so concurrent edits cannot silently overwrite one another. Concurrency conflicts are returned as HTTP 409 responses.
