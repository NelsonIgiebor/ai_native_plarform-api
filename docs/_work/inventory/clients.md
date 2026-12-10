# Inventory: Angular frontends (AntsoftBuilder, ANTSoftDesignStudio)

Collected 2026-12-08 from source (read-only). Paths are relative to `code/`.
Abbreviations: `B/` = `Clients/AntsoftBuilder/` (git `sorte-dev/ai-native-platform-builder`, branch `master`, last commit `63993c5` 2026-12-08, msg `..`),
`D/` = `Clients/ANTSoftDesignStudio/` (git `sorte-dev/ai-native-platform-designstudio`, `master`, last `2f113be` 2026-12-06; working tree has uncommitted edits to `package-lock.json`, `public/i18n/{en,tr}.json`).
Gateway facts come from `Api/UppaFederation.LoadBalancing/appsettings.json` (YARP, `LoadFromConfig` in `Api/UppaFederation.LoadBalancing/Program.cs:39-40`).
`UNVERIFIED` = not checked at runtime or not traced to the end.

## Gateway route table used by both clients (`Api/UppaFederation.LoadBalancing/appsettings.json`)
| Path match | Cluster (address) | Transform | Notes |
|---|---|---|---|
| `/auth/**` | portalservice (`http://portal-service/`) | PathPrefix `/api/v1` | GET POST PUT DELETE OPTIONS |
| `/portal/**` | portalservice | `/api/v1/**` | unused by both clients |
| `/builder/**` | builderservice (`http://portal-builder/`) | `/api/v1/**` | methods GET POST PUT DELETE OPTIONS, **no PATCH** |
| `/builder/**` GET/HEAD + `Accept: text/html` (Order -1) | builderservice | none | serves Builder SPA |
| `/{**catch-all}` GET/HEAD/OPTIONS (Order 1000) | builderservice | none | serves Builder SPA |
| `/blob/**` | blobservice | PathPrefix `/api/v1` | |
| `/designer-studio/**` | designerstudioservice | `/api/v1/**` | Design Studio API |
| `/designer-studio-app/**` GET/HEAD/OPTIONS | designerstudioservice | none | Design Studio SPA (`UsePathBase("/designer-studio-app")`, `Api/UppaFederation.DesignerStudio/Program.cs:151`) |
| `/realtime/**` | realtimeservice | none | SignalR |
| `/payment/**`, `/integrations/**` | | | not called by these clients |

---

## 1. AntsoftBuilder (Builder Studio + Published App Runtime)

### Structure
- Angular `^22.3.2`, TypeScript `~6.0.2`, builder `@angular/build:application` (`B/package.json`, `B/angular.json`). Angular project name `SorteBuilder`, selector prefix `ant`.
- Workspace projects: `SorteBuilder` (app, root ``) and `sorteActionFlow` library at `B/projects/sorte-action-flow` (`B/angular.json`). Library is not imported anywhere in `src/` (single grep of `from '…'` imports); path alias `@antsoft/sorte-action-flow -> ../dist/sorte-action-flow` (`B/tsconfig.json:20`). Workflows use `@foblex/flow` directly (`B/src/app/pages/builders/workflows/workflows.component.ts:4`).
- Standalone bootstrap; `main.ts` loads `config/gateway.json` before `bootstrapApplication` (`B/src/main.ts`, `B/src/app/core/gateway-config.ts`).
- Providers: `provideHttpClient(withInterceptors([authInterceptor]))`, router with `withComponentInputBinding/withRouterResources/withViewTransitions`, `provideCopilotKit({})`, `provideDynamicForm(...withMaterialFields())`, Transloco, ECharts, `provideExperimentalWebMcpTools([{name:'greet'…}])` demo tool (`B/src/app/app.config.ts`).
- State: Angular signals in root services (e.g. `AuthService`, `PublishedApplicationSessionService`, `B/src/app/core/services/auth/`); no NgRx/store library in `B/package.json`. RxJS for HTTP.
- UI libs actually imported in `src/` (import grep): Angular Material/CDK, FontAwesome, ECharts/ngx-echarts, ngx-color, ngx-quill, `@ng-forge/dynamic-forms(-material)`, `@foblex/flow`, signature_pad, leaflet, ngx-qrcode-styling, crypto-js, `@microsoft/signalr`, `@copilotkit/angular`, `@ag-ui/client`, angular-gridster2 (mock page only). Tailwind v4 via `@tailwindcss/postcss` (`B/.postcssrc.json`, `@use "tailwindcss"` in `B/src/styles.scss:3`); `ng-diagram` only as CSS import (`B/src/styles.scss:5`).
- Declared deps with no TS import found in `src/`: `@ionic/angular`, `@ng-forge/dynamic-forms-ionic`, `@ng-select/*`, `@fullcalendar/*`, `add-to-calendar-button`, `ngx-mask`, `ngx-currency`, `ngx-mat-timepicker`, `libphonenumber-js`, `express`, `@angular/platform-server` (no SSR entry in `B/src/`). (UNVERIFIED for side-effect/style-only usage.)
- Path aliases `@core/*`, `@pages/*`, `@builders/*`, `@shared/*`, `@sorte-components/*`, …; `@auth/* -> app/auth/*` points to a non-existent dir (`B/tsconfig.json:19-31`; auth lives in `B/src/app/pages/auth/`).
- Package manager mix: `package-lock.json` + `packageManager: npm@12.2.3`, but also `pnpm-lock.yaml` and a `pnpm-workspace.yaml` with placeholder values (`allowBuilds: esbuild: set this to true or false`) (`B/pnpm-workspace.yaml`).

