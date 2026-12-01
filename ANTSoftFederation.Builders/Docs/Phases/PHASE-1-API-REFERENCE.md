# Phase 1 API reference

Routes below are relative to the Builder API's configured route prefix and gateway mapping.

## AI application proposals

### `POST /applications/ai-scaffold/propose`

Authenticated tenant user. Body: `{ "tenantId": "<guid>", "prompt": "...", "provider": "ollama", "model": "qwen3:8b" }`. Provider/model are optional and must match workspace policy. Returns a normalized proposal and server-issued `proposalId`. The proposal expires after 24 hours. Proposals can include native relationships in `{ key, name, sourceObjectKey, targetObjectKey, cardinality }` form; cardinality is one of `one-to-one`, `one-to-many`, `many-to-one`, or `many-to-many`. Relationship object keys must resolve to objects in the same proposed application. Optional generated metadata includes up to four simple metric dashboards, four validation-only rules, and four workflows; AI generation asks for at most one dashboard, two validation rules, and one simple approval workflow, and omits them when not relevant. Rules are saved disabled and workflows remain drafts; the proposal UI displays each optional item before acceptance. Permission suggestions are advisory only; scaffold generation does not create permission grants or integrations.

### `GET /applications/ai-scaffold/proposals/{proposalId}?tenantId=<guid>`

Returns only the pending proposal owned by the authenticated user in the authorized tenant.

### `POST /applications/ai-scaffold/create`

Requires application-creation authorization. Body includes tenant, application key/name/type and the proposal returned by the server. The server reloads and uses the stored proposal rather than trusting client-edited proposal content. Returns created application metadata; it remains a draft.

Common errors: `400` invalid request; `403` unauthorized/AI policy; `404` proposal not found; `409` expired, accepted or duplicate key; `422` invalid generated proposal; `503` provider unavailable; `504` inference timeout.

## Publication and source export

### `POST /applications/{applicationId}/publish`

Uses existing Builder publication authorization, validation, versioning and snapshot behavior. Publishing is always explicit.

### `GET /applications/{applicationId}/source-export?tenantId=<guid>`

Requires application edit access and an active paid subscription, except SystemAdmin. Returns a ZIP of the published Angular source snapshot. Free-plan access returns `403` with code `source_export_requires_plan`; missing published snapshot returns `404`.

### `GET /applications/{applicationId}/user-options?tenantId=<guid>`

Published-application runtime route. Requires an authenticated application user whose token is bound to the requested application, or an authorized Builder editor. Returns active application member IDs and display names for exported `User` form fields; it does not return email addresses or other account data.

## Exported application file uploads

The exported Angular runtime sends multipart form data with a `file` part to `POST /blob/applications/{applicationId}/files?tenantId={tenantId}` at the gateway. The gateway prefixes `/api/v1` before forwarding to Blob API. The service accepts non-empty files up to 10 MB, stores them under tenant/application-scoped directories, and returns a `url` relative to `/blob` for saving in a Builder record field. Downloads use `GET /blob/applications/{applicationId}/files/{fileId}?tenantId={tenantId}` and require the same application-user bearer token.

Both routes validate the signed `builder_user`, `tenant_id`, and `builder_application_id` claims against the route IDs; request-supplied IDs cannot widen access. Platform SystemAdmin tokens are also accepted. Configure exported `gatewayApiBaseUrl` to the browser-reachable gateway root; when omitted, `blobBaseUrl` defaults to that gateway root plus `/blob`. Compose deployments persist these files in the `blob-application-content` volume. The source implementation and deployment configuration have not been built or runtime-verified.

For complete request/response contracts, consult the endpoint DTOs in `Endpoints/AiApplicationScaffoldEndpoints.cs` and `Endpoints/PublishingEndpoints.cs`.
