# Phase 2 workflow engine design

## Execution path

```mermaid
flowchart LR
  R[Record create/update] --> O[Transactional trigger outbox]
  O --> W[Workflow worker claims event with lease]
  W --> I[Deterministic graph interpreter]
  I --> T[Persist approval tasks]
  I --> A[Persist side-effect action outbox]
  A --> X[Worker dispatches email, alert, connector or delay]
  X --> I
  T --> D[Authorized decision]
  D --> I
  I --> E[End state and audit]
```

The interpreter evaluates conditions using the record snapshot and persists execution state for parallel fork/join context. Approval completion and action completion lock the workflow instance row before resuming execution. Workflow instances retain a pinned definition so later edits do not silently change an in-flight process.

## Reliability boundaries

Outbox event/action claims carry lease IDs and heartbeat timestamps. Failed work is scheduled with bounded exponential backoff and a terminal failed state. Duplicate record events are correlated with trigger-event IDs; concurrent active instances are protected by uniqueness and conflict recovery. An external side effect can still be duplicated if the remote system completes it but the worker loses its lease before recording completion; integrations should use an idempotency key when the remote API supports one.

The task worker discovers tenants from all workflow definitions, including archived definitions. Deactivating a workflow prevents new starts through the published-workflow checks but does not stop due-time processing, escalation, retries or task notifications for instances already running. The due-task scan filters to running workflow instances before applying its bounded page limit, then locks those instances with `SKIP LOCKED`; stale tasks from stopped instances therefore cannot occupy the scan page ahead of live work. This source change is unbuilt and unverified.

## Limits

Graph validation currently rejects cycles and unsupported node types. Restart, outage, retry and duplicate-delivery guarantees are based on source inspection only here; no integration tests were run.
