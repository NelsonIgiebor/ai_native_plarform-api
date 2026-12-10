---
title: Deployment Models — SaaS, On-Premise and Hybrid (architecture note)
status: draft
owner: TBD
last_verified: 2026-12-10
code_snapshot:
  api: master 9c9a34e (2026-12-09)
sources:
  - requirements: ../requirements/mvp-scope.md (MVP-02, MVP-03, MVP-07 criterion 3)
  - adr: ../adr/ADR-002-standard-operations-server-side.md (Q-T7, Q-T8)
  - inventory: ../_work/inventory/platform-core.md (CI/CD and deployment, SaaS management)
requirements: [MVP-02, MVP-07, MVP-01, PV-03, PV-05, PV-12]
---

# Deployment Models — SaaS, On-Premise and Hybrid

**Where we stand:** the platform runs as Docker images on one Linux host: 8 .NET services plus PostgreSQL (pgvector), Redis, RabbitMQ and Ollama. Images are pulled from a private registry. Four deployment descriptors disagree with each other (KI-41). The images contain committed secrets, and every installation would share the same keys (KI-01, KI-05). There is no install bundle, no explicit upgrade step, no offline template import and no self-hosted licensing.

**Proposal:**
- **One codebase and one image set** for every customer, with a **deployment profile** (SaaS or on-prem) that changes configuration only, never code paths that fork.
- An on-prem install is the same multi-tenant platform with **one tenant**, shipped as a **versioned release bundle**:
  - pinned images
  - one compose file
  - an install script that generates the installation's own secrets
  - an explicit migration step
  - optional offline archives for images and AI models
- **SaaS customers whose Logo runs in their own building** get a small **outbound-connecting integration agent** (answers ADR-002 Q-T7; ADR-007 candidate).
- **Blocker for any on-prem delivery:** secrets must come out of the images first.

Paths: `A/` = `Api/`, `B/` = `Api/UppaFederation.Builders/`.

## Requirements covered

| Source | Requirement (short) | Acceptance it must pass |
|---|---|---|
| MVP-02 items 1, 3 | Web app, MVP services and databases packaged for a customer server; database, service addresses and secure connections set at install | Installed on a customer-like test server; data stays in the customer's database |
| MVP-02 item 2 | Prerequisites documented | OS, network, storage, sizing listed |
| MVP-02 item 4, criterion 5 | Runs without the central SaaS | With SaaS access closed, local sign-in and basic purchasing work |
| MVP-02 item 5, criterion 6 | Install and upgrade steps written | One install and one upgrade done in a test environment by following the steps |
| MVP-07 criterion 3 | On-prem users see only authorized records | Same authorization as SaaS (one codebase) |
| PV-05 | Central updates keep customer customizations | An upgrade keeps tenant definitions, data and app versions |
| ADR-002 Q-T7 | SaaS reaches a customer-hosted MaliAdaptör | No inbound port opened at the customer (proposed) |

## Deployment models

| | **SaaS** | **On-prem** | **Hybrid** (SaaS + customer-side agent) |
|---|---|---|---|
| Who runs it | Vendor | Customer IT, with vendor support | Vendor (platform) + customer (agent) |
| Tenants | Many | One (same code) | Many |
| Data location | Vendor's PostgreSQL | Customer's PostgreSQL | Vendor's PostgreSQL; ERP data stays in the ERP |
| Logo / MaliAdaptör | Must be reachable from SaaS (Q-T7) | Same network; private addresses allowed | Agent at the customer calls MaliAdaptör locally |
| AI | Cloud or platform-managed models allowed by tenant policy | Local Ollama by default; cloud only if the customer allows | As SaaS |
| Templates | Catalog sync from DesignerStudio | Signed package import | As SaaS |
| Updates | Continuous | Versioned releases, run by the customer or the vendor | As SaaS; the agent updates itself |
| Licensing | Subscription plans (Portal) | Offline license file (later) | Subscription |

## Current state

