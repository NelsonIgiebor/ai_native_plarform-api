# @@APP_NAME@@

This is a downloadable Angular snapshot of **@@APP_NAME@@**, exported from Sorte Builder version **@@PUBLISHED_VERSION@@**. Later Builder edits do not update this copy; export it again to get a newer snapshot.

## Run it on a customer's Linux server with Docker

The ZIP contains the Angular app and its static web server. It does **not** contain the Builder API, database, authentication server, or customer data. By default, the app calls the API gateway configured below.

1. Copy the ZIP to the Linux server and extract it:

   ```sh
   unzip @@APP_SLUG@@-angular-source.zip -d @@APP_SLUG@@
   cd @@APP_SLUG@@
   ```

2. Edit `public/runtime-config.json` and set `gatewayApiBaseUrl` to the gateway URL reachable by users' browsers. The exported app sends its `/builder` and `/blob` requests through this gateway. For example:

   ```json
   { "gatewayApiBaseUrl": "https://api.customer.example.com", "blobBaseUrl": "" }
   ```

   The default `/` uses the same origin as the app and works when the customer's reverse proxy routes `/builder` and `/blob` to the gateway. For a separate gateway host, set its full browser-reachable URL, including scheme and port if needed. Do not use a Docker-only service name such as `gateway`; browsers cannot resolve Compose service names. Older exports using `apiBaseUrl` remain supported, but new exports should use `gatewayApiBaseUrl`.

3. Install Docker Engine and the Docker Compose plugin on the server, then build and start the app:

   ```sh
   docker compose up -d --build
   docker compose ps
   docker compose logs -f tenant-app
   ```

   The app listens on port `8080` by default. Open `http://SERVER-IP:8080` on a machine that can reach the server. Set `APP_PORT=8090` in the shell before `docker compose up` to use port 8090 instead.

4. Configure the API gateway to allow the app's exact browser origin in its credentialed CORS allowlist. For the default port, that origin is `http://SERVER-IP:8080`; behind HTTPS, use the public app origin such as `https://app.customer.example.com`. Never use `*` for credentialed CORS.

5. Put a TLS reverse proxy such as Caddy, Nginx, or the customer's load balancer in front of the app for production use. Point DNS to that ingress and allow the resulting HTTPS origin in API gateway CORS.

The `public/runtime-config.json` file is mounted into the container, so changing the API URL on the server does not require rebuilding the image. Restart the container after changing it:

```sh
docker compose restart tenant-app
```

## Run for local development

Install Node.js 22.22.3 or newer in the Node.js 22 line (or Node.js 24.15 or newer) and npm. These minimum versions match the engines declared by the Angular packages in this export; older Node.js releases may fail during Angular compilation. Use `npm ci` to install the exact versions in `package-lock.json` and avoid a mixed Angular toolchain. With the default `gatewayApiBaseUrl` of `/`, `ng serve` proxies `/builder`, `/blob`, and `/auth` to `http://localhost:11000` through `proxy.conf.js`. Start the Aspire gateway locally first. If it uses another address, set the `SORTE_GATEWAY_URL` environment variable before starting the dev server. Then run:

```sh
npm ci
npm start -- --host 0.0.0.0
```

The development server prints the URL and port. The proxy avoids browser CORS during local development. For a separately hosted app, configure `gatewayApiBaseUrl` and allow the app origin in the API gateway's credentialed CORS allowlist.

## API access and supported components

Application users sign in through the gateway's `/builder/application-users/login` route using their tenant and application membership; record reads and writes use `/builder/*` routes. Accounts marked for a first-login password change are prompted to set a 12-character minimum password and sign in again. API authorization and field permissions remain enforced by the API. This frontend export does not move the database or backend to the customer's server. To operate without access to Sorte's gateway, the customer needs a separately deployed compatible API and data services.

The generated runtime implements common containers, headings, text, images, buttons, forms, record tables/data grids, metrics, basic charts, pivot tables with row/column grouping and totals, image galleries, status-grouped Kanban boards, a navigable month-view calendar, countdown/count-up/stopwatch controls, badges, icons, tooltips, timelines, simple Markdown headings/text, date-time inputs, and interactive front/back cards. Page buttons navigate only to visible menu destinations; external links accept absolute HTTPS URLs without embedded credentials. Forms render text, long text, numeric, boolean, date/time, email, phone, URL, static or gateway-sourced choice, multi-choice, radio, and configured lookup controls, and active application-user selectors for User fields. File fields upload to the Blob API (maximum 10 MB) and store the resulting application-scoped URL in the record. Uploads and downloads require an authenticated application user; the gateway and Blob API validate the signed tenant and application claims. `blobBaseUrl` defaults to the configured `gatewayApiBaseUrl` plus `/blob`; set it explicitly if the gateway exposes Blob API under another client-reachable route. Other specialized widgets such as barcode/QR readers and workflow automation may appear in the saved design but need matching runtime support before they execute in this export.

No signing keys, database connection strings, integration secrets, access tokens, or passwords are included in the archive. Keep API credentials on the API server; never place them in `runtime-config.json` or other frontend files.