### Routes / feature areas (`B/src/app/app.routes.ts`)
- Public: `''` landing, `login`, `signup`, `change-password` (authGuard).
- Published runtime: `app/:tenantId/:applicationId/:screenKey` (publishedApplicationGuard → `TemplateScreenComponent`); `published/:tenantId/:applicationId/assistant` (published-app login + AI assistant).
- Full-screen studio pages (authGuard): `builder/applications/:id/{design,forms,data-sources,rules,dashboards,integrations,documents,email-templates,jobs,workflows}` and `builder/applications/:id/screens/:screenKey` (studio preview of a screen; `?preview=draft` loads draft).
- Shell `builder` (`LayoutComponent`, authGuard): `dashboard` (SystemStatus), `ai-governance` (SystemAdmin), `tenant-configurations`, `canonical-models` (SystemAdmin), `business-vocabulary`, `user-management/users`, `user-management/application-access/{groups,roles,applications,permissions}`, `applications`, `applications/new`, `templates-hub` (SystemAdmin), `scheduled-job-runs`, `subscription`, `notification-preferences`, `workflow-inbox`, `hr/*` (10 HR pages), `forms/:objectId`, `workflows`, `assistant` (mock), `custom-dashboard` (mock). `data` and `reports` both load `ApplicationCreateComponent` (placeholders).
- Mock/dead code confirmed: `B/src/app/assistant/` (button `[disabled]="true"`, used in header), `B/src/app/pages/ai-chat/` (static data in `data/ai-chat.ts`), `B/src/app/pages/custom-dashbaords/` (gridster), `B/src/app/pages/builders/builders-shell.component.ts`, `application-design.component.ts` (route uses `PageTreeDesignerComponent`). `B/public/config/menu.json` and `intergrations.json` are not referenced from TS.

