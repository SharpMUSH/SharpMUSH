# Deploying SharpMUSH (hobby scale, single host)

This stack runs the whole game on one small VM (~€4–6/mo on a budget VPS such as
Hetzner CX22/CAX11, or $0 on Oracle Cloud Always Free ARM). It uses **LMDB embedded**
through Lightning.NET (one directory on disk — no separate database server), **NATS**
for messaging, and a **restic** sidecar for nightly encrypted backups.

Everything runs under Docker Compose. **Kubernetes is not needed** at this scale.

## What's here

Two entry points, pick one based on how you terminate web TLS. Native-client TLS is a
separate, optional overlay for either stack:

| File | Purpose |
|------|---------|
| `docker-compose.prod.yml` | The stack: nats, socketserver, sharpmush-server, backup, and **Caddy** for TLS. Use this if the box faces the internet directly. |
| `docker-compose.traefik.yml` | Optional: **Traefik** in place of Caddy, after `docker-compose.prod.yml`. See [Traefik instead of Caddy](#traefik-instead-of-caddy). |
| `docker-compose.cloudflare.yml` | Same stack but fronted by a **Cloudflare Tunnel** instead of Caddy (no open web ports). Native clients still connect directly. See the Cloudflare section below. |
| `docker-compose.update-agent.yml` | Only for stacks whose `COMPOSE_FILE` already names it. The update agent is part of both stacks above. |
| `update-agent/` | The source of the update agent, which installs the updates an administrator asks for in the portal. Published as `sharpmush/sharpmush-update-agent`. See [Updating from the portal](#updating-from-the-portal). |
| `docker-compose.telnet-tls.yml` | Opt-in native-client TLS on 4203 with an operator-supplied certificate. See [Native-client TLS](native-client-tls.md). |
| `Caddyfile` | Automatic-HTTPS reverse proxy config used by `docker-compose.prod.yml` |
| `Caddyfile.cloudflare` | The one it uses when Cloudflare's proxy stands in front. See [Behind Cloudflare's proxy](#behind-cloudflares-proxy) |
| `traefik/` | The same two for Traefik (`direct.yml`, `cloudflare.yml`) and the routes both share (`routes.yml`) |
| `grafana/sharpmush-invocations.json` | Optional Grafana dashboard for function and command timings (see [Function and command timings](#function-and-command-timings)) |
| `oneclick/` | One-click servers: an installer for any VPS, cloud-init, a Linode StackScript and a DigitalOcean 1-Click image. See [oneclick/README.md](oneclick/README.md) |
| `fly/` | SharpMUSH in one container for Fly.io. See [fly/README.md](fly/README.md) |
| `sharpmush.service` | Optional systemd unit — brings the stack up from the compose file on boot |
| `.env.example` | Template for secrets/config — copy to `.env` and fill in |
| `.gitignore` | Keeps your real `.env` out of git |
| `../nats.conf` | NATS server config (repo root). Sets `max_payload` to 6 MB — a server-level limit with no CLI flag, so it has to come from a file — JetStream's total storage budget (`max_file_store`, 6 GB), and how often it syncs to the disk (`sync_interval`, 1 second), which limits what a power loss can take. Both compose files bind-mount it. Stream budgets: `docs/design/messaging-retention.md`. |
| `README.md` | This file |

## First-time setup

```bash
cd deploy
cp .env.example .env
# Edit .env: set your domain.

# OPTIONAL — backups. Skip this whole block and the stack runs fine without them.
# Set the restic/B2 credentials in .env and uncomment COMPOSE_PROFILES=backup. The backup container
# creates the encrypted repository in your bucket when it first starts.
#   openssl rand -base64 32   # for RESTIC_PASSWORD  (SAVE THIS — losing it makes backups unrecoverable)

# Download and start everything:
docker compose -f docker-compose.prod.yml up -d
```

The web portal comes up on `https://<your-domain>` (via Caddy) and plaintext telnet on port `4201`.
For encrypted native MU* clients, also follow [Native-client TLS](native-client-tls.md);
web HTTPS alone does not protect telnet.
Then open `https://<your-domain>/setup` straight away: the first visitor claims the admin
account linked to `#1`.

### Optional MCP and LSP enablement

The remote transports are disabled by default. `.env` provides Compose interpolation, not automatic container forwarding. Follow [Set up editor and AI analysis](analysis-tools.md) for the explicit analysis overlay and editor/MCP checks.

### Socket worker identity and connection capacity

SocketServer and renderer run as UID/GID `1654:1654`. New `render-socket` volumes
inherit that ownership from the images; the Kubernetes example uses `fsGroup: 1654`.
When upgrading an existing root-owned socket volume, stop both services and change
its ownership before starting the new images (this maintenance disconnects clients):

```bash
docker compose -f docker-compose.prod.yml stop socketserver renderer
docker compose -f docker-compose.prod.yml run --rm --no-deps --user 0:0 --entrypoint chown renderer -R 1654:1654 /run/sharpmush
docker compose -f docker-compose.prod.yml up -d socketserver renderer
```

Use your selected Compose file for all three commands. SocketServer waits for the
renderer to answer an HTTP/2 health request on the shared Unix socket before startup.
Its WebSocket capacity defaults to 10,000 concurrent upgraded connections; set the
positive `ConnectionServer__MaxConcurrentUpgradedConnections` environment variable
to tune that limit. This limit does not apply to raw Telnet sockets.

### The database

The world is an LMDB environment at `/app/data/lightning` on the `app-data` volume: one
`data.mdb` file plus a `lock.mdb` reader table, written by the server process itself. Nothing
else to run, tune or connect to. Two settings on `sharpmush-server` matter:

| Variable | Set to | Why |
|---|---|---|
| `SHARPMUSH_LIGHTNING_PATH` | `data/lightning` | relative to `/app`, so it lands on the volume |
| `SHARPMUSH_LIGHTNING_SYNC` | `periodic` | sync to disk once a second rather than on every commit; a power loss costs at most that second and the file stays consistent. `full` syncs every commit at roughly 5 ms each. |

`SHARPMUSH_LIGHTNING_MAPSIZE` (bytes, default 64 GiB) is the ceiling on the file's size, not
memory — the file is sparse and only grows as the world does. Raise it before a world reaches it;
the server refuses writes with `MDB_MAP_FULL` rather than corrupting anything.

ASP.NET Core's Data Protection key ring (what antiforgery, cookie auth and the like sign with) is
kept beside the world, at `/app/data/lightning.dataprotection-keys`, so it outlives a recreated
container. `SHARPMUSH_DATAPROTECTION_PATH` moves it; every replica of the server must read the same one.
If you move it, put the new path in the backup service's `RESTIC_BACKUP_SOURCES` as well.

The key ring also decrypts the game's secrets (`@secret`: the SQL password, plugin tokens). The world
holds them only encrypted, so a world restored without its key ring keeps them but cannot read them:
`@secret` lists each as unreadable until it is set again. A copy of the world on its own opens none of
them. The restic repository holds both, which is one more reason to keep its password apart from it.

A secret can also come from outside the game, and then overrides the stored value: an environment
variable `SHARPMUSH_SECRET_<NAME>` (`sql.password` is `SHARPMUSH_SECRET_SQL_PASSWORD`) or a file named
for the secret in `/run/secrets` (`SHARPMUSH_SECRETS_PATH` names another directory), where Compose's
`secrets:` and Kubernetes mount them.

Nothing outside the server process should read `data.mdb` while the game runs. To get a copy
that is safe to read, have the server make one: see [Backups](#backups-restic).

### Plugins

Plugins the image ships (the Scene System) live inside the image, in `/app/plugins/`. Plugins an
administrator installs from a plugin package, from a remote or by upload on the portal's Plugins tab,
live beside the world on the `app-data` volume, at `/app/data/lightning.plugins/<id>/`, so an image
update keeps them. The same folder holds `plugins.state.json` (which plugins are turned off) and
`.uploads/` (uploads waiting to be applied).

| Variable on `sharpmush-server` | Default | What it does |
|---|---|---|
| `SHARPMUSH_PLUGINS_PATH` | `<world>.plugins` | Where installed plugins live. Keep it on the volume. |
| `SHARPMUSH_PLUGIN_INSTALL` | on | `false` stops the server installing plugin packages at all. Each install still needs the administrator to confirm they trust the author. |

A plugin runs compiled C# with full access to the server; there is no sandbox. The restic service
snapshots this folder (`/data/lightning.plugins` is in `RESTIC_BACKUP_SOURCES`); if you move it, put
the new path there too.

A newly installed plugin, and most plugins turned on or off, take effect at the next restart. The
Plugins tab's Restart button and `@shutdown/reboot` stop the server process and rely on the
compose file's `restart: unless-stopped` to start it again; client connections stay open, because
the connection server holds them.

### Newer versions of the packages that come with the server

A fix to a bundled package can be published between two releases, for games on the last release. When an administrator
opens the Packages page or presses "Check for updates", the server downloads one file from its own GitHub release
and offers what is newer. The administrator reviews and applies an update as usual; nothing is installed by itself.
Without a connection the server offers the versions inside it, and the page says why.

| Variable on `sharpmush-server` | Default | What it does |
|---|---|---|
| `SHARPMUSH_BUNDLED_UPDATES_URL` | `bundled-packages.zip` on the server's GitHub release | Another address to download from, with `{version}` where the server's version goes. `false` turns the look off. |

### Pointing the in-browser terminal at the right place

The portal's web terminal connects to a **WebSocket** endpoint, `/ws`, which is served by the
**connection server** (`:4202`), *not* the main server. The terminal has no address setting: it
connects to `/ws` on the address the portal was loaded from, so a portal at
`https://<your-domain>` uses:

```
wss://<your-domain>/ws
```

The `Caddyfile` already routes `https://<your-domain>/ws` to the connection server. A proxy of your
own must route that same path there, on `localhost` too. Only a development build of the portal
goes elsewhere: it connects to `ws://localhost:4202/ws`, the connection server in local development,
named as `TerminalAddress` in the client's `appsettings.Development.json`.

### Telnet over WebSocket for MUD clients

MUD clients that speak the mudstandards.org WebSocket subprotocols (`telnet.mudstandards.org` or
`telnet`, `telnetb64.mudstandards.org`, or none)
reach the game at `/telnet` on the connection server. The `Caddyfile` routes it:

```
wss://<your-domain>/telnet
```

When the telnet name (`SHARPMUSH_TELNET_HOST`) differs from the domain, the one-click install also serves it there, where a WebSocket
on any path but `/health` is telnet, so `wss://<telnet name>/` works. Players connected this way show up in
`WHO` and the portal as ordinary telnet connections. `/ws` stays the portal terminal's own protocol;
a MUD client pointed there will not get telnet.

### Passkeys

Players can add passkeys to their accounts and sign in with them. A passkey belongs to the host
name the portal was on when it was made, so it needs nothing configured as long as the portal is
reached at one stable HTTPS address and the proxy passes the browser's `Host` through, as the
`Caddyfile` does. Two settings change that, as environment variables on the server:

- `Passkeys__RelyingPartyId=example.com` makes passkeys work on every subdomain of `example.com`
  (`play.example.com`, `www.example.com`). Set it before players make passkeys: changing it later
  leaves the existing ones unusable, and their holders sign in with their password and add new ones.
- `Passkeys__Origins__0=https://portal.example.com` lists a portal served from an origin other than
  the server's own, or one behind a proxy that rewrites `Host`. Without it, `Cors__AllowedOrigins`
  is used.

## Ports

| Port | Service | Exposed to internet? |
|------|---------|----------------------|
| 80 / 443 (TCP), 443 (UDP) | Caddy (web portal, SignalR, and `/ws` → connection server); UDP 443 is HTTP/3 (QUIC) | yes — open UDP 443 on the host firewall too, or browsers stay on HTTP/2 |
| 4201 | Telnet — **plaintext** | yes |
| 4203 | Native Telnet over TLS | only with `docker-compose.telnet-tls.yml`; allow TCP 4203 on the host firewall when enabled |
| 8080 | ASP.NET server (HTTP) | no — internal, behind Caddy |
| 4202 | Connection server HTTP / `/ws` and `/telnet` WebSockets | no — internal, reached via Caddy's `/ws` and `/telnet` routes |
| 9092 | Server `/metrics` for Prometheus (plain HTTP, answers nothing else; `Metrics:Port`, 0 turns it off) | no — published on the host's loopback only (`127.0.0.1:9092`), for a scraper on the host or an ssh tunnel. Needs Docker Engine 28.3.3 or later: older engines let hosts on the same network segment reach loopback-published ports (before 28.0.0), or did so after a firewalld reload (before 28.3.3) |
| 9091 | Connection server `/metrics` (same; `ConnectionServer:MetricsPort`) | no — scrape it from the compose network |
| 4222 / 8222 | NATS client / monitoring | no — internal only |

**Port 4201 is plaintext**, including login passwords. The optional
[`docker-compose.telnet-tls.yml`](docker-compose.telnet-tls.yml) overlay enables the existing
SocketServer TLS listener on **4203**, terminating TLS directly in the socket owner so it retains
the client's peer address. It works with either base stack and leaves 4201 enabled.

Follow [Native-client TLS](native-client-tls.md) for trusted PEM certificates, permissions,
verification and renewal. Set `ConnectionServer__TelnetSslPort` to open the listener. The game
reports it in MSSP while it is open, as its read-only `ssl_port`; where the published port differs,
set `ConnectionServer__TelnetSslPublicPort` to the published one.
Without the overlay, `TelnetSslPort` defaults to `0` and there is no TLS listener.

Caddy and Cloudflare provide HTTPS for the web portal and WebSocket terminal only. This overlay
does not discover Caddy's certificates, provision ACME certificates, or renew them. Certificate
changes require a deliberate `socketserver` restart, which disconnects its native and
WebSocket clients.

If you **don't** use Caddy (e.g. you terminate TLS at a load balancer), remember the browser
terminal's `/ws` endpoint lives on the connection server (`:4202`), not the main server. The terminal
connects to `/ws` on the portal's own address, so your proxy must route that path to `4202`, in
addition to publishing `8080`.

If you want to front the app with a **Cloudflare Tunnel** instead of Caddy, don't edit this file —
use `docker-compose.cloudflare.yml` and follow the section below.

## Function and command timings

The server times every built-in function and command it runs and exports the times on `/metrics`
(port 9092) as two histograms:

| Metric | Labels |
|--------|--------|
| `sharpmush_function_invocation_duration_milliseconds` | `function_name`, `success` |
| `sharpmush_command_invocation_duration_milliseconds` | `command_name`, `success` |

A label holds the function's or command's registered name in capitals, whatever the caller typed:
`exp()` is counted as `E` and `@pe` as `@PEMIT`. A call to a function that does not exist is
counted as `(unknown)`, so players cannot add series by typing names. `@function` globals and
`@command/add` commands appear under their own names. Softcode `$-commands` are not timed on their
own; their time shows in the built-ins they run.

A call's time is its own work only. The time spent evaluating its arguments and in every call nested
inside it is left out and counted where it was spent, so `null(iter(...))` charges the iteration to
`ITER` and the functions it runs, not to `NULL`. That holds for arguments a function evaluates itself
(`iter`, `switch`, `if`, and the other functions that take unevaluated arguments). A command's time
leaves out the functions and commands it runs the same way, and includes its own hooks, switch and
lock checks. `@profile` still reports wall time, nested calls included.

For a function, `success` is `false` when the call errored, was refused, or hit a limit. A command is
timed only once it starts running: one refused first (a bad switch, permission denied) is not
counted at all, and `success` is `false` only when the command throws, not when it reports an error.

The buckets run from 0.01 ms to 5 s in 1-2.5-5 steps. Each name that has been called adds 20
series per `success` value.

Useful queries:

```
# Slowest functions, 95th percentile
topk(10, histogram_quantile(0.95, sum by (le, function_name) (rate(sharpmush_function_invocation_duration_milliseconds_bucket[5m]))))
# Where the time goes: milliseconds spent per second, by command
topk(10, sum by (command_name) (rate(sharpmush_command_invocation_duration_milliseconds_sum[5m])))
```

`grafana/sharpmush-invocations.json` is a dashboard with these and the call and failure rates for
both. Import it in Grafana (Dashboards, New, Import) and pick the Prometheus data source that
scrapes the server.

## Traefik instead of Caddy

Caddy is the default. To use Traefik, put this in `.env`:

```bash
COMPOSE_FILE=docker-compose.prod.yml:docker-compose.traefik.yml
```

If that line already names other files, such as `docker-compose.telnet-tls.yml`, keep them after these two.

Then leave `-f docker-compose.prod.yml` out of every command in this guide, because `-f` overrides
`COMPOSE_FILE`:

```bash
docker compose up -d
```

If Caddy already runs on this server, remove it first. Both use the same address and ports:

```bash
docker compose rm -sf caddy
docker compose up -d
```

Traefik serves the same addresses as Caddy, gets and renews a Let's Encrypt certificate for
`SHARPMUSH_DOMAIN`, and sends `http://` on to `https://`. It does not serve HTTP/3. It reads its
routes from `traefik/routes.yml`, not from Docker labels, so it needs no access to the Docker socket.

If `sharpmush.service` starts the game (see [Starting on boot](#starting-on-boot)), take
`-f docker-compose.cloudflare.yml` out of its three `Exec` lines, so it reads `COMPOSE_FILE` too, and
type `systemctl daemon-reload`.

To go back to Caddy, type `docker compose rm -sf traefik`, take `docker-compose.traefik.yml` out of
`COMPOSE_FILE`, and type `docker compose up -d`.

## Behind Cloudflare's proxy

Use this when the domain's DNS record at Cloudflare is proxied (the orange cloud) and points at this
server. It works with Caddy and with Traefik. The other way to use Cloudflare is a tunnel, described
[below](#fronting-with-cloudflare-docker-composecloudflareyml).

1. In the Cloudflare dashboard, open the domain, then **SSL/TLS > Origin Server**, and select
   **Create Certificate**. Keep the proposed host names (the domain and `*.` the domain).
2. Save the certificate as `origin.pem` and the private key as `origin.key` in a folder outside the
   checkout, such as `/etc/sharpmush/web-tls`:
   ```bash
   sudo install -d -m 0700 /etc/sharpmush/web-tls
   sudo nano /etc/sharpmush/web-tls/origin.pem
   sudo nano /etc/sharpmush/web-tls/origin.key
   ```
3. Put these in `.env`, and start the game:
   ```bash
   SHARPMUSH_WEB_EDGE=cloudflare
   SHARPMUSH_WEB_CERT_DIR=/etc/sharpmush/web-tls
   ```
4. Under **SSL/TLS > Overview**, set the encryption mode to **Full (strict)**.

`SHARPMUSH_WEB_EDGE=cloudflare` does two things. The server shows Cloudflare the origin certificate,
which only Cloudflare trusts. And the game sees each visitor's own address, not Cloudflare's, so
`WHO`, sitelock, bans and rate limits work for web players. Without it every web player shares
Cloudflare's addresses. With Traefik, a visitor who goes to the server around Cloudflare gets a 404.

Use an `A` record only. Docker gives IPv6 connections to this stack the address of its own network,
so with an `AAAA` record the game could not see who connects.

Only Cloudflare needs to reach ports 80 and 443, so a firewall can limit them to
[Cloudflare's addresses](https://www.cloudflare.com/ips-v4). Telnet does not go through the proxy: give
it a DNS-only record, as in [Part B](#part-b--the-telnet-side-plain-dns-no-zero-trust-involved).

## Fronting with Cloudflare (`docker-compose.cloudflare.yml`)

This variant replaces Caddy with a **Cloudflare Tunnel**. A small `cloudflared` container
dials *outbound* to Cloudflare and Cloudflare routes public traffic back down that
connection, which means:

- you open **no inbound web ports** (no 80/443 on the host firewall),
- you manage **no web TLS certificate** (Cloudflare terminates HTTPS at its edge),
- web traffic reaches the origin through the tunnel; a DNS-only native-client hostname
  still reveals the same host's public IP.

### The one thing to understand first: there are TWO independent front doors

SharpMUSH is reached two different ways, and Cloudflare only handles one of them:

| Traffic | Protocol | Path | Goes through Cloudflare? |
|---------|----------|------|--------------------------|
| Web portal, REST, SignalR, WebSocket terminal | HTTP/HTTPS + WS | Cloudflare Tunnel → `sharpmush-server:8080` | **Yes** |
| Telnet (MU\* clients) | raw TCP, optionally TLS | Client → host IP `:4201` (plaintext) or `:4203` (TLS overlay) directly | **No** |

Cloudflare's normal proxy (the orange cloud) only carries HTTP/HTTPS and WebSockets.
**Raw telnet is plain TCP and cannot go through it** on free/standard plans — that would
require the paid Spectrum product. So the Zero Trust / Tunnel steps below apply **only to
the web side**. Telnet is configured entirely separately, with a plain DNS record, and is
served straight off the host. TLS on 4203 is still native TCP, not HTTPS, and does not
make this traffic compatible with the orange-cloud web proxy. See Cloudflare's
[network-port guidance](https://developers.cloudflare.com/fundamentals/reference/network-ports/).

### Part A — the web side (Cloudflare Zero Trust Tunnel)

This is the part the Zero Trust dashboard is for. It does **not** touch telnet.

1. **Create the tunnel.** In the Cloudflare dashboard go to
   **Zero Trust → Networks → Tunnels → Create a tunnel**, choose the **Cloudflared**
   connector type, and give it a name (e.g. `sharpmush`).
2. **Copy the token.** After creating it, Cloudflare shows an install command containing a
   long token (the value after `--token`). Copy just that token into your `.env`:
   ```
   CLOUDFLARE_TUNNEL_TOKEN=eyJh...   # the token string, nothing else
   ```
   You do **not** need to run the install command Cloudflare shows — the `cloudflared`
   service in the compose file runs the tunnel for you using this token.
3. **Map your public hostname(s).** Still on the tunnel's config page, open the
   **Public Hostname** tab and add a route:
   - **Subdomain/domain:** `mush.example.com` (your portal address)
   - **Service type:** `HTTP`
   - **URL:** `sharpmush-server:8080`

   Cloudflare automatically creates the proxied (orange-cloud) DNS record for that
   hostname for you — you don't add it by hand. `HTTP` here is correct: the hop from the
   tunnel to the container is on the private docker network; the public side is still HTTPS.
4. **Add the WebSocket route — required for the in-browser terminal.** The terminal's `/ws`
   endpoint is served by the **connection server** (`:4202`), not the main server, so it needs
   its own Public Hostname entry. Add a route and make sure it sits **above** the catch-all from
   step 3 (Cloudflare matches top-to-bottom):
   - **Subdomain/domain:** `mush.example.com`
   - **Path:** `^/ws(/|$)`  *(matches `/ws` and `/ws/...` only)*
   - **Service type:** `HTTP`
   - **URL:** `socketserver:4202`

   The portal's terminal connects to `wss://mush.example.com/ws`, the `/ws` path on the portal's
   own address, so this route must be a path on the portal's hostname, not a hostname of its own.
   Cloudflare reads the path as a regular expression that can match anywhere in the path, so a bare
   `ws` would also send pages such as `/wiki/News` to the connection server. Keep the `^` and the
   `(/|$)`. WebSockets traverse the tunnel with no extra config.

### Part B — the telnet side (plain DNS, no Zero Trust involved)

Telnet does not use the tunnel at all. You expose it directly and give players a hostname
that resolves straight to your server:

1. In the normal Cloudflare **DNS** app (not Zero Trust), add an `A` (and/or `AAAA`)
   record, e.g. `telnet.mush.example.com` → your host's public IP.
2. Set that record to **DNS only (grey cloud)**, *not* proxied. A proxied record would try
   to send telnet through Cloudflare's HTTP proxy, which does not work.
3. For encrypted connections, enable [Native-client TLS](native-client-tls.md), allow inbound
   **TCP 4203** on the host firewall, and give players `telnet.mush.example.com 4203` with
   their client's TLS/SSL option enabled and certificate validation on. The certificate must
   cover that hostname.
4. The base stack also publishes **TCP 4201**, which is plaintext. Allow it through the host
   firewall only if you intend to offer legacy plaintext access; the TLS overlay does not
   remove that mapping.

> Trade-off to be aware of: because this record is DNS-only, that hostname reveals your
> server's real IP, including when native TLS is enabled. Web traffic still uses Cloudflare,
> but the shared host's address is no longer secret. If hiding the telnet IP matters to you,
> that requires Cloudflare Spectrum (paid) or a different TCP proxy.

### Part C — bring it up

```bash
cd deploy
cp .env.example .env      # fill in CLOUDFLARE_TUNNEL_TOKEN and your domain
```

In `.env`, choose exactly one `COMPOSE_FILE` setting:

- With native TLS: `COMPOSE_FILE=docker-compose.cloudflare.yml:docker-compose.telnet-tls.yml`.
  Follow the [complete native TLS recipe](native-client-tls.md) first, including issuance,
  certificate permissions, the systemd overlay and renewal hook.
- Without native TLS: `COMPOSE_FILE=docker-compose.cloudflare.yml`.

The following commands use that persisted selection. Do not add a base-only `-f` argument:
that would override the selection and remove TLS from a TLS-enabled deployment.

```bash
docker compose up -d
```

Check the tunnel is healthy with `docker compose logs -f cloudflared`
(you want to see it register a connection to Cloudflare), then load `https://mush.example.com`.

### Ports with Cloudflare

| Port | Service | Open on host firewall? |
|------|---------|------------------------|
| 4201 | Telnet — plaintext | only if offering legacy plaintext access (Part B); published by the base stack |
| 4203 | Native Telnet over TLS | **yes when enabled** with the TLS overlay (Part B) |
| 80 / 443 | — | **no** — the tunnel is outbound-only |
| 8080 | ASP.NET server (HTTP) | no — internal, reached via the tunnel |
| 4222 / 8222 | NATS client / monitoring | no — internal only |

## Starting on boot

`restart: unless-stopped` already brings the containers back after a reboot, and for most
boxes that is enough. But it replays the **last state**, not the **declared** one: it
restarts whatever happened to be running when the box went down. A `docker compose -f docker-compose.prod.yml down`,
a hand-stopped container, or an edited compose file therefore survives the reboot, and the
box silently drifts from what `deploy/` says it should be.

`sharpmush.service` uses `docker-compose.cloudflare.yml` by default (change all Exec* filenames for Caddy and add any analysis overlay). It reconciles the declared stack on boot, so the box
reconciles against the compose file every time it starts:

```bash
# as root, on the host
ln -s /opt/SharpMUSH/deploy/sharpmush.service /etc/systemd/system/sharpmush.service
systemctl daemon-reload
systemctl enable --now sharpmush.service
```

It pulls before starting (so a boot also picks up an image the box missed while it was
down) and tolerates a registry outage rather than keeping the game offline. Edit the
`WorkingDirectory` and the compose filename in the unit if your checkout is not at
`/opt/SharpMUSH` or you deploy the Caddy stack. On a game you update from the portal, delete the unit's
`ExecStartPre` line, so that a reboot does not install a new release.

Note this does not replace watchtower, which handles updates while the box is *up*.

## Backups (restic)

**Backups are opt-in and off by default.** The `backup` service lives behind a compose
profile, so it is not created at all until you turn it on — an unconfigured box gets no
backup container rather than one crash-looping against a repository that does not exist.
To enable it, fill in the restic settings in `.env` and uncomment:

```bash
COMPOSE_PROFILES=backup
```

Once enabled, the `backup` service snapshots `/data/backup`, `/data/wiki-assets`,
`/data/lightning.dataprotection-keys`, and `/data/lightning.plugins` to your bucket every night
at 03:30, keeping 7 daily and 4 weekly snapshots. The volume is mounted
**read-only**, so a backup run can never corrupt live data.

**What it snapshots is a copy, not the live world.** restic reads `data.mdb` front to back
while commits keep landing, and LMDB does not promise such a copy opens. So the server takes
its own copies instead, with the routine LMDB supplies for exactly this (`mdb_env_copy`): each
one is a complete environment, written into `/app/data/backup/<timestamp>` while the game keeps
running, with `latest` pointing at the newest. `SHARPMUSH_BACKUP_INTERVAL=6h` on
`sharpmush-server` takes one every six hours, so the 03:30 run always finds a recent one. The
live world at `/data/lightning` is deliberately **not** in `RESTIC_BACKUP_SOURCES`.

| Setting on `sharpmush-server` | Default | What it does |
|---|---|---|
| `SHARPMUSH_BACKUP_INTERVAL` | unset — no scheduled copy | How often a copy is taken. `6h`, `90m`, `1h30m` or a count of seconds. |
| `SHARPMUSH_BACKUP_KEEP` | `2` | How many copies stay on disk. Each is a whole world, so this is a disk-space decision. |
| `SHARPMUSH_BACKUP_PACKAGE_KEEP` | `2` | How many of the copies taken automatically before a portal package apply, rollback or uninstall stay on disk. They go in `pre-package/` under the backup path, counted separately, so they never push out the copies above. `0` turns them off. |
| `SHARPMUSH_BACKUP_UPDATE_KEEP` | `2` | How many of the copies taken automatically before an update of the game server stay on disk. They go in `pre-update/` under the backup path, counted separately. `0` turns them off. See [Going back after an update](#going-back-after-an-update). |
| `SHARPMUSH_BACKUP_PATH` | `<world>.backups` | Where the copies go. Both stacks set it to `data/backup`. |
| `SHARPMUSH_LIGHTNING_BACKUP_COMPACT` | on | Omit free pages: smaller copies, slower to produce. `false` turns it off. |

A wizard can take one at any time in-game with `@backup`, and list what is on disk with
`@backup/list [page]` or `@storage/backups [page]`. Both commands show the same read-only
inventory, ten copies per page, across the ordinary world, pre-package and pre-update retention groups. Each entry
includes its UTC creation time, human-readable size and exact bytes (payload plus metadata), persisted
trigger and initiating administrator/package operation when known, completion status, retention group,
recovery path, and whether it is that group's `latest` pointer. The default `@storage` report links to
this inventory without printing every copy. Setting `SHARPMUSH_BACKUP_PACKAGE_KEEP=0` disables
new pre-package copies while leaving existing ones visible; listing neither prunes nor creates them.

Each copy carries `backup.json` inside its directory, written before the complete copy is promoted.
It survives restarts and moves with the copy through retention. A copy without it is listed with an
unknown reason and unrecorded completion; its directory timestamp is the fallback time.
Malformed/incomplete metadata is identified as not recoverable. If it belongs to the newest copy,
`@dbck` refuses explicitly and names that copy rather than silently checking an older one. Hidden
`.incoming-*` staging directories are never listed as backups. Completion means the provider finished
copying; verification is unrecorded here (`@dbck` still performs a read-through check).

The portal takes one into `pre-package/<timestamp>` before every package apply, rollback or
uninstall, and refuses the operation if that copy fails. It is the restore point for a crash part
way through the operation (`docs/design/world-transactions.md` §0). It copies the world only:
an installed plugin's folder (see [Plugins](#plugins)) is not in it.

Each copy is LMDB's own `mdb_env_copy` of the environment, a point-in-time snapshot by
construction.

The `docker compose -f docker-compose.prod.yml run --rm backup …` commands below work whether or not the profile is
enabled — `run` activates a service's profile automatically.

The backup/restore commands below explicitly select the Caddy production file from `deploy/`. If your game uses Cloudflare, replace **every** `-f docker-compose.prod.yml` with `-f docker-compose.cloudflare.yml`. If analysis or another overlay is enabled, include its `-f` argument after the base file in every invocation (for example, `-f docker-compose.prod.yml -f docker-compose.analysis.yml`). Explicit `-f` arguments override `COMPOSE_FILE`; setting that environment variable does not add omitted overlays to these commands.

With the `docker-compose.remote-backups.yml` overlay, press **Back up now** on the Remote backups page instead of using the second command. The page holds the settings for those copies.

```bash
# List snapshots. The first time, this also creates the repository:
docker compose -f docker-compose.prod.yml run --rm backup snapshots

# Run a backup right now:
docker compose -f docker-compose.prod.yml run --rm --entrypoint backup backup

# Restore the latest snapshot into a scratch dir to inspect it:
docker compose -f docker-compose.prod.yml run --rm -v restore:/restore backup \
  restore latest --target /restore
```

**To restore for real**: stop the stack, then put the snapshot's
contents back into the `app-data` volume — one of the `backup/<timestamp>` directories becomes
`lightning`, and `wiki-assets`, `lightning.dataprotection-keys`, and `lightning.plugins` go back
beside it. Restore the whole installed-plugin directory, including `plugins.state.json` (disabled
plugins) and hidden `.uploads/` contents. Replace it rather than merging: files installed after
the recovery point must not remain beside the restored world. The game reads the volume on boot.

Use a fresh, empty scratch volume for each snapshot; restoring over an earlier scratch restore
can leave files the selected snapshot did not contain. The commands below create a uniquely named
volume and keep it until you have verified recovery. Replace `REPLACE_WITH_SELECTED_TIMESTAMP`
with a completed directory name from step 2, not `latest` or an `.incoming-*` directory. If you
changed the configured world, asset, key-ring, or plugin paths, adjust the paths below as well.
Do not continue after a failed stop or Restic restore command.

```bash
RESTORE_VOLUME="sharpmush-restore-$(date -u +%Y%m%dT%H%M%SZ)-$$"
docker compose -f docker-compose.prod.yml stop sharpmush-server socketserver &&

# 1. Restore into a scratch volume. The -v is what makes the files outlive the container;
#    without it restic writes into the container's own filesystem and they are gone.
docker volume create "$RESTORE_VOLUME" &&
docker compose -f docker-compose.prod.yml run --rm -v "$RESTORE_VOLUME:/restore" backup \
  restore latest --target /restore &&

# 2. See which copies the snapshot carried and pick one.
docker compose -f docker-compose.prod.yml run --rm --no-deps -v "$RESTORE_VOLUME:/restore" --entrypoint sh sharpmush-server \
  -c 'ls /restore/data/backup' &&

# 3. Put it in place. The app image mounts app-data read-write, unlike the backup service.
docker compose -f docker-compose.prod.yml run --rm --no-deps -v "$RESTORE_VOLUME:/restore" --entrypoint sh sharpmush-server -c '
  set -eu
  source=/restore/data
  target=/app/data
  world_copy=REPLACE_WITH_SELECTED_TIMESTAMP
  case "$world_copy" in
    ""|.*|*/*|latest)
      echo "Choose a completed, dated world copy before restoring." >&2
      exit 1 ;;
  esac
  world="$source/backup/$world_copy"
  if [ ! -f "$world/data.mdb" ]; then
    echo "Selected world copy has no data.mdb; nothing was changed." >&2
    exit 1
  fi
  if [ ! -d "$source/wiki-assets" ]; then
    echo "Snapshot has no wiki-assets directory; nothing was changed." >&2
    exit 1
  fi
  if [ ! -d "$source/lightning.plugins" ]; then
    echo "Snapshot has no plugin directory; inspect the recovery point before continuing." >&2
    exit 1
  fi
  rm -rf "$target/lightning"
  cp -a "$world" "$target/lightning"
  mkdir -p "$target/wiki-assets"
  cp -a "$source/wiki-assets/." "$target/wiki-assets/"
  if [ -d "$source/lightning.dataprotection-keys" ]; then
    rm -rf "$target/lightning.dataprotection-keys"
    cp -a "$source/lightning.dataprotection-keys" "$target/lightning.dataprotection-keys"
  fi
  rm -rf "$target/lightning.plugins"
  cp -a "$source/lightning.plugins" "$target/lightning.plugins"' && \
  docker compose -f docker-compose.prod.yml start socketserver sharpmush-server
```

If the plugin directory is absent, stop and inspect the selected recovery point. An older backup
may have omitted it, or the game may never have installed plugins or saved any enable/disable
state. Recover any required plugin files and state from a matching trusted source before starting
the game. Only if you have verified that the intended plugin directory should be empty, create an
empty directory in the scratch volume and repeat step 3; this deliberately clears any currently
installed plugins and disabled-plugin state:

```bash
docker compose -f docker-compose.prod.yml run --rm --no-deps -v "$RESTORE_VOLUME:/restore" --entrypoint mkdir sharpmush-server \
  -p /restore/data/lightning.plugins
```

Check world identity, logins, wiki assets, and plugin behavior using the
[operator restore drill](../docs/guides/operator-handbook.md#restore-drill). Confirm a required
installed plugin loads and a disabled plugin remains disabled. If any command failed, leave the
services stopped and keep the scratch volume while you investigate. Once recovery is verified:

```bash
docker volume rm "$RESTORE_VOLUME"
```

A local regression check exercises the shell in step 3 against disposable fixture directories:
`python3 -m unittest discover -s .github/scripts -p test_restore_instructions.py -v` from the
repository root. This checks file replacement and failure handling; it does not replace a
Restic/LMDB restore drill.

A restored copy carries no `lock.mdb` — LMDB writes a fresh one on open — and no
`lightning.previous`, which is a superseded world from a staging promotion and never part of a
copy. See [Earlier worlds](#earlier-worlds) for cleaning one up.

The server does **not** need to stop for the nightly run: what restic reads is a finished copy,
and a copy still being written is named `.incoming-*` and excluded until it is moved into place
complete.

## Memory

Docker stops a container that needs more memory than its limit, even when the host has plenty free. The game server's
limit is `SHARPMUSH_SERVER_MEMORY` in `.env`, 1536 MB (`1536m`) unless you set it. Half of the host's memory is a good value: `4g`
on an 8 GB host. Then run the `docker compose ... up -d` command you start the game with, which restarts the server.

The one-click installer sets it to half of the machine's memory, and at least 1 GB. If the machine gets more memory later,
run `sudo env SHARPMUSH_SERVER_MEMORY=4g sharpmush-configure` with the new value.

Two signs that the limit is too low: a page in the portal answers with an error 500 and the server's log says
`OutOfMemoryException`, or the server restarts by itself and `journalctl -k | grep -i oom` on the host names `dotnet`.

## Disk capacity

Every Compose inspection, cleanup, compaction and restart command in this section explicitly selects the Caddy production file. For a Cloudflare deployment, replace each `-f docker-compose.prod.yml` with `-f docker-compose.cloudflare.yml`. Include enabled overlays after the base file in every invocation; `COMPOSE_FILE` cannot supply overlays omitted from explicit `-f` arguments.

The world's disk use is easy to misread. Four numbers describe it, and `@storage` (wizard-only)
reports each of them:

| Figure | What it is | Where else to see it |
|---|---|---|
| **Map limit** | `SHARPMUSH_LIGHTNING_MAPSIZE`, the most `data.mdb` may ever grow to. A ceiling, not an allocation: it costs neither disk nor RAM until it is used. | `sharpmush_storage_bytes{kind="map"}` |
| **File length** | How far `data.mdb` has grown, which is what `ls -l` shows. | `kind="file"` |
| **Allocated on disk** | What the filesystem actually holds for it, which is what `du` shows. It can be less than the length, because the file is sparse. | `kind="allocated"` |
| **Live data** | Pages holding records now. The rest of the file is **free pages**, which later writes reuse. | `kind="live"`, `kind="free_pages"` |

`@storage` shows the **Map** bar as logical file length against the map limit. **File size**
and **Inside file** are byte figures, without a bar: live data filling the current file means no
reusable pages, not that the database has reached its capacity. **On disk** remains the physical
allocation, which may be smaller for a sparse file.

Pictures of World maps drawn with a tile set are kept beside the world, in `<world>.map-pictures`
(`SHARPMUSH_MAP_PICTURES_PATH`). The folder stops at 512 MiB (`SHARPMUSH_MAP_PICTURES_MB`), dropping the
pictures nobody has looked at for longest. Nothing in it needs a backup: the game draws a missing picture again.

The package repositories the game reads are kept beside the world too, in `<world>.package-clones`
(`SHARPMUSH_PACKAGE_CLONES_PATH`), so a new image does not download them again. The official library takes about
90 MB. A repository the game has not read for 30 days is deleted, and nothing here needs a backup either.

Three rules follow from this:

- **Deleting records never shrinks the file.** LMDB puts the freed pages on its free list and the
  next writes reuse them, so the file stops growing but stays the same size. The only way to give the
  space back is to replace the file with a compacted copy (see [Compacting the world](#compacting-the-world)).
- **A long reader makes the file grow.** LMDB cannot reuse a page that an open read transaction can
  still see. A backup holds one read transaction for as long as the copy takes. Every write in that
  time lands on new pages, so the file grows by roughly the volume of writes made during the copy.
  That space becomes free pages once the copy ends. It is reused, not returned to the disk.
- **A dead reader pins pages until it is cleared.** A process that dies while holding a read
  transaction leaves its slot in `lock.mdb` occupied, and that slot pins pages the same way. The server
  frees such slots (`mdb_reader_check`) when it opens the world and every five minutes after that, and
  logs a warning when it frees any. `@storage` and `sharpmush_storage_stale_readers_cleared_total`
  count them. A slot only outlives its process when another process was attached at the time, such
  as an `mdb_stat` run against the live world.

### What a backup run needs

A run writes its new copy **beside** the copies it keeps, and deletes the oldest only after the new
one is complete. So at the height of a run the volume holds:

```
live world (data.mdb at its file length)
+ SHARPMUSH_BACKUP_KEEP finished copies
+ the copy being written (.incoming-*)
+ <world>.previous, if a staged import was ever promoted
+ any <world>.staging-* left by an import that never finished
```

With the shipped settings (`KEEP=2`, compacting copies) that is the world's file plus three copies of
its live data. `@storage` prints the backup directory's peak and the free space a run needs, and says
when the backups share a disk with the world.

Before writing anything, a run checks that the backup disk has room for the new copy plus a margin: a
tenth of the copy, and never less than 16 MiB. If there is not enough room, the run does not start.
`@backup` reports why, the scheduled run logs it, and `sharpmush_storage_backup_fits` drops to 0. If
the disk fills during a copy anyway, the partial `.incoming-*` copy is deleted and the copies already
kept are left as they were.

Suggested alerts, on the server's `/metrics` (scrape `sharpmush-server:9092`; port 8080 redirects to HTTPS):

```
sharpmush_storage_backup_fits == 0                                     # next backup will refuse to start
sharpmush_storage_bytes{kind="map_headroom"} < ignoring(kind) 2 * sharpmush_storage_bytes{kind="live"}   # raise MAPSIZE
sharpmush_storage_bytes{kind="world_disk_free"} < ignoring(kind) sharpmush_storage_bytes{kind="backup_required_free"}
sharpmush_storage_bytes{kind="leftover_worlds"} > 0                    # a .previous or .precompact world to clean up
```

Each attribute index (`@attribute/index`) is also reported on its own, as
`sharpmush_storage_attribute_index_bytes{index="<attribute>"}`, and in `@storage`'s "Attribute indexes"
section with its rows and pages and whether it is still building.

A database import (PennMUSH, RhostMUSH or TinyMUX) is checked the same way before it starts. It
is refused with `507 Insufficient Storage` when the map or the disk clearly cannot hold three times
the size of the uploaded files. Nothing is written in that case.

### Earlier worlds

Use your deployed base file and all enabled overlays for the cleanup commands below; the shown commands are Caddy examples.

Promoting a staged import moves the world it replaces to `<world>.previous`. That world is **never
deleted automatically**, because it is the way back if the import turns out wrong. Delete it once the
promoted world has been verified. `@storage` lists it, along with any `.staging-*` world an import left
and any `.incoming-*` copy an interrupted backup left:

```bash
docker compose -f docker-compose.prod.yml run --rm --no-deps --entrypoint sh sharpmush-server -c 'du -sh /app/data/*'
docker compose -f docker-compose.prod.yml run --rm --no-deps --entrypoint sh sharpmush-server -c 'rm -rf /app/data/lightning.previous'
```

The other things on the volume are the wiki's uploaded assets (`/app/data/wiki-assets`), the
Data Protection key ring (`/app/data/lightning.dataprotection-keys`) and the backup directory. NATS keeps its JetStream state in its own `nats-data` volume. That state is
transient, but it is on the same disk:

```bash
docker system df -v | grep -E 'app-data|nats-data'
```

### Compacting the world

Before copying the commands below, select your deployed base file: Caddy uses `docker-compose.prod.yml`, Cloudflare uses `docker-compose.cloudflare.yml`. Append all enabled overlays to each command, including restart and log inspection.

To give the disk back what deleted records freed, have the server replace the world's file with a
compacted copy of itself when it starts. Nothing else has the file open at that point, so no write
can land between the copy and the swap:

```bash
# 1. Check there is room: the copy needs about the live data (see @storage) plus a margin, free.
# 2. Set SHARPMUSH_LIGHTNING_COMPACT_ON_START=true on sharpmush-server, then restart it:
docker compose -f docker-compose.prod.yml up -d sharpmush-server
# 3. Check the log, then @storage in-game, and play-test.
docker compose -f docker-compose.prod.yml logs sharpmush-server | grep -i compact
# 4. Remove SHARPMUSH_LIGHTNING_COMPACT_ON_START again and restart, then delete the original:
docker compose -f docker-compose.prod.yml run --rm --no-deps --entrypoint sh sharpmush-server -c 'rm -rf /app/data/lightning.precompact'
```

On each start the server:

1. Copies the world, compacting it, into `lightning.compacting`.
2. Opens the copy and checks that every table holds as many records as the original.
3. Moves the original to `lightning.precompact` and the copy into its place.

What a failure leaves behind:

- A failure or crash during the copy leaves the world untouched. The next start deletes the partial copy.
- A crash between the two moves leaves no world, but the next start moves the original back.
- If `lightning.precompact` is already there, compaction is refused and the server starts on the
  world as it is, because an earlier original is never deleted automatically.
- If there is not enough disk, compaction is refused in the same way.

The LMDB command-line tools from Linux distributions (`mdb_copy`, `mdb_stat`) are LMDB 0.9. The
server runs LMDB 1.0, whose file format they cannot read, so do not use them on the world.

### Container logs

Both compose files rotate container logs (`x-logging`: `json-file`, 3 files of 10 MB per container).
Without rotation, Docker's default driver keeps every line forever on the same disk as the world. If
you run the images some other way, set the equivalent in `/etc/docker/daemon.json`:

```json
{ "log-driver": "json-file", "log-opts": { "max-size": "10m", "max-file": "3" } }
```

## History retention

Several things are kept after they stop being what the game shows:

- **Wiki revisions.** Every edit of every page and translation keeps the full Markdown of the
  revision before it, so that history and rollback work.
- **Scene pose edits.** Every version of every pose is kept, so that undo and redo work.
- **Deleted poses.** Deleting a pose hides it. Its content and edit history stay stored.
- **The audit log.** Every staff action, from the portal or the game, is one entry (the portal's
  audit log page lists them).
- **Recorded rolls.** Every `@roll`, and every roll() kept with `record`, so `rollinfo()` can show it.

All five grow without bound by default. Each one makes the live world larger, and so every backup.
`@storage/history` counts them.

**The default keeps everything.** Unless an operator sets a policy, nothing is ever purged. That
is permanent archival in the live world. Three different things can happen to a record:

| | The game shows it | Still in the live world | Still in backups taken before |
|---|---|---|---|
| **Soft deletion** (deleting a pose) | no, except struck through to its owner in the portal | yes | yes |
| **Archival** (a purge with `SHARPMUSH_HISTORY_ARCHIVE_PATH` set) | no | no. It is in the archive's JSON lines. | yes |
| **Physical removal** (a purge) | no | no. The rows, and every index entry pointing at them, are deleted. | yes |

A purge frees pages inside the file for reuse. It does not shrink the file (see
[Disk capacity](#disk-capacity)).

| Setting on `sharpmush-server` | Default | What it does |
|---|---|---|
| `SHARPMUSH_HISTORY_WIKI_KEEP` | unset | Keep at least this many of the newest revisions of each page, and of each translation. |
| `SHARPMUSH_HISTORY_WIKI_MAX_AGE` | unset | Purge revisions older than this, for example `365d`. |
| `SHARPMUSH_HISTORY_SCENE_EDITS_KEEP` | unset | Keep at least this many of the newest versions of each pose. |
| `SHARPMUSH_HISTORY_SCENE_EDITS_MAX_AGE` | unset | Purge pose versions older than this. |
| `SHARPMUSH_HISTORY_SCENE_DELETED_MAX_AGE` | unset | Purge a deleted pose (its content and all its versions) once it has been deleted this long. |
| `SHARPMUSH_HISTORY_AUDIT_MAX_AGE` | unset | Purge audit log entries older than this. The audit log takes no `_KEEP`. |
| `SHARPMUSH_HISTORY_ROLLS_MAX_AGE` | unset | Purge recorded rolls (`@roll`, roll() with `record`) older than this. A purged roll's number is never reused. Rolls take no `_KEEP`. |
| `SHARPMUSH_HISTORY_ACTIVITY_MAX_AGE` | unset | Purge the activity counts behind activity() and +health (poses per character, room and day) for days older than this. Each character's and room's last pose is kept. Activity takes no `_KEEP`. |
| `SHARPMUSH_HISTORY_INTERVAL` | unset, so no scheduled pass | How often a pass runs, for example `1d`. `@storage/purge` runs one at any time. |
| `SHARPMUSH_HISTORY_BATCH` | `256` | The most records one write transaction deletes. |
| `SHARPMUSH_HISTORY_ARCHIVE_PATH` | unset, so no archive | Purged records are appended here as `<kind>-<date>.jsonl`, and flushed to disk, before they are deleted. |

When a kind has both a count and an age set, a version is purged only when it is outside the newest
*N* **and** older than the age. An unreadable setting is logged and treated as unset, so a typo keeps
more, never less. A purge never removes:

- the revision a wiki page or translation shows now.
- anything on a protected wiki page.
- the version a pose shows now, or any version after it that `redo` can still reach.

Undo stops at the oldest version that survives. A wiki rollback can only go back to a revision that
survives. Revision and version numbers are never reused, because the next one is numbered from the
page or pose, not from what is left of its history.

A pass reads in bounded slices and deletes each slice in its own write transaction, so the game's own
writes go between them. Each candidate is checked again inside the write, so an edit or undo made in
the meantime is respected. If an archive cannot be written, the pass stops for that kind before
anything unarchived is deleted.

**Mail** has no retention policy. A message stays until its recipient deletes and purges it.
`mail_limit` (and a player's `MAILQUOTA`) limits the folder new mail arrives in. It is a per-folder
admission check, not a ceiling on everything a player stores: mail filed into other folders does not
count toward it.

## Updating

Every world records the format it was last written in. A server opens its own format and every older
one, upgrading as it starts; it refuses a world written by a newer server and names both formats in
the log. Rolling an image back after an upgrade that moved the format therefore stops at startup. Run
the newer image again, or put back the copy taken before the upgrade: see
[Going back after an update](#going-back-after-an-update).

How a game gets new versions depends on the tag it follows (`SHARPMUSH_IMAGE_TAG`):

| The game follows | Updates |
|---|---|
| `latest` or a release | An administrator installs them from the portal. See [Updating from the portal](#updating-from-the-portal). |
| `dev` | Watchtower installs each new build of the game server and the renderer within 5 minutes. |

`SHARPMUSH_WATCHTOWER` in `.env` changes this: `1` turns Watchtower on and `0` turns it off. Run
`docker compose up -d` with your usual files after changing it. When it is not set, Watchtower is off in
`docker-compose.prod.yml`, which follows `latest`, and on in `docker-compose.cloudflare.yml`, which
follows `dev`. If you set `SHARPMUSH_IMAGE_TAG` to `latest` or a release in the Cloudflare stack, set
`SHARPMUSH_WATCHTOWER=0` too. The one-click installer asks, and writes the setting itself.

Watchtower never replaces the socket server, because that disconnects every player. Update it from the
portal soon after the others: a renderer and a socket server from different versions can disagree about
what a client supports.

To run images built from your checkout, use `docker compose -f docker-compose.prod.yml up -d --build`,
and the same command after each `git pull`. It recreates the socket server, which disconnects players.
Leave Watchtower off, because it would replace your images with the published ones. The portal refuses
to do that.

The rest of this section describes the Cloudflare stack on `dev`.

**On `dev`, the Cloudflare stack updates itself.** Every merge to `main` runs the full test suite and then
publishes changed images to Docker Hub (`.github/workflows/docker-dev.yml`):
`sharpmush/sharpmush-server:dev` for the engine, `sharpmush/sharpmush-renderer:dev`
for the renderer, and `sharpmush/sharpmush-socketserver:dev` for the socket owner. The
`watchtower` service polls every 5 minutes and recreates the **engine and renderer** when their
image tags change, pruning superseded images. Both of those updates keep live telnet and
WebSocket connections open — players get a restart notice and carry on.

The **socket owner is not auto-updated**: it holds every client's kernel socket, so recreating it
disconnects everyone. Pull it deliberately, when you are willing to drop players:

```bash
docker compose -f docker-compose.cloudflare.yml pull socketserver
docker compose -f docker-compose.cloudflare.yml up -d socketserver
```

Nothing on the box ever builds, and no inbound access is required. There is no separate client
image — the Blazor WASM portal is baked into the server image at build time, together with its
static-assets endpoints manifest, from which the server takes each file's caching and compression
headers (fingerprinted files are cached as immutable, `index.html` is always revalidated).

To update the *other* services (nats, cloudflared, backup — deliberately outside watchtower's
label scope) or to force an immediate app update instead of waiting for the poll:

```bash
git pull
docker compose -f docker-compose.cloudflare.yml pull
docker compose -f docker-compose.cloudflare.yml up -d
```

The `app-data` volume persists across updates, so the world is untouched. Database migrations
are recorded in the database and re-applied only when new, so unattended restarts are safe.

### Going back after an update

The world is copied into `pre-update/<timestamp>` under the backup path at two moments:

- before an update from the portal that replaces the game server. If the copy fails, nothing is updated.
- before a new game server converts the world to a newer format, unless there is a copy from the last hour in
  the same format. This covers updates by Watchtower or by hand. If this copy fails, the log says so and the server starts all the same.

`@backup/list` shows these copies. To go back to one, you lose whatever happened in the game after it was taken. A copy
holds the world only: an installed plugin's folder is not in it. In `.env`, set `SHARPMUSH_IMAGE_TAG` to the release you ran
before, such as `1.4.2`. Use every `-f` option you normally use in each command below: a file you leave out, such as
`docker-compose.telnet-tls.yml`, takes what it adds out of the game. If the game does not start, this lists the copies:

```bash
docker compose -f docker-compose.prod.yml run --rm --no-deps --entrypoint sh sharpmush-server -c '
  ls "${SHARPMUSH_BACKUP_PATH:-data/backup}/pre-update"'
```

Then run these commands, with the copy's timestamp:

```bash
docker compose -f docker-compose.prod.yml stop &&
docker compose -f docker-compose.prod.yml run --rm --no-deps --entrypoint sh sharpmush-server -c '
  set -eu
  cd /app
  data=/app/data
  copy="${SHARPMUSH_BACKUP_PATH:-data/backup}/pre-update/REPLACE_WITH_SELECTED_TIMESTAMP"
  if [ ! -f "$copy/data.mdb" ]; then
    echo "That copy has no data.mdb; nothing was changed." >&2
    exit 1
  fi
  if [ -e "$data/lightning.after-update" ]; then
    echo "$data/lightning.after-update is in the way; move or delete it first. Nothing was changed." >&2
    exit 1
  fi
  rm -rf "$data/lightning.restoring"
  cp -a "$copy" "$data/lightning.restoring"
  mv "$data/lightning" "$data/lightning.after-update"
  mv "$data/lightning.restoring" "$data/lightning" || {
    mv "$data/lightning.after-update" "$data/lightning"
    exit 1
  }' &&
docker compose -f docker-compose.prod.yml up -d
```

They stop every service, so that neither the update agent nor Watchtower starts the server during the restore. If a command
fails, for example because the disk is full, the world you had is still in place: fix the cause and run them again. To keep
that world instead, set `SHARPMUSH_IMAGE_TAG` back to what it was, because an older server refuses a world in a newer
format, and start the game with `up -d`.

The world you left stays in `lightning.after-update` until you delete it.

### Updating from the portal

Admin > Server > Updates (`server.admin`) lists the renderer, the game server and the socket server
with the version each runs and whether the image tag it follows has moved on Docker Hub. It can
update one of them, all three, or move all three to another release. An update runs the renderer
first, then the game server, then the socket server. Before the socket server is replaced, players
get a broadcast and a warning period you choose (none, 1, 5, 10 or 30 minutes), because replacing it
drops every connection. Each update is recorded in the audit log as `server.update`.

The work is done by the update agent, a small container that holds the Docker socket so
`sharpmush-server` never does. It polls the server over the Compose network, with a token the two share; the server answers 404 to a poll that came through a proxy, so the endpoint is not
reachable from outside. The agent runs `docker compose pull` for every service first, then
`docker compose up -d --no-deps <service>` for each in turn, with the same Compose files the stack was
started with. A failed pull replaces nothing. After each replacement it waits, up to
`UPDATE_AGENT_READY_SECONDS` (default 600), for that component to run again with its image's
healthcheck passing and, for the game server and the socket server, `/ready` answering. If one does
not, the update stops there, so a broken renderer or game server never takes the socket server with it. It accepts only those three services, and
only release tags (`1.2.3`, `1.2.3-rc.1`), `latest` or `dev`. Moving to another release rewrites
`SHARPMUSH_IMAGE_TAG` in `.env` (put back if the pull fails), so the Compose files must take their tag
from that variable, as every supplied file does. Only newer releases are offered: an older game server
refuses a world a newer one wrote, so a move never goes back, and a game on `dev` stays on `dev`.

Every stack here and every one-click install runs the agent, with nothing to set. When it first starts,
it writes a random token to a volume that only it and the server have. `SHARPMUSH_UPDATE_AGENT_TOKEN` in
`.env`, from 32 to 512 characters, is used instead when it is set.

A component that already runs the newest image is not restarted. Two releases can have the same renderer or the same
socket server. An update disconnects nobody when the socket server is the same. Players who were warned are told that they
stay connected. After such a move, the container still has the tag it was started from, so the next
`docker compose up -d` you run by hand recreates it. For the socket server, that disconnects players.

The agent refuses to replace a component that was built on this host with the published image of the same
tag, which may be older.

To run without the agent, and so without a container that has access to Docker on this host, set
`SHARPMUSH_UPDATE_AGENT=0` in `.env` and run `docker compose up -d` with your usual files.

The agent's image, `sharpmush/sharpmush-update-agent`, follows `SHARPMUSH_IMAGE_TAG` like the other
SharpMUSH images. The agent does not replace itself. Watchtower replaces it where it is on. Elsewhere the
Updates panel says when a newer one is out, and `docker compose pull update-agent` and
`docker compose up -d --no-deps update-agent`, with your usual files, install it. An older agent keeps working
with a newer game server; if one day it cannot, the panel says that it is too old.

Anything that can use the agent's token can ask for these updates, so keep
`.env` readable by root only. Hosts without Docker Compose (Fly.io, Railway, the all-in-one image
under `docker run`, a bare `dotnet` install) show the panel without the agent; update them as their
own guides describe.

## Updates and live connections

See [Connections during deployment](connection-updates.md) for lifecycle notices, PR deployment-impact checks, stop grace, session recovery limits and rollout options.

## Editor and MCP analysis

Follow [Set up editor and AI analysis](analysis-tools.md) for the optional Compose overlay, secure desktop editor configuration, curl smoke requests and troubleshooting. An entry in `.env` is not automatically forwarded to the server.

### Manage remote backups in the website

The optional `docker-compose.remote-backups.yml` overlay replaces the cron entrypoint (`BACKUP_CRON`) on
**the existing `backup` service** with a narrowly scoped SharpMUSH worker. Do not run a second
cron container against the same configuration. Without this overlay, the stacks run `BACKUP_CRON`
from `.env` and do not report remote results.

1. Before you add the overlay, create the repository once with
   `docker compose -f docker-compose.prod.yml run --rm backup snapshots`, and save the password separately. Managed jobs never initialize repositories, prune snapshots or restore data.
2. Add `SHARPMUSH_BACKUP_AGENT_TOKEN` to `deploy/.env`, generated with `openssl rand -hex 32`.
   This deployment token permits only claiming backup jobs and posting receipts; keep it private.
3. Include `-f docker-compose.remote-backups.yml` after your base production compose file and any
   other overlays, with `--profile backup up -d --build`. This requires a deployment/restart.
4. Open **Administration → Remote backups** (`/admin/backups`, `server.admin` permission).
   Enter the repository, encryption password and storage account credentials from `.env`, choose the interval in hours (1–8760), and enable managed scheduling. Those
   repository settings are then managed in the website; the worker ignores inherited
   `RESTIC_*`, `B2_*` and cron settings. Its subprocess environment is explicitly constructed.

Supported repositories are `b2:bucket:path`, `s3:https://host/bucket`, and
`rest:https://host/repository`. Put storage credentials into the separate account fields; userinfo,
queries, fragments, HTTP, local paths, SFTP and helper commands are rejected. The account fields
mean B2 account ID/key, AWS access key ID/secret, or REST username/password. Blank credential
fields preserve the existing secret. To switch to an anonymous backend, explicitly select the account ID/key clear checkboxes and save; queued jobs keep their pinned credentials. Environment/file overrides must be removed by the operator before the website can clear them. Configured secrets use the server's encrypted secret store;
ordinary status reads return only whether they are configured. Keep the Data Protection key ring
with your disaster recovery materials. A queued job pins an encrypted credential/configuration
snapshot, so changing a repository affects only later jobs.

**Back up now** queues a fresh provider-safe hot copy. That copy lives under
`data/backup.remote-jobs/<job-id>/`, outside ordinary local backup retention. The worker snapshots
only that completed world plus the fixed wiki assets, Data Protection keys and installed plugins;
it never reads live LMDB. The worker mount stays read-only. A job succeeds only after Restic exits
zero and emits a full snapshot ID. Exit 3 is a partial backup and is shown as failed. Each run records
whether it was manual or scheduled. A successful local copy alone never advances remote success.

The page refreshes history and agent health every ten seconds. A missing agent is visible after
two minutes. A running job whose two-hour lease expires becomes **unknown** and keeps its local
copy, blocking another job until the owning worker reconciles it. Worker state must persist in the
`backup-agent-state` volume. An interrupted worker without a durable exit receipt reports an
**unconfirmed** result, even if a tagged Restic snapshot exists, because partial snapshots also
exist. It never reruns that upload automatically. The worker's inherited process lock prevents a
restarted agent from reconciling or deleting a copy while an old Restic child still reads it.
Definite exit receipts permit staging cleanup; lost worker state requires operator investigation
rather than automatically deleting a potentially active copy. Failed/interrupted preparation may
leave a job directory for operator inspection. History retains the latest 50 runs, plus unresolved abandoned jobs. The last-success timestamp persists independently of history retention.

No raw Restic logs are sent to the portal. Results include stable error codes and the process exit
code; inspect repository access and storage credentials on authentication or connectivity failures.
The agent token is accepted only on `/api/backup-agent/claim`, `/heartbeat` and `/receipt`, not on admin routes.
The shipped overlay uses the private compose network; use HTTPS for an agent hosted elsewhere.

If the worker-state volume or its identity is lost, investigate the old process and remote repository,
then use **Abandon unknown job and retain its copy** on the website. This audited admin action
unblocks scheduling without deleting the uncertain copy. A late authenticated receipt still records
its actual outcome and safely cleans its owned copy; abandoned unresolved jobs are retained beyond
the ordinary 50-run display history so late receipts remain valid.

The worker interprets [Restic JSON summaries and exit codes](https://restic.readthedocs.io/en/stable/075_scripting.html). Known failure codes distinguish missing repositories (10), repository locks (11), rejected passwords (12), partial source reads (3), cancellation (130), and worker timeout/interruption.

An interrupted preparation directory belongs to the failed job ID under `data/backup.remote-jobs/`. It can consume a full world copy beyond local retention. Before removing such a directory, verify the job never received a worker claim and the old server copy process has stopped; remove only that job directory. Never infer process completion from lease expiry alone.

Managed uploads require the configured Data Protection key ring (mapped by default to `/data/lightning.dataprotection-keys`) to exist as a directory; a missing key ring fails with `required-key-ring-missing` before Restic starts, because world ciphertext without its keys cannot be restored. Absent default wiki/plugin directories remain optional; configured or previously present directories are required. Transient preparation-result persistence failures retry the existing completed copy on a later coordinator tick without invoking the provider again.

#### Configured paths and read-only worker mappings

Managed jobs carry the server's actual installed-plugin, wiki-asset and Data Protection paths, pinned in the
encrypted job profile. The hot-copy path comes from the configured `SHARPMUSH_BACKUP_PATH` plus
`.remote-jobs/<job-id>/<completed-copy>`. Changing those paths on the server does not grant the
worker access to another directory: declare exact source-to-mount mappings in deployment configuration.
The website cannot change these mappings or supply arbitrary filesystem sources.

| Purpose | Server source-root variable | Read-only worker mount-root variable | Defaults |
|---|---|---|---|
| Completed world copies | `BACKUP_AGENT_COPY_SOURCE_ROOT` | `BACKUP_AGENT_COPY_MOUNT_ROOT` | `/app/data/backup.remote-jobs` → `/data/backup.remote-jobs` |
| Installed plugins | `BACKUP_AGENT_PLUGIN_SOURCE_ROOT` | `BACKUP_AGENT_PLUGIN_MOUNT_ROOT` | `/app/data/lightning.plugins` → `/data/lightning.plugins` |
| Data Protection keys | `BACKUP_AGENT_KEYS_SOURCE_ROOT` | `BACKUP_AGENT_KEYS_MOUNT_ROOT` | `/app/data/lightning.dataprotection-keys` → `/data/lightning.dataprotection-keys` |
| Wiki assets (`Wiki:AssetRoot`) | `BACKUP_AGENT_WIKI_SOURCE_ROOT` | `BACKUP_AGENT_WIKI_MOUNT_ROOT` | `/app/data/wiki-assets` → `/data/wiki-assets` |

For example, with `SHARPMUSH_BACKUP_PATH=/app/data/snapshots`, set the copy source root to
`/app/data/snapshots.remote-jobs` and its mount root to `/data/snapshots.remote-jobs`. The existing
read-only `app-data:/data:ro` mount already covers that directory. A plugin override at
`/app/data/managed-plugins` similarly maps to `/data/managed-plugins`; the worker includes that
actual directory rather than the default plugin folder.

For sources on separate volumes, append
[`docker-compose.remote-backups.paths.example.yml`](docker-compose.remote-backups.paths.example.yml)
after the base stack and managed-backup overlay. It declares server mounts at `/srv/backups`,
`/srv/plugins`, `/srv/wiki-assets` and `/srv/key-ring`, and mounts the same volumes read-only in the worker under
`/readonly`. Prepare the existing data and normal server write permissions before adopting those
paths; this example performs no migration. Preserve the existing key ring when moving it.

Mappings require exact server roots, absolute paths without traversal, and worker roots inside
explicitly declared read-only mounts. A world source additionally requires the current job ID and
one completed-copy directory; symlink escapes are rejected. Drain pending jobs or keep their old
mapped roots mounted when changing deployment paths, because jobs retain their pinned source paths.

`copy-root-unmapped`, `plugin-root-unmapped`, `wiki-root-unmapped` or `key-ring-root-unmapped` means the server path and
its deployment mapping differ: correct the matching source root and read-only mount root before
requesting another job. `configured-plugin-directory-missing` and `configured-wiki-directory-missing`
mean an explicitly configured directory, or one present when the job was queued, is absent from the worker mount.
Fix the mount or restore that directory; the worker never silently skips it. An absent default
plugin/wiki directory that was absent at queue time remains optional. Missing keys
remain a hard failure. `backup-source-path-escape` rejects traversal or symlink mappings;
`local-copy-missing` means the completed copy's `data.mdb` is unavailable in the declared mount.
