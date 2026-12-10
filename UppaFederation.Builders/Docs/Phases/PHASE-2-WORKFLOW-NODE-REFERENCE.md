# Phase 2 workflow node reference

| Node | Runtime behavior | Important constraints |
|---|---|---|
| `trigger` | Starts from record-created, record-updated, or manual start | Exactly one trigger per executable graph |
| `condition` | Deterministically selects `yes` or `no` | Both outputs required; field/operator/value validated |
| `approval` | Creates user/role tasks and resumes on decision | Approved/rejected required; returned route optional; levels and all/any groups supported |
| `email` | Queues a tenant email action | Recipient, subject and body are bounded; uses configured tenant mail service |
| `alert` | Queues in-app notifications | Recipient resolves to active application users or active direct/group role members |
| `connector` | Queues a configured HTTP/REST connector action | Connector must belong to the application and be enabled; outbound destination protections apply. By default it sends the full trigger record; an optional JSON object/array request template can map record fields with `{{FieldKey}}` placeholders. Exact placeholders retain the source JSON type. Template fields are validated against the trigger object and the expanded request is capped at 1 MB. Up to 20 JSON object paths can be selected with `responseMappings`, for example `[ { "path": "data.id", "key": "externalId" } ]`. Later conditions use `steps.externalId`; later email/connector templates use `{{steps.externalId}}`. Mapping keys must be unique, and the connector must precede every consumer path. Each mapped value is capped at 16 KB and the execution context at 64 KB. A JSON-object `sampleResponse` lets the simulator preview these mappings without calling the connector. Retries send the stable workflow action ID as `Idempotency-Key`; receiver-side deduplication depends on support by the target API. |
| `delay` | Queues a continuation for a future time | 1 minute through 30 days |
| `parallel-fork` | Creates tokens for multiple outgoing branches | At least two branches and a valid matching join required |
| `parallel-join` | Waits for every branch of its configured fork | Exactly one continuation and matching fork reference required |
| `end` | Completes an execution path | No outgoing connections |

Cycles, subprocesses, arbitrary code, document generation, and direct record-update actions are unsupported. Validation and runtime source are authoritative; this is not a claim that the listed behaviors have passed tests.