### Backend communication
- Base URL: `gateway.json` → `gatewayApiBaseUrl`, `designerStudioUrl`, `blobUrl`, `publishedAppsBaseDomain`, `publishedApplication` (`B/src/app/core/gateway-config.ts`). Static dev file: `{"gatewayApiBaseUrl":"/","designerStudioUrl":"/designer-studio-app/","blobUrl":"/designer-studio-app/"}` (`B/public/config/gateway.json`). In prod `/config/gateway.json` is generated by middleware in `Api/UppaFederation.Builders/Program.cs:103-165` (base domain from `Builder:Hosting:BaseDomain`, default `uppaplatform.com`; resolves subdomain via `X-Uppa-Published-Host` header to `publishedApplication {tenantId, applicationId, startScreenKey}`).
- Dev proxy `B/proxy.conf.js`: `/auth`, `/builder` (bypass for `GET` + `Accept: text/html` → Angular), `/realtime` (ws), `/designer-studio-app` → `http://localhost:11000`. Not proxied: `/blob`, `/portal`, `/designer-studio`.
- Almost all API calls go through one 1027-line service `BuildersApiService` with base `${gateway}/builder` (`B/src/app/core/builders/builders-api.service.ts:705-712`) → builderservice. Exceptions: `/auth/*` (`auth.service.ts`), `/blob/applications/{id}/documents/{fileId}` (`builders-api.service.ts:980`), `/realtime/hub` (`B/src/app/core/services/signalr.service.ts:34`), `/photos/*`, `/company-logo/*` (`get-photo.service.ts:25-30`, no gateway route → would hit SPA catch-all; UNVERIFIED if used), dropdown API paths configured by designers (`dropdown-options.service.ts:30-45`, gateway-origin-only), HR org chart (`organization-service.service.ts:10`), webhook URL display (`integrations.component.ts:96`).
- Main `/builder/*` resource groups (from `builders-api.service.ts`): `applications/*` (screens, pages/{id}/definition, theme, data-objects, generate-crud, validate, publish, drafts, draft-preview, published, versions, source-export, solutions, template-updates, rules, dashboards, workflows, connectors, email-templates, scheduled-jobs, ai-*), `designer/applications/{id}`, `designer/draft`, `objects/{id}/{records,record-capabilities,form-definition}`, `records/*`, `relationships`, `application-menu`, `application-modules`, `workflows/*`, `workflow-instances/*`, `workflow-tasks/*`, `rules/*`, `dashboards/*`, `dashboard-widgets/*`, `connectors/*`, `connector-credentials/*`, `templates/*`, `tenant-configurations/*`, `tenant-access/*`, `canonical-model-catalog/*`, `business-vocabulary/*`, `ai/{policy,usage,available-models,personal-model}`, `hr/*`, `application-users/*`, `published-runtime/{assistant,favourites}`, `builder-workspace/*`, `subscription/usage`, `notifications/preferences`, `purchase-approvals/*`, `system/dashboard`.
- Realtime: SignalR `HubConnectionBuilder` to `/realtime/hub`, `accessTokenFactory: () => authService.token()`, event `RealtimeEvent` → snackbar (`signalr.service.ts:34-62`); started from `B/src/app/app.component.ts:65`.

### Auth (`B/src/app/core/services/auth/`)
- Portal/enterprise: `POST /auth/login {userName,password}`, `/auth/refresh`, `/auth/logout`, `/auth/change-password` (`auth.service.ts:174-299`).
- Builder workspace (individual): `POST /builder/builder-workspace/{login,signup,refresh,change-password}`, `…/login/SendForgetPasswordCode?email=` (`auth.service.ts:200-258`); `authMode: 'builderWorkspace'` in session.
- Published-app end user: `POST /builder/application-users/login {tenantId,applicationId,email,password}`, `/builder/application-users/change-password` (`builders-api.service.ts:862-867`); session in `sessionStorage['sorte.published-app.session']`; roles from JWT claim `builder_app_role` (`published-application-session.service.ts:12,28-40`).
- Storage keys: `localStorage['sorte.portal.session']` (both portal + workspace), `accessToken`, `currentUser`, `mustChangePassword`, fallbacks `tenantId`/`companyId` (`auth.service.ts:41,74-77,166-172`); UI keys `sorte-builder-theme`, `antsoft-builder-language` (`language.service.ts:30`), `antsoft-builder-sidebar`, `sorte-builder-remembered-email`, `published-app-theme` (`template-screen.component.ts:50`); legacy `hotel.theme`/`hotel.themeSkin` (`theme.service.ts:19-42`), `hotel.language` (unused `core/language-selector/language-selector.ts`), `Vipasx.salt` (`encrpt-decrpt-pwrd.service.ts:24`).
- Interceptor (`auth.interceptor.ts`): only for same-origin URLs under `['/auth','/portal','/builder','/blob','/designer-studio','/realtime']`; always `withCredentials: true`; adds `Authorization: Bearer` and `X-XSRF-TOKEN` (from `XSRF-TOKEN` cookie, unsafe methods). Public (no token): `/auth/{login,refresh,logout}`, `/builder/builder-workspace/{login,signup}`, `/builder/application-users/login` (line 40). On `/app/...` pages, record/published requests use the published-app token (lines 30-43). 401 → published logout + redirect to `/published/:t/:a/assistant`, else portal logout + `/login` (lines 58-74).
- Guards: `authGuard` (ensureSession → refresh; forces `/change-password`), `systemAdminGuard`, `tenantAdminGuard`/`tenantConfigurationAdminGuard` (identical logic), `publishedApplicationGuard` (`role.guard.ts`, `auth.guard.ts`, `published-application.guard.ts`).
- Traps (all verified in code; AGENTS.md list is accurate):
  - Admin bypass: guard admits `SystemAdmin`/matching `TenantAdmin` to `/app/...` without a published session (`published-application.guard.ts:16`), but interceptor then sends `tokenFor(applicationId)` = null, no fallback to `auth.token()` (`auth.interceptor.ts:41-43`) → relies on cookies.
  - Portal-branch `refreshToken()` does not call `scheduleRefresh()` (`auth.service.ts:260-261`); only workspace branch reschedules.
  - `/builder/builder-workspace/refresh` not in public list (`auth.interceptor.ts:40`).
  - `PublishedAssistantAgentService` uses `@ag-ui/client` `HttpAgent` with custom `fetch` (adds Bearer from published session + `credentials:'include'`, **no** `X-XSRF-TOKEN`, bypasses interceptor) (`B/src/app/pages/published-app-assistant/published-assistant-agent.service.ts:7-18`).
  - `PermissionService.has()` returns true for any of the standard roles (System Admin, Admin, Portal Developer, Tenant Admin, Integrator, Portal User, User) before checking permission strings (`permission.service.ts:10-19`) → permission checks are effectively role checks.
  - `hasAnyRole` also decodes roles from the raw `localStorage['accessToken']` (`auth.service.ts:124-138`).
  - Gateway `builderservice` route excludes `PATCH`, but client uses PATCH for `screens/{id}/title` and `scheduled-jobs/{id}/enabled` (`builders-api.service.ts:510,664`) → likely 404/405 through gateway (UNVERIFIED at runtime).
  - `/blob/*` call is not proxied in dev (`B/proxy.conf.js`) → document download fails on `ng serve` (UNVERIFIED at runtime).

