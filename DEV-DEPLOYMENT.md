# Dev server deployment (Docker Hub + Watchtower)

## How it works

| Branch | Who | What happens |
|---|---|---|
| `master` | everyday development | nothing is built or deployed |
| `deploy` | merge `master` into it when you want to deploy | CD builds 9 images → Docker Hub `sortedev/sorte:<service>-dev` → Watchtower updates the dev server |

1. **CI** (`api-ci.yml`) builds the whole solution for every pull request. No images, no secrets.
2. **CD** (`deploy-images.yml`) runs on every push to `deploy`. It builds the Builders and DesignerStudio UIs from their client repos' `master` into the services' `wwwroot`, builds all 9 service images with `Dockerfile.project`, and pushes them to the private repo `sortedev/sorte`, one tag per service (`portal-builder-dev`, `portal-gateway-dev`, …).
3. **Watchtower** on the dev server checks those tags every 15 minutes (`WATCHTOWER_SCHEDULE`) and recreates any service whose image changed. It sends a Gotify notification when it does.

### Deploying

```powershell
git switch deploy
git merge master
git push            # CD runs; the server updates within ~15 minutes of CD finishing
```

To redeploy with no code change (e.g. to pick up new UI commits in the client repos), change the marker file. It isn't on CD's ignore list, so the push always builds:
```powershell
Get-Date -Format o | Set-Content .github/redeploy
git add .github/redeploy; git commit -m "redeploy"; git push
```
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

## Dev server setup (Ubuntu 24.04 VPS with a public IP)

Replace `dev.example.com` with the real subdomain and `<server-ip>` with the server's address.
The end state: only SSH (key login), HTTP and HTTPS are reachable from the internet. Caddy terminates HTTPS on the subdomain. It sends API calls to the gateway, which requires a login token for everything except `/auth`, and serves the Builder UI from the Builders service. Every container port is closed to the outside.

### 1. Your machine: SSH key

```powershell
ssh-keygen -t ed25519 -C "burak@sorte-dev"          # press Enter for the default path; set a passphrase
type $env:USERPROFILE\.ssh\id_ed25519.pub | ssh root@<server-ip> "mkdir -p ~/.ssh && cat >> ~/.ssh/authorized_keys"
```

### 2. Server: updates and an admin user (as root)

```bash
apt update && apt full-upgrade -y
apt install -y unattended-upgrades && dpkg-reconfigure -f noninteractive unattended-upgrades   # automatic security updates

adduser deploy                                       # sudo password; SSH will never accept it
usermod -aG sudo deploy
install -d -m 700 -o deploy -g deploy /home/deploy/.ssh
install -m 600 -o deploy -g deploy /root/.ssh/authorized_keys /home/deploy/.ssh/authorized_keys
```

Teammates' public keys go into `/home/deploy/.ssh/authorized_keys`, one per line.

**Before step 3**, check from your machine that the key works for `deploy` with password login ruled out. Otherwise SSH quietly falls back to the password you just set, and a broken key goes unnoticed:
```powershell
ssh -t -o PasswordAuthentication=no -o PreferredAuthentications=publickey deploy@<server-ip> "sudo -v && echo KEY-OK"
```
Don't continue until it prints `KEY-OK`. It asks once for deploy's sudo password, which is fine.

### 3. Server: SSH keys only, no root login

```bash
cat > /etc/ssh/sshd_config.d/00-hardening.conf <<'EOF'
PermitRootLogin no
PasswordAuthentication no
KbdInteractiveAuthentication no
PubkeyAuthentication yes
AllowUsers deploy
MaxAuthTries 3
EOF
sshd -t && systemctl restart ssh
sshd -T | grep -Ei '^(permitrootlogin|passwordauthentication|kbdinteractiveauthentication|allowusers)'
```

The file is named `00-…` on purpose. sshd uses the **first** value it reads, and Ubuntu's `50-cloud-init.conf` can switch password login back on.
**Keep your root session open** and check in a second terminal that `ssh deploy@<server-ip>` works and `ssh root@<server-ip>` is refused. If you get locked out, use the VNC console in the Contabo panel. Run everything below as `deploy` with `sudo`.

### 4. Server: firewall

