# Phase 1 deployment guide

## Local Aspire and Ollama

Use the existing `ANTSoftFederation.AppHost` and configured Ollama resource. Install/pull the configured model (default `qwen3:8b`) in the Ollama service before generating proposals. Configure `AI:Local:RequestTimeoutSeconds` from 60 to 3600 seconds; default is 900. The Ollama client timeout includes an additional 30-second allowance. Never expose the Ollama endpoint publicly without an explicit security design.

Start the existing AppHost using the repository's normal Aspire workflow. The Builder API now waits for the configured `qwen3:8b` Ollama model resource before starting, so a first-time model pull can delay Builder readiness. Confirm the Builder API, PostgreSQL and Ollama resources are available in the Aspire dashboard before trying generation. Do not apply migrations to production as part of local verification.

## Downloaded Angular source

The source export ZIP contains an Angular client and static Docker server. Extract it on the customer's Linux host, set `public/runtime-config.json` `gatewayApiBaseUrl` to a browser-reachable compatible gateway, then run `docker compose up -d --build`. The app listens on port 8080 by default; `APP_PORT` changes its published port. Configure HTTPS/reverse proxy and the gateway's credentialed CORS origin for production. Compose service names are not browser-reachable API URLs.

The archive does not include the Builder API, authentication service, database, blob storage or customer data. See the source template README for commands and troubleshooting.

## Verification state

No build, migration or deployment command was run for this report. Test and deployment results remain pending user verification.