### Designers and how metadata is saved
| Designer | Route / file | Save calls |
|---|---|---|
| Page/screen designer (page tree, blocks, shell, menu, AI) | `builder/applications/:id/design` → `B/src/app/pages/builders/application-design/designer/page-tree-designer.component.ts` (1646 lines) | `PUT /builder/applications/{id}/pages/{pageId}/definition {tenantId, definitionJson}`; screens `POST/PUT/DELETE …/screens`, `PATCH …/screens/{id}/title`; menu `application-menu`; `POST …/drafts` (draft from published app); undo stack (50) in memory; `canDeactivate` → `canLeave()` |
| Form designer (object + fields + form layout) | `…/forms` → `form-designer/form-designer.component.ts` | `GET /builder/designer/applications/{id}`, `PUT /builder/designer/draft` (`SaveDesignerDraft`: object key/name, form key/name, `layoutJson`, `fields[]`, `B/src/app/core/builders/interfaces/save-designer-draft.ts`) |
| Data/entity designer + publish | `…/data-sources` → `data-sources/data-sources.component.ts` | `POST …/data-objects`, `relationships`, `application-modules`, `generate-crud`, `POST …/validate` then `POST …/publish {tenantId, applicationId, subdomain}` (lines 210-274) |
| Workflow designer (`@foblex/flow`) | `…/workflows` → `workflows/workflows.component.ts` (1489 lines) | `createWorkflow/updateWorkflow {definitionJson}` (nodes/connections), `POST /builder/workflows/{id}/publish`, simulate, approval policies, delegations, retries |
| Rule designer | `…/rules` → `rules/rules.component.ts` | rules CRUD, `rules/evaluate`, `rules/{id}/versions`, `…/versions/{v}/restore` |
| Dashboard designer | `…/dashboards` → `dashboards/dashboards.component.ts` | dashboards + `dashboard-widgets` CRUD/order |
| Integration/connector designer | `…/integrations` | `connectors`, `connector-credentials`, execute |
| Email template builder, scheduled jobs | `…/email-templates`, `…/jobs` | `email-templates`, `scheduled-jobs` |
| Documents ("solutions") | `…/documents` | `POST …/solutions?tenantId=` (multipart), `solutions/search` |
| Tenant-level catalogs | `canonical-models`, `business-vocabulary` | `canonical-model-catalog/{draft,publish}`, `business-vocabulary/{system,tenant}/{draft,publish}` |
- No dedicated report designer or API designer found; `builder/reports` loads `ApplicationCreateComponent`.
- Page metadata format: `{schemaVersion:1, children: PageNode[]}`; client validation in `parsePageDefinition` (≤500 KB, depth ≤12, ≤500 nodes, known component types, unique ids) (`B/src/app/core/builders/page-definition.ts:8-40`); comment says backend/publish validation is authoritative.
- Other application ops in `B/src/app/pages/builders/applications/applications.component.ts`: template updates review/apply, source export (`GET …/source-export?framework=angular|vue|react`, `builders-api.service.ts:447-450`), deletion request + SystemAdmin review (`application-deletion-requests/{id}/review`, line 376). `applicationVersions()` API method exists but no caller found in `pages/`/`layout/`.

