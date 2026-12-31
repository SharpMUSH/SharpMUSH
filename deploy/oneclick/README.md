# One-click SharpMUSH servers

These files give a new server owner a running game without editing a compose file. They all end in
the same installer, `install.sh`, which runs the stack in `compose.yml` from published images.

| Launcher | What the owner does | Files |
|---|---|---|
| Any VPS | Pastes `cloud-init.yaml` into the provider's user-data box, or runs the installer over SSH | `cloud-init.yaml`, `install.sh` |
| Akamai / Linode | Deploys the public StackScript and fills in its form | `linode-stackscript.sh` |
| DigitalOcean | Creates a Droplet from the 1-Click image | `digitalocean/` |
| Fly.io | Runs `deploy/fly/launch.sh <app>`, which needs no checkout | `../fly/` (see its README) |
| Railway | Deploys the template | `../railway/` (see its README) |

Over SSH:

```bash
curl -fsSL https://get.sharpmush.com | sudo bash
```

`get.sharpmush.com` is a Cloudflare redirect to `install.sh` on `main`; a web browser is sent to the
install guide instead. `https://get.sharpmush.com/install.sh` is always the script, to read before
running it. The script can also be fetched straight from GitHub, at
`https://raw.githubusercontent.com/SharpMUSH/SharpMUSH/main/deploy/oneclick/install.sh`.

It needs Ubuntu 24.04 or later, or Debian 12, with 2 GB of memory (4 GB is comfortable).

`install.sh install --ask` asks for the domain and the Cloudflare tokens first. With an API token, the
installer checks it reaches the zone, its DNS and the account's tunnels before it prepares the stack (installing curl, jq and CA certificates first if needed),
and says which permission is missing when it cannot. A read-only permission passes that check and is
refused at the first change.

With an API token the installer automatically manages only the tunnel named
`sharpmush-<domain>-<machine id>`. An existing tunnel token must name that tunnel, and its ingress
must already match this domain and `http://caddy:80` with the 404 fallback. Existing ingress is never
rewritten. A legacy/shared token or a changed domain stops automatic setup before tunnel or DNS
writes; omit the API token to use a manually managed tunnel unchanged, or clear the tunnel token to
select the new machine/domain tunnel. Do not copy machine IDs between servers: a matching name is
an installation convention, not proof that no other connector uses the tunnel.

After moving the domain, the previous tunnel may still serve other hostnames or routes. Check its
remaining uses and DNS propagation before stopping connectors or deleting it.

## What the installer does

1. Installs Docker (from get.docker.com), `jq` and `ufw`, and allows SSH, 80, 443, 4201 and 4203
   through the firewall.
2. Writes the stack to `/opt/sharpmush`: `compose.yml`, `Caddyfile`, `nats.conf`, and `.env` from the
   answers. It also installs `sharpmush.service`, which brings the stack up on boot.
3. Picks the web front door:
   - **Let's Encrypt** (the default). Caddy takes 80/443 for `SHARPMUSH_DOMAIN`. Point the domain's
     A record at the server first. With no domain, the game uses `<ip>.sslip.io`, which needs no DNS.
     sslip.io is not on the Public Suffix List, so every sslip.io user shares one Let's Encrypt
     limit and a certificate can be refused when it is busy. Give a domain when you have one.
   - **Cloudflare Tunnel.** Give `CLOUDFLARE_API_TOKEN` with the domain, and the installer creates
     the tunnel, routes the domain to it and adds a DNS-only `telnet.<domain>` record for the
     server's address. The token needs Account > Cloudflare Tunnel > Edit, Zone > DNS > Edit and
     Zone > Zone > Read, is used once and is not stored. An existing tunnel works too: give
     `CLOUDFLARE_TUNNEL_TOKEN` and point the tunnel's public hostname at `http://caddy:80`. In this
     mode nothing web-facing is published on the server.