### Services and infrastructure
- **.NET services** (8, from `A/UppaFederation.AppHost/api-services.json`): gateway, portal-service, portal-builder (Builders, with the Builder UI built into `wwwroot`), blob-builder, designer-studio-service, payment-service, realtime-service and integrations-service.
- **Build**: one generic image definition (`A/Dockerfile.project`). The deploy workflow builds 9 images, including the retired web-site, and pushes them to a private Docker Hub repository (`A/.github/workflows/deploy-images.yml`).
- **Infrastructure** (`A/UppaFederation.AppHost/Bootstraping/ApplicationServiceRegistrations.cs`):
  - PostgreSQL `pgvector/pgvector:pg18`, with databases Portal, Builder and Blob on **one server**
  - Redis, RabbitMQ 4.4
  - Ollama 0.34.4, with `qwen3:8b` and `qwen3-embedding:0.6b` downloaded when the container first starts
- **Other AppHost containers**:
  - Publish mode only: Gotify and Watchtower (auto-update)
  - Seq, a dev-mode Vault with a fixed root token and nginx-proxy-manager, which have no `ExcludeFromManifest` and so are part of the publish manifest (KI-79)
  - MariaDB + Redmine, published with the stack on purpose
- **Generated compose** (`aspire-output/docker-compose.yaml`) uses `latest` tags for Gotify and Watchtower and a *nightly* Aspire dashboard image.

### Deployment descriptors (KI-41)
| Descriptor | Status |
|---|---|
| AppHost + generated `aspire-output/docker-compose.yaml` (dev server, `A/DEV-DEPLOYMENT.md`) | Current, but stale: still has `web-site` |
| `A/compose.yaml` + `A/DEPLOYMENT.md` | Legacy: 3 Postgres containers, old issuer and database names, no integrations-service |
| `A/UppaFederation.AppHost/sorte_stack.yaml` (Portainer) | Legacy: one Postgres per service, old images |
| `A/.github/workflows/deploy-images.yml` | Builds the images for the dev server |

### Secrets and keys
- Plaintext database, RabbitMQ, JWT, encryption and third-party credentials are committed in tracked `appsettings.json` files and so end up **inside the images**. The workflow says images must stay private for that reason (KI-01).
- Commit `61059e9` (2026-12-10) removed the `appsettings*.json` ignore rules from `Api/.gitignore`; 19 such files are tracked. `AppHost/.env.example` and the Builder client's `sort-rest.rest` also hold credential-like values (KI-01).
- All token kinds are signed with **one HMAC key** (KI-05). The seeded `sysadmin` has a hard-coded default password (KI-03).
- Consequence: an image handed to a customer would carry the vendor's keys. An installation using defaults could sign tokens that another installation accepts.

### Database migrations
- Every service applies its EF migrations **at startup**:
  - Portal: `A/UppaFederation.Portal/Program.cs:186`
  - Builders, both contexts: `B/Program.cs:213,223`
  - BlobApi: `A/UppaFederation.BlobApi/Program.cs:95`
  - DesignerStudio: `A/UppaFederation.DesignerStudio/Program.cs:184`
- There is no separate migration step, no version check and no downgrade path.
- Portal seeds one default company (= tenant) and the `sysadmin` user at startup (`A/UppaFederation.Portal/DataDbContext/MasterSeed.cs`).

### Templates
DesignerStudio publishes a template release event over RabbitMQ. The event carries the full manifest, and Builders imports it into its immutable release store (`B/Services/DesignerStudioCatalogSyncService.cs`). There is no file-based import for a closed network.

### Licensing
- Portal has `CompanyApplicationLicence` CRUD for SystemAdmin.
- A machine-UUID `LicenseValidator` exists but has no callers.
- `A/DEPLOYMENT.md` states that there is no self-hosted license activation.

### Network and outbound calls
- **Published apps** are served on host names `<slug>.<base domain>`. The base domain is `Builder:Hosting:BaseDomain`, default `uppaplatform.com` (`B/Program.cs:108-118`). This needs wildcard DNS and a TLS certificate.
- **Outbound internet** used by running code:
  - TCMB exchange rates (Portal background service, `A/UppaFederation.Portal/ApplicationServiceExtensions.cs:170`)
  - Figma import (DesignerStudio)
  - SMTP
  - optional cloud AI endpoints
  - payment providers (PaymentGateway, which is not reachable through the gateway)