### Published-app runtime
- Client-side metadata interpreter: `TemplateScreenComponent` loads one bundle `GET /builder/applications/{id}/published?tenantId=` (or `draft-preview` when `?preview=draft`) with PascalCase `Screens, Modules, Forms, Objects, Menus, ThemeJson, PublishedVersion` (`B/src/app/pages/builders/template-screen/template-screen.component.ts:136-196`, `builders-api.service.ts:858-860`).
- Screen `DefinitionJson` → `parsePageDefinition` → `PageTreeRuntimeComponent`; block types resolved via a fixed `runtimeComponentRegistry` (pagination, gallery, data-grid, kanban, crud, data-table, pivot, display, form…) — "Stored JSON cannot select arbitrary code" (`B/src/app/core/builders/runtime-component-registry.ts`). Forms render via `RuntimeFormComponent` → `PlatformDynamicFormComponent` (`@ng-forge/dynamic-forms`) (`runtime-form.component.ts:7-10`).
- Menu filtering by `builder_app_role` claims (published) or portal permissions; admins see all (`template-screen.component.ts:149-152`, `B/src/app/core/builders/runtime-navigation.ts`). Data via `/builder/records/query`, `/builder/objects/{id}/records`, `record-capabilities`.
- Studio routes `/builder/applications/{id}/screens/{key}` are rewritten to `/app/{t}/{a}/{key}` at runtime (`template-screen.component.ts:80-86`).
- Subdomain boot: if `gateway.json.publishedApplication` is set and path is `/`, client `replaceState` to `/app/{tenantId}/{applicationId}/{startScreenKey}` (`gateway-config.ts:37-41`). Client default `publishedAppsBaseDomain = 'sortebilisim.com'` vs backend default `uppaplatform.com` (`gateway-config.ts:12`, `Api/UppaFederation.Builders/Program.cs:108`).
- `[innerHTML]` used for `introHtml` and template previews (`template-screen.component.html:53`, `templates.component.html:14`) (Angular sanitizer applies; UNVERIFIED content source).

### AI features
- Studio AI (all `POST /builder/...`, JWT via interceptor): app scaffold `applications/ai-scaffold/{propose,proposals/{id},create}` (`builders-api.service.ts:651-661`); page designer `applications/{id}/ai-designer/propose` (line 647); workflows `ai-propose`, `ai-accept`, `workflows/{wid}/{ai-explain,ai-edit-propose,ai-test-scenarios}`, `ai-workflow-edits/{pid}/accept` (lines 550-566); rules `rules/ai/{propose,accept}`; dashboards `dashboards/ai/{propose,accept,proposals/{id}}`. Pattern: propose → user accepts → server applies.
- AI governance (SystemAdmin): `ai/policy` GET/PUT, `ai/usage`, `ai/available-models`, `ai/personal-model` (`B/src/app/pages/ai-governance/ai-governance.component.ts:29-58`).
- Published app assistant: page `/published/:t/:a/assistant` uses CopilotKit `CopilotChat` with a self-managed AG-UI `HttpAgent` → `POST /builder/published-runtime/assistant/{applicationId}/ag-ui`; custom event `published_ui` delivers a generated view (`published-app-assistant.component.ts:142-143`, `published-assistant-agent.service.ts:36-45`). `@ag-ui/client` 1.0.2 is only a transitive dep (not in `B/package.json`; present in `B/package-lock.json:114`).
- In-runtime assistant panel: `POST /builder/published-runtime/assistant {applicationId,prompt}` + favourites (`template-screen.component.ts:264-285`).
- MCP: only a demo WebMCP tool `greet` (`app.config.ts:52-61`); dev-tool MCP config `B/.mcp.json` and `B/.codex/config.toml` both run `npx -y @angular/cli mcp`; devDep `@ng-forge/dynamic-form-mcp`.