4. Arms the first-boot guard (below), starts the stack, waits for the game (and, behind a tunnel,
   cloudflared's first connection) to answer, and prints the addresses and the setup link. The same
   text is shown at every SSH login while the guard holds.
5. Prints a note for anything left to the owner: SSH that still accepts passwords, a reboot the
   system wants, or a tunnel the domain pointed at before this run. Verify its remaining uses before
   stopping connectors or deleting it.

Server and connection server metrics (`/metrics` on 9092 and 9091) are published on the host's
loopback only. Scrape them from the host, or from elsewhere through
`ssh -N -L 19092:127.0.0.1:9092 -L 19091:127.0.0.1:9091 root@<server>`.

Updates: an administrator installs them from the portal (Admin > Server > Updates), one component at a
time or all at once, or moves the game to another release. The `update-agent` container
does that work: it holds the Docker socket, polls the server with the `SHARPMUSH_UPDATE_AGENT_TOKEN`
the installer writes to `.env`, and only replaces those three components. Its image,
`sharpmush/sharpmush-update-agent`, follows the same tag as the others.

`SHARPMUSH_WATCHTOWER=yes` also installs new versions of the game server, the renderer and the agent by
itself, within 5 minutes of their release; `no` turns that off. It is off for a game that follows
releases and on for one that follows `dev`, unless you answer. `sharpmush-configure` asks. Watchtower
never replaces the socket server, because that disconnects every player: update it from the portal soon
after the others. A reboot fetches new images only where Watchtower is on.

To add the agent to an install from before it existed, run the `curl … | sudo bash` line
above again: it writes the new stack files and keeps every earlier answer. `sharpmush-configure` alone
runs the box's own older copy of the script and does not.

Run `sharpmush-configure` later to change the domain or the Cloudflare settings. It asks each
question again, with the current answer in brackets. `install.sh` lists every variable it reads.

## TLS telnet

MU\* clients that speak TLS connect on 4203; plain telnet stays on 4201. The certificate is the one
Caddy keeps for the telnet name, copied by the `telnet-tls` service to where the socket server reads
it, and a renewed certificate is served from the next connection on, so renewing drops nobody.

- **Let's Encrypt mode:** the telnet name is the domain (or `SHARPMUSH_TELNET_HOST` when given).
- **Cloudflare Tunnel mode:** the domain points at Cloudflare, so the name is the DNS-only
  `telnet.<domain>` record the API token creates. Caddy fetches its certificate over 443, which is
  published for that and for telnet over WebSocket. With only a tunnel token and no
  `SHARPMUSH_TELNET_HOST`, there is no name and 4203 refuses every connection.

## Telnet over WebSocket

MU\* clients that speak the mudstandards.org WebSocket subprotocols connect to `wss://<domain>/telnet`. When the
telnet name differs from the domain, `wss://<telnet name>/` works too, on any path but `/health`. Both reach the
socket server's `/telnet` endpoint, and the player is an ordinary telnet connection from there on.

## The first-boot guard

A new server is on a public address within minutes, and `/setup` gives the admin account to
whoever reaches it first. Until the owner finishes `/setup`:

- the portal answers only a browser that opened the setup link
  (`https://<domain>/?setup_code=<code>`, which sets a cookie). Everyone else gets a 403 page.
  `/health` stays open for health checks.
- telnet (4201 and 4203) is published on `127.0.0.1` only, and telnet over WebSocket gets the same
  403 as the portal.

`sharpmush-guard.timer` asks the game every 15 seconds whether setup is finished. When it is, the
guard clears `guard/guard.caddy`, reloads Caddy, publishes telnet on every address and turns the
timer off. `SHARPMUSH_GUARD=off` skips the guard.

## Testing a launcher

- **cloud-init.** Create an Ubuntu 24.04 server with 2 GB or more and paste `cloud-init.yaml` as
  user data. To test a branch, set `SHARPMUSH_SOURCE_REF` to it. The install log is
  `/var/log/sharpmush-install.log`.
- **Linode.** In Cloud Manager, StackScripts > Create StackScript. Paste `linode-stackscript.sh` and
  choose Ubuntu 24.04 and Debian 12. Deploy it to a Shared 4 GB Linode, with the installer version
  field set to the branch under test. The log is `/var/log/stackscript.log`.
- **DigitalOcean.** `packer init deploy/oneclick/digitalocean` then
  `DIGITALOCEAN_TOKEN=... packer build deploy/oneclick/digitalocean`. Create a Droplet from the
  snapshot it leaves under Images > Snapshots. SSH refuses root until the first boot has started the
  game (about a minute). The first login shows the setup link and offers to set a domain. The
  first-boot log is `/var/log/sharpmush-firstboot.log`.

## Publishing

- **Linode.** Make the StackScript public; its page is the "Deploy" link. A Marketplace listing
  starts with Akamai's partner registration form and a review of the StackScript on GitHub.
- **DigitalOcean.** Submit the snapshot in the Marketplace Vendor Portal. Name 4 GB as the
  recommended size (2 GB works). The build already runs DigitalOcean's `90-cleanup.sh` and
  `99-img-check.sh`. Rebuild and resubmit for each release.
- **Image tag.** A new game runs the tag `install.sh` names (`DEFAULT_IMAGE_TAG`), and keeps it
  when the installer or `sharpmush-configure` runs again. `SHARPMUSH_IMAGE_TAG` (the Packer variable
  `image_tag`) picks another. A game installed before the first release runs `dev`; to follow
  releases, run `sudo env SHARPMUSH_IMAGE_TAG=latest sharpmush-configure` on it. That replaces the
  SharpMUSH containers, so connected players have to reconnect.