- **Private networks**: the IntegrationsApi outbound guard that blocks private networks in SaaS and allows them on-prem exists only on branch `feature/logo-b2b-v2` (`Drivers/OutboundUrlGuard.cs:17-22`). Builders' own connector and AI HTTP clients refuse private addresses **unconditionally** on master (`B/Bootstraping/ApplicationServiceExtensions.cs:85-101`, `B/Services/PublicOutboundSockets.cs`), so on-prem LAN targets need the same switch in Builders.
- **Health endpoints** are mapped only in Development (`A/UppaFederation.ServiceDefaults/Extensions.cs:110-116`), so production containers have none.

## Target design

```mermaid
flowchart LR
  subgraph Customer network — on-prem
    RP["Reverse proxy (TLS)<br/>customer certificate"] --> GW[gateway]
    GW --> SVC["portal · builders · blob ·<br/>integrations · realtime"]
    SVC --> PG[("PostgreSQL 18 + pgvector<br/>bundled or customer-managed")]
    SVC --> R[(Redis)]
    SVC --> MQ[(RabbitMQ)]
    SVC --> OL["Ollama<br/>models from the bundle"]
    SVC --> MA["MaliAdaptör → Logo"]
    MIG["migrator (runs first)"] --> PG
  end
  subgraph Vendor — SaaS
    SAAS["SaaS platform<br/>(many tenants)"]
    AG_IN["IntegrationsApi<br/>agent channel"]
  end
  subgraph Customer network — hybrid
    AG["Integration agent<br/>(outbound HTTPS only)"] --> MA2["MaliAdaptör → Logo"]
  end
  AG -- connects out --> AG_IN
  BUNDLE["Release bundle<br/>images · compose · install script ·<br/>models · templates · notes"] -. install / upgrade .-> RP
```

### 1. One codebase, deployment profiles
A profile is configuration only:

| Setting | SaaS | On-prem |
|---|---|---|
| Tenancy | Multi-tenant, onboarding through Portal | One tenant and its admin created by the install script; subscription and payment features hidden |
| Private networks allowed (IntegrationsApi guard; Builders HTTP clients) | false | true |
| AI providers | per tenant policy | local only unless enabled |
| Template source | catalog sync | signed package import (§6) |
| Internet-dependent features (TCMB rates, Figma) | on | off by default, each switchable |
| Auto-update (Watchtower) | dev server only | never |
| Licensing | plans | license file (§8, later) |

No `if (onPrem)` branches in business code: features read their own settings.

### 2. Release bundle
- **One descriptor**, generated from the AppHost (Aspire compose publish), replaces the other three (KI-41). Images are pinned by version and digest, with no `latest` or nightly tags.
- **Contents**:
  - `compose.yaml`
  - `.env.template`
  - `install.sh` / `upgrade.sh`
  - prerequisites and sizing
  - release notes with the schema version
  - optional offline archives: images (`docker save`), Ollama models, template packages
- **Delivery**:
  - Online: a registry the customer can read with a per-customer token.
  - Offline: the archives.
- **Orchestration**: single host with Docker Compose for the MVP. Kubernetes or Helm only when a customer needs it (Q-OP-5).

### 3. Secrets and keys (blocker)
- **Remove every secret from `appsettings*.json` and from the images** (KI-01). Configuration comes from environment variables or files mounted at run time.
- The install script **generates per-installation secrets**:
  - JWT signing keys, **one per token kind** (KI-05)
  - column-encryption keys
  - database, RabbitMQ and Redis passwords
- The install script creates the admin with a password set at install time, and the first sign-in must change it (KI-03).
- Encryption keys are backed up with the database backup instructions. Losing them makes encrypted columns unreadable.
- Keep the `appsettings*.json` ignore rules in `.gitignore`.

