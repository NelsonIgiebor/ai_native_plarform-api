# Phase 2 AI generation reference

## Workflow proposal flow

The existing AI workflow endpoints accept a natural-language prompt for a draft application, call `AiInferenceService`, constrain the model to the native Foblex graph contract, validate the graph and connector references, and persist a short-lived proposal scoped to tenant, application and owner. Generation receives bounded metadata for up to 100 application objects, up to 500 total fields, up to 100 active roles with an active application member, and the enabled HTTP/REST connector catalog. It receives no records, user identities, or connector credentials. The prompt requires exact catalog field/object/role identifiers and asks the model to avoid field-dependent steps when the trigger object is ambiguous. A separately authorized accept action creates a draft `BuilderWorkflow`; publishing remains explicit and uses normal workflow validation.

The local default model is configured as `qwen3:8b`. `AI:Local:RequestTimeoutSeconds` controls inference timeout; timeout responses are `504`, unavailable provider responses are `503`, and invalid generated graphs are `422`.

The workflow list proposal card now renders the proposed node list and transitions before acceptance; malformed or missing graph previews disable the create-draft action. Acceptance remains a separate explicit action that creates a draft and opens the existing designer. Angular source-only, unbuilt and unverified.

## Limits

AI proposes workflow definitions only; it cannot execute actions, publish, access credentials, run SQL or invent connector URLs. Model output is not the source of truth. Builders validates and executes the accepted graph. Proposal output and acceptance are source-inspected, not verified by automated tests here.

Draft workflows also support an AI edit-proposal flow. Editors can modify a selected step, insert one connected step, or request a whole-graph revision. Whole-graph proposals must preserve the exact existing trigger node and its binding. All proposals are parsed and rebound to current application metadata before storage and again at acceptance; a caller reviews the change list and explicitly saves the returned draft graph.

AI business-rule proposals use the same structured rule validator as manually authored rules. Conditions may compare compatible fields from the selected object's schema by supplying `valueField` instead of a literal `value`; proposals remain reviewable and do not execute arbitrary code. This rule-generation extension is source-only and unverified.