### Build / deploy
- `outputPath: { base: "../../Api/UppaFederation.Builders/wwwroot", browser: "" }`, default config `production`, budgets 8 MB warn / 9 MB error, `outputHashing: all` (`B/angular.json`). `npm run build` overwrites `Api/UppaFederation.Builders/wwwroot`.
- Scripts: `start` (4200, proxy), `start:aspire` (`--host 0.0.0.0 --port 4202`), `build`, `watch`, `test`, `sorte` (prod AOT), `build:sorte-action-flow` (`B/package.json`). Aspire runs `npm run start:aspire` in `../../Clients/AntsoftBuilder` on 4202 (`Api/UppaFederation.AppHost/Bootstraping/ApplicationServiceRegistrations.cs:298-302`). No `environments/` files; runtime config only via `gateway.json`. `<base href="/">` (`B/src/index.html:13`).

### i18n / tests / tooling
- Transloco, langs `en`,`tr`, default `en` (`app.config.ts:42-50`); JSON statically imported at build (`B/src/app/transloco-loader.ts`). 2805 en vs 2798 tr keys; `node tools/check-ui-translations.mjs` **currently fails** ("English and Turkish catalog keys must match": en-only `landing.features.*` (8), `ui.uppaPlatform_builder_studio`; tr-only `landing.navigation`, `ui.uppa_builder_studio`). 17 translation helper scripts in `B/tools/`.
- Tests: `@angular/build:unit-test` + Vitest + jsdom, `vitest/globals` types (`B/tsconfig.spec.json`); 28 `*.spec.ts` (mostly `B/src/app/core/builders/`). No e2e.
- Lint/format: Prettier (`printWidth 100`, singleQuote, angular parser for html) (`B/.prettierrc`), `.editorconfig`; no ESLint config or lint target. Strict flags `noPropertyAccessFromIndexSignature`, `noImplicitOverride`, `noImplicitReturns` (`B/tsconfig.json:8-11`).
- Present: `B/.codex/config.toml`, `B/.mcp.json`, `B/.vscode/{extensions,launch,tasks}.json`, `B/sort-rest.rest` (REST client file, not read), `B/AGENTS.md`. **`B/design-docs/` does not exist**, although `B/AGENTS.md` links 10 files under it.

### Git hygiene (`B/.gitignore`)
- Line 59: `AGENTS.md` → ignored (confirmed with `git check-ignore -v`: `.gitignore:59:AGENTS.md`); `AGENTS.md` is untracked. Lines 3-5: `/dist/`, `**/dist/`; 44: `/.angular/`.
- `CLAUDE.md`, `*.md`, `docs/`, `design-docs/`, `.claude/` are **not** ignored. Tracked `.md`: `projects/sorte-action-flow/README.md`, `src/app/shared/components/README.md`.

### Layers covered
- L1 Experience & Consumption: Builder Studio web portal (`/builder/*`), published-app end-user runtime (`/app/...`, subdomain boot), end-user AI assistant (AG-UI/CopilotKit), developer-studio features (source export, documents). Studio-side assistant drawer/chat = mock only.
- L2 Metadata Production & Governance: visual designers (page, form, data/entity, workflow, rule, dashboard, integration, email, jobs), AI designers (propose/accept for app/page/workflow/rule/dashboard), import/export (solution upload, source export, template updates), validation (`/validate` + client `parsePageDefinition`), approvals (app deletion requests; workflow approval policies are runtime), publishing/versioning (app publish with subdomain, draft-from-published, workflow publish, rule versions/restore, canonical model + vocabulary draft/publish). No approval step before app publish found in client.

---

## 2. ANTSoftDesignStudio (template authoring)

### Structure
- Angular `^22.2.3` (one minor behind Builder), TS `~6.0.2`; single app project `ANTSoftDesignStudio`, prefix `app`, no `projects/` (`D/angular.json`, `D/package.json` name `sorte-design-studio`).
- Effectively a single-component app: `SorteStudioAppComponent` (`D/src/app/app.component.ts` 1238 lines, `.scss` 3945 lines, `.html` 413) is bootstrapped (`D/src/main.ts`) and also the only route target; `D/src/app/app.routes.ts` has `''` + `**`, and there is no `<router-outlet>` in `app.component.html` → router is effectively unused.
- Feature folders: `features/auth` (auth screen, change password), `features/editor` (canvas grid, element palette/tree, properties/theme/shell inspectors, page manager, Figma import, dashboard chart preview, `TemplatePageStore` signal store) (`D/src/app/features/`).
- State: signals (`D/src/app/features/editor/template-page-store.service.ts`). Imports actually used: Angular core/common/forms/router, Transloco, FontAwesome, echarts/ngx-echarts (import grep). Declared but not imported: Material/CDK, `@copilotkit/angular`, `@microsoft/signalr`, `@ng-forge/*`, `@ng-select/*`, gridster, ng-diagram, quill, moment, ngx-mask, etc. (`D/package.json`). Tailwind v4 (`D/src/styles.scss:1`).

