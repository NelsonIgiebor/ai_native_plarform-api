# Build and publish Aspire application images to Docker Hub

This guide records the workflow used to publish the eight .NET application images and run the generated Docker Compose deployment on a Linux server.

## What gets published

The script `ANTSoftFederation.AppHost/scripts/push-images-to-dockerhub.sh` builds and pushes only these application projects, using the shared `Dockerfile.project`:

- Blob API
- Designer Studio
- Load Balancing gateway
- Payment Gateway
- Builders
- Portal
- Realtime
- WebSite

Image destinations are read from `ANTSoftFederation.AppHost/aspire-output/.env.Production`. The current values use the `gurelsoycaner` Docker Hub account. With no tag specified, Docker uses `latest`.

RabbitMQ, PostgreSQL/pgvector, Redis, Ollama, and the Aspire dashboard are not built or pushed by this script. Compose pulls those images from their configured registries when needed.

## Prerequisites

- Docker Desktop is running on the development machine.
- Git for Windows (Git Bash) and the Docker CLI are installed.
- The Docker Hub repositories named by the image variables exist. Repository names must match the image references in `.env.Production`.
- `ANTSoftFederation.AppHost/aspire-output/.env.Production` is available and contains the correct image destinations and deployment configuration.

Keep `.env.Production` private: it contains credentials and application secrets. Do not commit it to source control or paste its contents into logs or chat. Transfer it securely to the server.

## Build and push from Windows

Open PowerShell at the repository root (`S:\SOFTWARE\ANTSOFT\System\Api`) and run the script through **Git Bash**, not the Windows `bash` command (which may launch WSL without Docker integration):

```powershell
& 'C:\Program Files\Git\bin\bash.exe' -lc 'cd /s/SOFTWARE/ANTSOFT/System/Api && bash ./ANTSoftFederation.AppHost/scripts/push-images-to-dockerhub.sh Production'
```

The script checks Docker and the environment file, prompts for Docker Hub login, builds each .NET image from `Dockerfile.project`, tags it using the corresponding image variable, and pushes it. The Dockerfile compiles into the runtime-image directory and fails the build if the expected app DLL is missing. Wait for all eight `Pushing ...` operations to finish successfully.

Alternatively, from a Git Bash window already at the repository root:

```bash
bash ./ANTSoftFederation.AppHost/scripts/push-images-to-dockerhub.sh Production
```

For a different Aspire environment, provide its name as the argument and ensure the matching `.env.<name>` file has the desired image references.

## Deploy on the Linux server

Copy these generated files to the same directory on the server:

- `ANTSoftFederation.AppHost/aspire-output/docker-compose.yaml`
- `ANTSoftFederation.AppHost/aspire-output/.env.Production` (transfer securely; do not commit it)

If any Docker Hub repositories are private, authenticate on the server as the image owner before pulling:

```bash
docker login --username gurelsoycaner
```

Then, from the directory containing both files, pull the referenced images and start the application:

```bash
docker compose --env-file .env.Production -f docker-compose.yaml pull
docker compose --env-file .env.Production -f docker-compose.yaml up -d
```

Compose pulls the application images from Docker Hub and the dependency images from their configured registries. It does not push images. Do not use an unrestricted `docker compose push` on the server; the publishing script intentionally pushes only the eight .NET application images.

## Check deployment status

```bash
docker compose --env-file .env.Production -f docker-compose.yaml ps
docker compose --env-file .env.Production -f docker-compose.yaml logs --tail=100
```

When publishing an update, rerun the build-and-push script, copy any updated Compose configuration and environment file securely, then run `pull` and `up -d` again on the server.