```bash
sudo ufw allow OpenSSH
sudo ufw allow 80,443/tcp
sudo ufw enable
```

Ports that Docker publishes bypass `ufw`, so a separate rule closes them to the outside. Caddy on the server itself still reaches them through `localhost`.

```bash
sudo tee /usr/local/sbin/docker-user-firewall.sh >/dev/null <<'EOF'
#!/bin/sh
# Block outside access to Docker-published ports. Local access (Caddy, SSH tunnels) is unaffected.
EXT=$(ip route show default | awk '{for (i = 1; i < NF; i++) if ($i == "dev") { print $(i + 1); exit }}')
if [ -z "$EXT" ]; then
  echo "docker-user-firewall: no default route found, rules NOT applied" >&2
  exit 1
fi
for ipt in iptables ip6tables; do
  $ipt -L DOCKER-USER >/dev/null 2>&1 || continue
  $ipt -F DOCKER-USER
  $ipt -A DOCKER-USER -i "$EXT" -m conntrack --ctstate ESTABLISHED,RELATED -j RETURN
  $ipt -A DOCKER-USER -i "$EXT" -j DROP
  $ipt -A DOCKER-USER -j RETURN
done
echo "docker-user-firewall: outside access to container ports blocked on $EXT"
EOF
sudo chmod 755 /usr/local/sbin/docker-user-firewall.sh

sudo tee /etc/systemd/system/docker-user-firewall.service >/dev/null <<'EOF'
[Unit]
Description=Block outside access to Docker-published ports
After=docker.service
Requires=docker.service
PartOf=docker.service

[Service]
Type=oneshot
ExecStart=/usr/local/sbin/docker-user-firewall.sh
RemainAfterExit=yes

[Install]
WantedBy=docker.service
EOF
```

It's enabled in step 5, after Docker is configured. It runs again whenever Docker restarts.

### 5. Server: Docker

```bash
sudo apt install -y docker-compose-v2                # Ubuntu's docker.io package doesn't include "docker compose"
sudo usermod -aG docker deploy                       # log out and back in afterwards

# Rotate container logs, otherwise they grow until the disk is full
echo '{ "log-driver": "json-file", "log-opts": { "max-size": "20m", "max-file": "3" } }' | sudo tee /etc/docker/daemon.json
sudo systemctl restart docker
sudo systemctl daemon-reload && sudo systemctl enable --now docker-user-firewall
systemctl status docker-user-firewall --no-pager      # "blocked on eth0" in the log
sudo iptables -L DOCKER-USER -n -v                   # RETURN (established), DROP (eth0), RETURN
```

If `/etc/docker/daemon.json` already exists, merge the log settings into it instead of overwriting it.

### 6. Server: Caddy (HTTPS on the subdomain)

```bash
sudo apt install -y caddy
sudo tee /etc/caddy/Caddyfile >/dev/null <<'EOF'
dev.example.com {
	tls internal # temporary: Caddy's own certificate. Remove once public DNS exists.
	encode zstd gzip

	# Same split as Clients/AntsoftBuilder/proxy.conf.js. The gateway only accepts
	# authenticated API calls, so the Builder UI itself comes from the Builders service.
	@gateway path /auth /auth/* /portal/* /payment/* /blob/* /designer-studio/* /designer-studio-app /designer-studio-app/* /realtime /realtime/*
	handle @gateway {
		reverse_proxy localhost:11000
	}

	# /builder is both an API prefix and an Angular route prefix:
	# browser page loads go to the UI, everything else to the gateway.
	@builderApi {
		path /builder /builder/*
		not {
			method GET
			header Accept *text/html*
		}
	}
	handle @builderApi {
		reverse_proxy localhost:11000
	}

	handle {
		reverse_proxy localhost:11002
	}
}
EOF
sudo caddy validate --config /etc/caddy/Caddyfile --adapter caddyfile && sudo systemctl reload caddy
```

Until DNS exists, add the server to your hosts file. Edit `C:\Windows\System32\drivers\etc\hosts` as administrator:
```
<server-ip>   dev.example.com
```
With `tls internal` the browser shows a certificate warning. Accept it for now.

### 7. Server: the stack

