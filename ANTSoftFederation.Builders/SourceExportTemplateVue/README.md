# @@APP_NAME@@ · Vue 3

Vue 3 + TypeScript + Vite source export of published version @@PUBLISHED_VERSION@@. Screens, menus, data objects and fields are loaded from `public/application.json`; API calls use the gateway in `public/runtime-config.json`.

Run `npm install` and `npm run dev`. For deployment serve `dist` and route `/builder` and `/blob` through the gateway. This metadata driven client includes authorized menu access, login with the required first-login password change, recursive screen tree controls with sanitized designer styling, record-count KPI cards, grouped bar chart summaries, image galleries, Kanban lanes, generic data forms (including authenticated file upload/download through the Blob API), capability checks, and record lists. Chart subtypes currently share the grouped bar presentation; gallery pagination and several advanced Angular-only widgets are not yet translated into Vue equivalents. Node.js 20.19+ or 22.12+ is required by the pinned Vite toolchain.