### 4. Data
- **Database**: PostgreSQL 18 with pgvector, either bundled as a container or customer-managed. The platform depends on `jsonb` and pgvector, so **SQL Server is not supported** (Q-OP-2).
- **Data volumes**: blob files, scheduled reports and the `/app/Contents` folders are mounted volumes and must be part of the backup.
- **Backup**: documented `pg_dump` of the three databases plus those volumes and the key files. Restore is tested once per release (part of G-OP-13).

### 5. Upgrades
- A **migrator** container runs every service's migrations before the services start. It checks the bundle's schema version against the database's and refuses a downgrade. Startup migration stays only as a development convenience.
- **Upgrade order**: backup → migrator → services → smoke check (health endpoints in all environments, not only Development).
- **Customer customizations survive (PV-05)** because they live in the database:
  - tenant vocabulary and definitions
  - app versions pinned to template releases
  - integration settings

  Release notes list any manual steps.

### 6. Templates in a closed network
Builders gets a **signed template package import**. It uses the same payload as the RabbitMQ release event, verified with the vendor's public key. DesignerStudio is not needed on-prem unless the customer designs their own templates (Q-OP-3).

### 7. AI on-prem
- Local Ollama with models shipped in the bundle, so nothing is downloaded at first start.
- `qwen3:8b` runs on CPU but slowly. A GPU with at least 8 GB memory is recommended for interactive use (estimate, to be measured; G-OP-08).
- The intent-only assistant (Semantic Layer design) suits small local models because the model only classifies.
- Cloud AI is used only if the customer turns it on.

### 8. Licensing (later)
- An **offline license file** lists customer, apps, user limits and expiry, signed by the vendor and verified with an embedded public key.
- It maps onto the same plan limits Builders enforces today (`B/Services/TenantSubscriptionQuota.cs`).
- It replaces the unused `LicenseValidator`. Not needed for the pilot (Q-OP-4).

### 9. Network
- **One HTTPS entry**: the customer's reverse proxy or the bundled one in front of the gateway, using the customer's certificate.
- **Published apps** need wildcard DNS for `*.<base domain>` and a wildcard certificate, or a path-based alternative (G-OP-11).
- **ERP**: MaliAdaptör is reached over the LAN.
- **No outbound internet** is required for the MVP-02 criteria. SMTP goes to the customer's relay.
- **Optional, opt-in**: a support channel to the vendor (update check, telemetry).

### 10. Hybrid: integration agent for SaaS customers (ADR-007 candidate)
Most Logo installations run inside the customer's network, so a SaaS tenant needs a way to reach MaliAdaptör (Q-T7). Proposed: a small **integration agent** at the customer.
- **Connects out** to IntegrationsApi over HTTPS (WebSocket or long polling), authenticated with a per-agent credential. No inbound port is opened.
- **Calls MaliAdaptör locally**, executing only standard operations that IntegrationsApi sends (ADR-002) and returning the results.
- **Keeps ERP credentials locally**: they never leave the customer.
- **Updates itself** from the vendor and reports health.

Alternatives: a public HTTPS endpoint for MaliAdaptör (exposes the ERP to the internet), or a site-to-site VPN (an operations burden per customer). The same agent also serves on-prem customers with Logo in another site.

## Prerequisites (draft, to be measured)

| Item | Without local AI | With local AI |
|---|---|---|
| OS | Linux x64, Docker Engine + Compose plugin | same |
| CPU / RAM | 8 vCPU / 16 GB (estimate) | + 8 vCPU / 16 GB, or a GPU with ≥ 8 GB memory (estimate) |
| Disk | 100 GB SSD + data growth (estimate) | + ~10 GB for models |
| Network | HTTPS 443 inbound from users; LAN to MaliAdaptör; SMTP relay | same |
| DNS / TLS | Host name + certificate; wildcard for published apps | same |

## Gap

