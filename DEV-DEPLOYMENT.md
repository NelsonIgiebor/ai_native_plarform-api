# Dev server deployment (Docker Hub + Watchtower)

## How it works

| Branch | Who | What happens |
|---|---|---|
| `master` | everyday development | nothing is built or deployed |
| `deploy` | merge `master` into it when you want to deploy | CD builds 9 images → Docker Hub `sortedev/sorte:<service>-dev` → Watchtower updates the dev server |

1. **CI** (`api-ci.yml`) builds the whole solution for every pull request. No images, no secrets.
2. **CD** (`services-deploy.yml`) runs on every push to `deploy`. It builds the Builders and DesignerStudio UIs from their client repos' `master` into the services' `wwwroot`, builds all 9 service images with `Dockerfile.project`, and pushes them to the private repo `sortedev/sorte`, one tag per service (`portal-builder-dev`, `portal-gateway-dev`, …).
3. **Watchtower** on the dev server checks those tags every 5 minutes and recreates any service whose image changed. It sends a Gotify notification when it does.

### Deploying

```powershell
git switch deploy
git merge master
git push            # CD runs; the server updates within ~5 minutes of CD finishing
```

To redeploy with no code change (e.g. to pick up new UI commits in the client repos): `git commit --allow-empty -m "redeploy" && git push`.
The **Run workflow** button only appears once the workflow exists on `master`.

## One stack: `sorte`

The AppHost sets the Compose project name to **`sorte`**, so all containers are grouped as one stack wherever they run: `docker compose ls`, Docker Desktop, and Portainer's **Stacks** page. You can stop, restart or read logs for the whole stack at once.

- **Server, CLI:** `docker compose --env-file .env.dev up -d` (see below).
- **Server, Portainer:** *Stacks → Add stack* → name `sorte` → upload `docker-compose.yaml` → load variables from `.env.dev` → *Deploy*.
- **Your own machine:** the same files and command in Docker Desktop. Stop `aspire run` first, because the ports overlap. The app is at `http://localhost:11000`.

This is a Compose project, not Docker Swarm. Watchtower doesn't update Swarm services.

The Compose file is generated from the AppHost (`aspire publish`), so the AppHost is the single source of truth. Regenerate it only when the AppHost changes (new service, setting, port or volume). Code and UI changes don't need it.

## One-time setup

### Docker Hub (`sortedev`, free Personal plan)
- **One private repository: `sorte`.** The free plan allows one private repo, so all 9 services share it and are told apart by tag (`sorte:portal-builder-dev`, `sorte:portal-gateway-dev`, …).
- **The repository must stay private.** The services' `appsettings.json` files, which ship inside the images, contain keys and connection strings.
- **Storage:** the free plan's private repo comes with 2 GB. CD only pushes the moving tags, with no per-commit tags. Each image still records its commit in the label `org.opencontainers.image.revision` (`docker inspect`).
- **Pull limit:** 200 pulls per 6 hours for a signed-in free account. Checking for updates doesn't count; only actual downloads do. If Watchtower's logs show `toomanyrequests`, increase `WATCHTOWER_SCHEDULE` to every 15–30 minutes.
- **Two personal access tokens:** *Read & Write* for GitHub Actions, *Read-only* for the dev server.

### GitHub secrets (ai-native-platform_api)
| Secret | Value |
|---|---|
| `DOCKERHUB_USERNAME` | `sortedev` |
| `DOCKERHUB_TOKEN` | Docker Hub read/write token |
| `CLIENT_REPOS_TOKEN` | fine-grained PAT with *Contents: read* on ai-native-platform-builder and ai-native-platform-designstudio |

### Dev server
- Docker Engine + Compose plugin. The deploy user is in the `docker` group.
- Folder `/opt/sorte` holding `docker-compose.yaml` and `.env.dev`.

## First deployment

1. Push `deploy` and wait until CD has pushed all 9 images.
2. On a dev machine, from `Api/`, generate the Compose file:
   ```powershell
   aspire publish -o ANTSoftFederation.AppHost/aspire-output
   ```
3. Copy `aspire-output/docker-compose.yaml` to `/opt/sorte/`. Create `/opt/sorte/.env.dev` from `aspire-output/.env.dev.example` and fill it in.
4. On the server:
   ```bash
   cd /opt/sorte
   docker login -u sortedev                 # read-only token, for the first pull
   docker compose --env-file .env.dev pull
   docker compose --env-file .env.dev up -d
   docker compose --env-file .env.dev ps
   ```
   The first start downloads the Ollama models (`qwen3:8b`, `qwen3-embedding:0.6b`), which takes a while.
5. Open Gotify at `http://<server>:7777` and sign in as `sorte` with `GOTIFY_ADMIN_PASSWORD`. Create an application called `watchtower`, put its token into `GOTIFY_APP_TOKEN`, then run `docker compose --env-file .env.dev up -d watchtower`.
6. Open the app through the gateway: `http://<server>:11000`.

## Verify Watchtower

Merge a small change into `deploy` and push. When CD finishes, within 5 minutes:
```bash
docker compose --env-file .env.dev logs --tail=50 watchtower
```
Only the 9 labelled .NET services are updated. Postgres, Redis, RabbitMQ, Ollama, Gotify and Watchtower itself are never touched.

## When the AppHost changes

Watchtower only swaps images. For a new service, environment variable, port or volume: repeat step 2, copy the new `docker-compose.yaml` (and any new `.env` keys) to the server, and run `docker compose --env-file .env.dev up -d`.
