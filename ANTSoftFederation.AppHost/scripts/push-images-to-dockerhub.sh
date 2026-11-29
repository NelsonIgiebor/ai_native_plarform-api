#!/usr/bin/env bash
set -Eeuo pipefail

# Run from Git Bash, WSL, or another Bash environment with Docker CLI access.
APPHOST_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
ENVIRONMENT="${1:-Production}"
ENV_FILE="${APPHOST_DIR}/aspire-output/.env.${ENVIRONMENT}"
IMAGE_TAG="${2:-latest}"

if [[ ! "$IMAGE_TAG" =~ ^[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}$ ]]; then
  echo "Error: Invalid Docker image tag: $IMAGE_TAG" >&2
  echo "Usage: $0 [environment-name] [image-tag]" >&2
  exit 1
fi

if ! command -v docker >/dev/null 2>&1; then
  echo "Error: Docker CLI was not found. Install Docker Desktop and enable integration for this WSL distro." >&2
  exit 1
fi
if docker info >/dev/null; then
  :
else
  docker_status=$?
  echo "Error: Docker is not reachable from this shell (exit ${docker_status}). Enable Docker Desktop WSL integration for this distro, then verify 'docker info' here." >&2
  exit 1
fi
if [[ ! -f "$ENV_FILE" ]]; then
  echo "Error: Environment file not found: $ENV_FILE" >&2
  echo "Usage: $0 [environment-name] [image-tag] (defaults: Production, latest)" >&2
  exit 1
fi

# Each entry maps an AppHost service to its project, assembly, and Hub destination variable.
images=(
  "SORTE_BLOB_BUILDER_IMAGE|ANTSoftFederation.BlobApi/SorteFederation.BlobApi.csproj|SorteFederation.BlobApi.dll"
  "SORTE_DESIGNER_STUDIO_SERVICE_IMAGE|ANTSoftFederation.DesignerStudio/SorteFederation.DesignerStudio.csproj|SorteFederation.DesignerStudio.dll"
  "SORTE_GATEWAY_IMAGE|ANTSoftFederation.LoadBalancing/SorteFederation.LoadBalancing.csproj|SorteFederation.LoadBalancing.dll"
  "SORTE_PAYMENT_SERVICE_IMAGE|ANTSoftFederation.PaymentGateway/SorteFederation.PaymentGateway.csproj|SorteFederation.PaymentGateway.dll"
  "SORTE_PORTAL_BUILDER_IMAGE|ANTSoftFederation.Builders/SorteFederation.Builders.csproj|SorteFederation.Builders.dll"
  "SORTE_PORTAL_SERVICE_IMAGE|ANTSoftFederation.Portal/SorteFederation.Portal.csproj|SorteFederation.Portal.dll"
  "SORTE_REALTIME_SERVICE_IMAGE|ANTSoftFederation.Realtime/SorteFederation.Realtime.csproj|SorteFederation.Realtime.dll"
  "SORTE_WEB_SITE_IMAGE|ANTSoftFederation.WebSite/SorteFederation.WebSite.csproj|SorteFederation.WebSite.dll"
)

REPO_ROOT="$(cd -- "$APPHOST_DIR/.." && pwd)"
DOCKERFILE="${REPO_ROOT}/Dockerfile.project"
declare -a destinations=()
missing=0

if [[ ! -f "$DOCKERFILE" ]]; then
  echo "Error: Shared service Dockerfile not found: $DOCKERFILE" >&2
  exit 1
fi

for entry in "${images[@]}"; do
  IFS='|' read -r env_key project_path assembly <<< "$entry"
  destination="$(awk -F= -v key="$env_key" '$1 == key { sub(/^[^=]*=/, ""); sub(/\r$/, ""); sub(/[[:space:]]+$/, ""); print; exit }' "$ENV_FILE")"

  if [[ -z "$destination" ]]; then
	echo "Error: $env_key is missing or empty in $ENV_FILE" >&2
	missing=1
	continue
  fi
  if [[ "$destination" != gurelsoycaner/*:* && "$destination" != gurelsoycaner/* ]]; then
	echo "Error: Expected $env_key to target a repository under gurelsoycaner, got: $destination" >&2
	missing=1
	continue
  fi
  if [[ ! -f "${REPO_ROOT}/${project_path}" ]]; then
	echo "Error: Project not found: ${REPO_ROOT}/${project_path}" >&2
	missing=1
	continue
  fi

  # AppHost's generated image variables normally contain an untagged Docker Hub
  # repository. Apply one explicit tag to every image so Compose can use the same
  # IMAGE_TAG. Strip any tag already present in the generated value.
  destination="${destination%%:*}:${IMAGE_TAG}"
  destinations+=("$destination")
done

if (( missing != 0 )); then
  echo "No images were built or pushed. Fix the errors above and retry." >&2
  exit 1
fi

if ! docker login --username gurelsoycaner; then
  echo "Docker Hub login failed. Retry with: docker login --username gurelsoycaner" >&2
  exit 1
fi

for entry in "${images[@]}"; do
  IFS='|' read -r env_key project_path assembly <<< "$entry"
  destination="$(awk -F= -v key="$env_key" '$1 == key { sub(/^[^=]*=/, ""); sub(/\r$/, ""); sub(/[[:space:]]+$/, ""); print; exit }' "$ENV_FILE")"
  destination="${destination%%:*}:${IMAGE_TAG}"
  echo "Building ${project_path} as ${destination}"
  docker build --file "$DOCKERFILE" \
	--build-arg "PROJECT_PATH=${project_path}" \
	--build-arg "APP_ASSEMBLY=${assembly}" \
	--tag "$destination" \
	"$REPO_ROOT"
done

for destination in "${destinations[@]}"; do
  echo "Pushing $destination"
  docker push "$destination"
done

echo "All eight AppHost service images were built and pushed with tag ${IMAGE_TAG}."