### Backend communication
- `D/public/config/gateway.json` = `{"gatewayApiBaseUrl":"http://localhost:11000"}`; fallback is the same constant (`D/src/app/gateway-config.ts:3`). API base `designerStudioUrl() = ${gateway}/designer-studio` (line 21) → designerstudioservice `/api/v1/**`.
- No `proxy.conf.js`, no `proxyConfig` in `serve` → dev calls cross-origin `http://localhost:11000` with credentials (CORS required; UNVERIFIED).
- Endpoints (`D/src/app/app.component.ts:656-1168`): `GET/POST /designer-studio/studio/templates`, `GET/PUT …/studio/templates/{id}/draft {definition}`, `POST …/studio/templates/{id}/releases` (multipart `version, changeNotes, packageFile`), `POST …/releases/generate {version, changeNotes}`, `POST /designer-studio/studio/releases/{id}/submit`, `GET /designer-studio/review/releases`, `POST …/review/releases/{id}/{publish,reject}`, `GET /designer-studio/templates` (catalog), `GET …/templates/{key}/{version}/package`; Figma `POST …/studio/templates/figma/import {fileUrl, accessToken, nodeId}` (`D/src/app/features/editor/figma-import.service.ts:39-44`) — user's Figma token is sent to the backend.
- Auth endpoints: `/auth/login`, `/auth/refresh`, `/auth/logout`, `/auth/change-password` (Portal identity) (`app.component.ts:262,289,323`, `features/auth/change-password.component.ts:42`).

### Auth
- Portal account only; SSO restore via `POST /auth/refresh` with cookies on startup (`app.component.ts:260-277`).
- Access: roles `systemadmin` or `designer` (case-insensitive) from token claims `role`/`roles`/MS role URI + `user.role(s)` (`app.component.ts:31-63,1006-1017`); review/publish UI for `SystemAdmin` (line 183).
- Storage: `localStorage['antsoft.designstudio.session']` (`app.component.ts:29`), `localStorage['accessToken']`, `antsoft-designstudio-language`.
- Interceptor `D/src/app/auth.interceptor.ts`: same route list as Builder; Bearer from `localStorage['accessToken']`; `withCredentials: true`; **no `X-XSRF-TOKEN`** header (Builder sends it).
- Trap: in prod both SPAs are served from the same gateway origin (`/` and `/designer-studio-app/`), so `localStorage['accessToken']` is shared: Studio logout/reject removes it (`app.component.ts:331,1022`), and Builder writes it on login (`B/src/app/core/services/auth/auth.service.ts:76`). Cross-app effects UNVERIFIED at runtime.

### Designer and metadata saving
- Visual template designer: multi-page canvas (page types `dashboard|page|login|change-password`), elements, application shell, theme, layout columns, data models; saved as one draft `definition` object `{pages, dataModels, shell, theme, layout}` via `PUT /designer-studio/studio/templates/{id}/draft` (`app.component.ts:630-667`).
- Release lifecycle: upload `.anttemplate`/ZIP or generate release from draft (semver-validated `version`, `changeNotes` ≤4000) → submit → SystemAdmin publish/reject → catalog browse/download (`app.component.ts:225-236,895-960`; `D/README.md`). README omits `releases/generate` and Figma import.
- How Builder consumes the published catalog (template updates / `/builder/templates`) is a backend concern — UNVERIFIED.

### Runtime / AI
- No published-app runtime; canvas preview only. No AI/assistant/AG-UI/MCP usage in `D/src/` (grep). Dev-tool MCP only: `D/.mcp.json`, `D/.codex/config.toml` (Angular CLI MCP).