From your machine, copy the files (step 1's key is now on `deploy`):
```powershell
ssh -t deploy@<server-ip> "sudo install -d -o deploy -g deploy /opt/sorte"
scp ANTSoftFederation.AppHost\aspire-output\docker-compose.yaml  deploy@<server-ip>:/opt/sorte/
scp ANTSoftFederation.AppHost\aspire-output\.env.dev.example     deploy@<server-ip>:/opt/sorte/.env.dev
```

On the server, generate the secrets there, so they never pass through chat or email:
```bash
cd /opt/sorte && chmod 600 .env.dev
openssl rand -base64 24   # exactly 32 characters = AES-256: BUILDER_ENCRYPTION_KEY and PORTAL_ENCRYPTION_KEY (one each)
openssl rand -hex 16      # passwords: POSTGRES, RABBITMQ, CACHE, GOTIFY_ADMIN
openssl rand -base64 48   # JWT_SIGNING_KEY
nano .env.dev             # DOCKERHUB_READ_TOKEN = the read-only Docker Hub token; leave GOTIFY_APP_TOKEN empty
docker compose --env-file .env.dev config > /dev/null    # warns about any variable that isn't set
```
Keep the encryption keys stable from now on, because stored data gets encrypted with them.

Start it:
```bash
docker login -u sortedev                             # the read-only token
docker compose --env-file .env.dev pull
docker compose --env-file .env.dev up -d
docker compose ls                                    # project "sorte"
docker compose --env-file .env.dev ps
```
The first start downloads the Ollama models, which takes a while. The app is at **https://dev.example.com**.

### 8. Server: Gotify token for Watchtower

Gotify is only reachable inside the stack's network, so create the app token through its API:
```bash
GP=$(grep '^GOTIFY_ADMIN_PASSWORD=' .env.dev | cut -d= -f2-)
docker run --rm --network sorte_aspire curlimages/curl -s -u "sorte:$GP" \
  -H 'Content-Type: application/json' -d '{"name":"watchtower"}' http://gotify/application
```
Put the returned `token` into `GOTIFY_APP_TOKEN`, then run `docker compose --env-file .env.dev up -d watchtower`.

### 9. Check from outside

From your machine, these should time out, because only 22/80/443 are open:
```powershell
Test-NetConnection <server-ip> -Port 11000
Test-NetConnection <server-ip> -Port 11002
```
And this should load the app: `https://dev.example.com`.

To reach an internal port, such as Builders' Scalar docs, use an SSH tunnel: `ssh -L 11002:localhost:11002 deploy@<server-ip>`, then open `http://localhost:11002/scalar`.
The dashboard's host port: `docker compose --env-file .env.dev port env-dashboard 18888`.

### When the DNS record exists

1. Remove the hosts-file line on your PC, then check public DNS:
   ```powershell
   nslookup dev.example.com 1.1.1.1                 # must answer <server-ip>
   nslookup -type=AAAA dev.example.com 1.1.1.1      # no address, or the server's own IPv6
   nslookup -type=CAA example.com 1.1.1.1           # if CAA records exist, one must allow letsencrypt.org
   ```
2. On the server, switch to a real certificate and add a contact email for renewal warnings:
   ```bash
   sudo sed -i '/tls internal/d' /etc/caddy/Caddyfile
   sudo sed -i '1i {\n\temail you@example.com\n}\n' /etc/caddy/Caddyfile
   sudo caddy validate --config /etc/caddy/Caddyfile --adapter caddyfile && sudo systemctl reload caddy
   sudo journalctl -u caddy -f                      # wait for "certificate obtained successfully"
   ```
   Ports 80 and 443 must stay open. Renewal is automatic. If it fails, fix the cause shown in the log and reload once; don't reload in a loop (Let's Encrypt rate-limits failed attempts).

## Verify Watchtower

Merge a small change into `deploy` and push. When CD finishes, within 15 minutes:
```bash
docker compose --env-file .env.dev logs --tail=50 watchtower
```
Only the 9 labelled .NET services are updated. Postgres, Redis, RabbitMQ, Ollama, Gotify and Watchtower itself are never touched.

## When the AppHost changes

Watchtower only swaps images. For a new service, environment variable, port or volume: repeat step 2, copy the new `docker-compose.yaml` (and any new `.env` keys) to the server, and run `docker compose --env-file .env.dev up -d`.
