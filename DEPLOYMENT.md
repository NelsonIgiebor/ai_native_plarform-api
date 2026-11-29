# Sorte platform deployment with Docker Compose

This Compose deployment runs the Builder, Portal, Gateway and supporting services. It is the current self-managed deployment package; it does not yet include a self-hosted Builder license activation service. `SystemAdmin` and `sysAdmin` accounts are platform operators and are not subject to tenant business rules, quotas, or paid-plan checks.

## Prepare the host

1. Install Docker Engine and the Docker Compose plugin on a supported Linux host.
2. Copy `.env.example` to `.env` and replace all placeholder secrets. Keep `.env` private and back it up securely.
3. Add the Builder/Gateway browser origins to the gateway's `Cors:Origins` configuration as an exact JSON string array. Do not use wildcard origins because authentication uses credentials.
4. For private GHCR images, authenticate as a user who can read the packages:

   ```sh
   echo "$GHCR_READ_TOKEN" | docker login ghcr.io -u YOUR_GITHUB_USERNAME --password-stdin
   ```

   The token needs `read:packages`; never save it in `.env` or commit it.

5. Start services:

   ```sh
   docker compose pull
   docker compose up -d
   docker compose ps
   ```

## Public access and TLS

Only the Gateway and selected administration tools publish host ports by default. Put a TLS reverse proxy (for example, Nginx, Caddy, or a managed load balancer) in front of the Builder frontend and API gateway. Configure DNS and certificates for each public hostname. Keep PostgreSQL, Redis, and RabbitMQ ports private to the Docker network in production.

For Builder-hosted published applications, set `PUBLISHED_APPS_BASE_DOMAIN` (default `sortebilisim.com`), create wildcard DNS for `*.${PUBLISHED_APPS_BASE_DOMAIN}` to the public ingress, and configure a wildcard HTTPS certificate there. Route these tenant hosts through the Gateway and preserve the original `Host` header. Compose sends the wildcard host to the Builder SPA/API while explicit service routes retain precedence. The Builder resolves the published subdomain and sends root visits to that application's start screen. DNS records and certificates are operator-managed and are not provisioned by this Compose stack.

An exported Angular source package hosted on a customer server follows a separate path: point its customer hostname at that host/ingress, serve its static build, and configure its API gateway and HTTPS separately. This Compose project does not create customer DNS records or certificates and does not provide customer-local API infrastructure.

## Update and recovery

1. Back up PostgreSQL databases and named volumes before an upgrade.
2. Choose an explicit image tag when operating production (`IMAGE_TAG`); avoid silently updating production from `latest`.
3. Set the selected image tag and run `docker compose pull` then `docker compose up -d`.
4. Verify service health and inspect `docker compose logs --tail=200 SERVICE` for failures.
5. Restore databases and named volumes together from a consistent backup. Test restore procedures in a separate environment.

Do not use `docker compose down -v` for routine upgrades; it deletes persistent application data.

## AI

The Builder uses local Ollama with `qwen3:8b` by default in this Compose file. The initial model pull can take time and requires sufficient disk, memory, and CPU/GPU resources. A customer-provided AI endpoint can be configured separately in Builder settings.

## License and support boundary

Self-hosted license activation, offline grace behavior, automated updates, and formal supported-version policy are not implemented by this package yet. Until those are delivered, customer operation relies on the published source and container artifacts; customers own host security, TLS, backups, database recovery, and uptime.