### Build / deploy
- `outputPath.base: "../../Api/UppaFederation.DesignerStudio/wwwroot"`, `baseHref: "/designer-studio-app/"` (dev config resets to `/`), budgets 4/5 MB (`D/angular.json`). Backend: `UsePathBase("/designer-studio-app")`, `MapFallbackToFile("index.html")` (`Api/UppaFederation.DesignerStudio/Program.cs:151-179`).
- Trap: the built `wwwroot/config/gateway.json` keeps `http://localhost:11000` (`Api/UppaFederation.DesignerStudio/wwwroot/config/gateway.json`); no deploy doc mentions overriding it (grep of `Api/DEPLOYMENT.md`, `DEV-DEPLOYMENT.md`, `Dockerfile.project`, `compose.yaml`) → UNVERIFIED how prod gets the right URL.
- Scripts: `start`, `start:aspire` (`--port 4203`), `build`, `watch`, `test`, `sorte` (`D/package.json`). README says `npm start:aspire` (should be `npm run start:aspire`) and calls 4203 "the default" (only with `start:aspire`) (`D/README.md`). Aspire: `design-studio-ui` on 4203 (`ApplicationServiceRegistrations.cs:313-315`). `D/.github/workflows/` exists but is empty.

### i18n / tests / tooling
- Transloco `en`/`tr`, default `en`, statically imported JSON (`D/src/app/app.config.ts`, `D/src/app/transloco-loader.ts`); `tr` locale registered (`D/src/main.ts`). 413/413 keys, parity OK. No translation check script.
- Tests: Vitest via `@angular/build:unit-test`; 2 spec files (`D/src/app/app.spec.ts` 10 cases incl. role gate and Figma import, `logo-widget.component.spec.ts`). Prettier + `.editorconfig` same as Builder; no ESLint.

### Git hygiene (`D/.gitignore`)
- Line 57: `AGENTS.md ` (trailing space + CRLF) → still ignores `AGENTS.md` (`git check-ignore -v`: `.gitignore:57:AGENTS.md`). No `AGENTS.md` currently exists in `D/`.
- `CLAUDE.md`, `*.md`, `docs/` not ignored. Only tracked `.md`: `README.md`.

### Layers covered
- L1: developer studio for template authors (web), template catalog browse/download. No end-user portal, no AI assistant.
- L2: visual template designer, Figma import, package import (upload) and generation, validation (semver + server-side manifest validation per README; UNVERIFIED), approvals (submit → SystemAdmin review publish/reject), versioning (template releases).

---

## Findings for design docs
1. Builder is two products in one bundle: Builder Studio (`/builder/*`) and Published App Runtime (`/app/:tenantId/:applicationId/:screenKey`). Runtime is a client-side interpreter of a published bundle (`/builder/applications/{id}/published`) with a closed component registry (`B/src/app/core/builders/runtime-component-registry.ts`).
2. `/builder` is both SPA route prefix and API prefix. This is handled both in dev (`B/proxy.conf.js` bypass) and in the gateway (`builderstudio-routes` with `Accept: text/html`, Order -1). API calls must not send `Accept: text/html`.
3. Both production builds write straight into backend `wwwroot` folders (`Api/UppaFederation.Builders/wwwroot`, `Api/UppaFederation.DesignerStudio/wwwroot`). Builder's prod `gateway.json` is generated by the backend; Design Studio's is a static file with `localhost:11000`.
4. Three auth models in Builder (portal `/auth`, workspace `/builder/builder-workspace`, published user `/builder/application-users`); Design Studio uses portal auth only, plus roles `SystemAdmin|Designer`. Storage keys are listed above. Treat them as a compatibility contract.
5. Verified traps to put in CLAUDE.md: admin access to `/app` with no token, portal refresh scheduled only once, AG-UI agent with no XSRF header, `PermissionService.has()` short-circuit, PATCH missing from the gateway `builderservice` route, `/blob` missing from the dev proxy, shared `localStorage['accessToken']` across the two SPAs, two default base domains (`sortebilisim.com` client vs `uppaplatform.com` server).
6. Docs gaps: `B/AGENTS.md` links `B/design-docs/*`, but that folder does not exist. `AGENTS.md` is gitignored in both repos, while `CLAUDE.md`/`docs/` are not. So either a `CLAUDE.md` gets committed or `.gitignore` gets changed (B line 59, D line 57).
7. i18n parity check fails in Builder right now (11 key mismatches). Design Studio is in parity but has uncommitted i18n edits.
8. Neither client has a report designer or an API designer. Builder's `builder/reports` and `builder/data` are placeholders. The Studio's own AI chat/assistant is mock. Real AI is backend-mediated propose/accept plus the published-app AG-UI assistant.
9. Dead/mock code and unused dependencies are significant in both repos (list above). Design Studio is a single 1.2k-line component with an unused router.
10. The AppHost also starts `../../Clients/SortePlatformPortal` on 4204 (`ApplicationServiceRegistrations.cs:304`), but that folder is not in `code/Clients/`. The portal UI location is UNVERIFIED.