| Gap | Requirement | Today | What is missing | Size | Epic |
|---|---|---|---|---|---|
| G-OP-01 | MVP-02, MVP-17 | broken | Secrets out of `appsettings` and images; runtime configuration only (KI-01) — **blocker** | M | A0 / O1 |
| G-OP-02 | MVP-02, MVP-01 | broken | Per-install key generation, one key per token kind (KI-05), admin password set at install and changed at first sign-in (KI-03) | S–M | A0 / O1 |
| G-OP-03 | MVP-02 item 1 | partial | One generated descriptor, pinned images; retire `compose.yaml`, `sorte_stack.yaml`, `web-site` (KI-41); keep dev containers out of the publish manifest (KI-79); Designer Studio gateway URL set at deploy time (KI-78) | S–M | O1 |
| G-OP-04 | MVP-02 items 1–3, 5 | missing | Release bundle, install script, `.env.template`, prerequisites, offline archives | M | O1 |
| G-OP-05 | MVP-02 item 5, PV-05 | partial | Migrator step, schema version check, upgrade and backup/restore guide | M | O1 |
| G-OP-06 | MVP-02 criterion 5 | partial | Closed-network operation: TCMB, Figma and cloud AI switchable; SMTP relay; health endpoints outside Development; private-network switch for Builders' HTTP clients | S | O1 |
| G-OP-07 | MVP-02, PV-05 | missing | Signed template package import | S–M | O1 |
| G-OP-08 | MVP-02, MVP-16 | partial | Models in the bundle; measured sizing for CPU and GPU | S | O1 |
| G-OP-09 | MVP-02 | partial | Single-tenant profile: tenant and admin at install; SaaS-only features hidden | S | O1 |
| G-OP-10 | — | missing | Offline license file | M | Later |
| G-OP-11 | MVP-02 | partial | Published apps without wildcard DNS (path-based), or a documented wildcard setup | S | O1 |
| G-OP-12 | ADR-002 Q-T7 | missing | Integration agent (outbound channel, local execution, self-update) | M–L | E4 / ADR-007 candidate |
| G-OP-13 | MVP-02 criterion 6 | missing | Automated install + upgrade + restore test on a clean VM in CI | S–M | O1 |

## Phased plan

| Phase | When | Content | Why then |
|---|---|---|---|
| OP-0 | Now – end of December | G-OP-01, 02, 03 | Security fixes needed by SaaS too; unblock everything else |
| OP-1 | January (on-prem pilot only) | G-OP-04, 05, 06, 07, 08, 09, 11 | Needed only if Q-OP-1 picks an on-prem pilot |
| OP-2 | Last weeks of January | G-OP-13; install and upgrade on a customer-like server (MVP-02 acceptance) | Launch and pilot end of January / early February 2027 |
| Hybrid | Depends on Q-OP-1 | G-OP-12 | On the critical path if the pilot customer is SaaS with Logo in-house |
| Later | After pilot | G-OP-10; Kubernetes / HA; customer directory sign-in | — |

## Open questions for product

- **Q-OP-1:** Is the pilot customer (end of January / early February 2027) SaaS or on-prem? If SaaS with Logo in their own network, the integration agent (G-OP-12) moves onto the critical path.
- **Q-OP-2:** Will on-prem customers accept PostgreSQL? SQL Server would be a large port (`jsonb`, pgvector).
- **Q-OP-3:** Do on-prem customers design their own templates (DesignerStudio on-prem), or only use vendor templates in Builder?
- **Q-OP-4:** Licensing on-prem for the pilot: contract only, or a license file?
- **Q-OP-6:** Is sign-in with the customer's directory (Active Directory / LDAP) needed for the pilot?
- **Q-OP-7:** Who runs on-prem upgrades — customer IT or the vendor remotely — and how often?

## Open questions for the team

- **Q-OP-10:** Backup, restore targets and custody of the encryption keys: who owns them? Proposed: a written procedure and one restore test before the pilot; keys never stored with the backups.
- **Q-OP-11:** Do PaymentGateway, WebSite and Realtime go into the pilot package? Proposed: drop PaymentGateway and WebSite; Realtime delivers nothing today (KI-32), so notifications are read from the database.

## Open technical questions

- **Q-OP-5:** Single host for the MVP (proposed). When do we need HA or Kubernetes?
- **Q-OP-8:** Measured sizing for local AI on CPU vs GPU with the intent-only assistant.
- **Q-OP-9:** Registry for customer images (private Docker Hub, GHCR or our own), per-customer read tokens, and signing (cosign).
