# SharpMUSH on Railway

Railway runs a game as three services, one per image: the edge (`sharpmush/sharpmush-edge`, built
from `deploy/fly/Dockerfile`; Caddy, NATS and the connection server), the game server
(`sharpmush/sharpmush-server`) and the renderer (`sharpmush/sharpmush-renderer`). The edge holds
every player's socket, so updating the server or the renderer drops nobody. A Railway template
turns the settings below into a **Deploy on Railway** button; Railway templates are made in a
Railway account's template composer, not from a file in this repository. The published one:

[![Deploy on Railway](https://railway.com/button.svg)](https://railway.com/deploy/sharpmush-dev?referralCode=fcp2a2&utm_medium=integration&utm_source=button&utm_campaign=generic)

## Template settings

Three services in one project, each from its Docker image at the tag named below, with automatic
image updates off. They reach each other on the project's private network, under the names Railway
gives them (`<service>.railway.internal`); the `${{...}}` values below are Railway reference
variables and fill those names in.

`edge`, from `sharpmush/sharpmush-edge:latest`, the only public service:

| Setting | Value |
|---|---|
| Variable `PORT` | `8000` |
| Variable `SHARPMUSH_TRUSTED_PROXIES` | `0.0.0.0/0 ::/0` |
| Variable `SHARPMUSH_SERVER_ADDRESS` | `${{server.RAILWAY_PRIVATE_DOMAIN}}:8080` |
| Variable `Rendering__Address` | `http://${{renderer.RAILWAY_PRIVATE_DOMAIN}}:5100` |
| Volume | mounted at `/data` (NATS's store, the setup guard's state) |
| Public networking | a generated domain, port `8000` |
| TCP proxy | port `4201` |
| Healthcheck path | none |

`server`, from `sharpmush/sharpmush-server:latest`, with the world:

| Setting | Value |
|---|---|
| Variable `NATS_URL` | `nats://${{edge.RAILWAY_PRIVATE_DOMAIN}}:4222` |
| Variable `ForwardedHeaders__KnownNetworks__0` | `0.0.0.0/0` |
| Variable `ForwardedHeaders__KnownNetworks__1` | `::/0` |
| Variable `SHARPMUSH_LIGHTNING_PATH` | `/data/lightning` |
| Variable `SHARPMUSH_LIGHTNING_SYNC` | `periodic` |
| Variable `SHARPMUSH_BACKUP_PATH` | `/data/backup` |
| Variable `SHARPMUSH_BACKUP_INTERVAL` | `6h` |
| Variable `SHARPMUSH_BACKUP_KEEP` | `2` |
| Variable `Wiki__AssetRoot` | `/data/wiki-assets` |
| Volume | mounted at `/data` |
| Public networking | none |

`renderer`, from `sharpmush/sharpmush-renderer:latest`:

| Setting | Value |
|---|---|
| Variable `Rendering__Address` | `http://${{RAILWAY_PRIVATE_DOMAIN}}:5100` |
| Public networking | none |

`SHARPMUSH_TRUSTED_PROXIES` lets Caddy believe Railway's edge about the visitor's address and that
the visit came over HTTPS. Port 8000 is reachable only through that edge, so trusting every source
trusts only Railway. The server trusts forwarded headers from any address for the same reason: only
the edge reaches it, from a private address that changes with each deploy. The server and the
renderer get no public networking: NATS, the server and the renderer ask for no credentials, and
Railway's private network reaches only this project.

The edge has no healthcheck. Railway gives a service its private name only once a deployment
passes its healthcheck, and the edge's `/health` answers from the server, which cannot start until
it reaches NATS at the edge's private name. With one set, neither comes up.

The setup link in the edge's deploy log uses the generated domain (`RAILWAY_PUBLIC_DOMAIN`), and the
log names the TCP proxy's host and port (`RAILWAY_TCP_PROXY_DOMAIN`, `RAILWAY_TCP_PROXY_PORT`).
Players connect there. Railway picks both, for example `shortline.proxy.rlwy.net` port `31457`.
Set the game's `port` to that port (`@config/set port=31457`, or Net settings in the portal), and
`HOSTNAME` on the portal's MSSP page to that host, so MUD crawlers and directories are told where players
connect rather than the web domain and the port inside Railway.

## Updates

Leave Railway's automatic image updates off. When a service's settings show an update for the
image, take an `@backup`, then apply it:

- `server` and `renderer`: apply whenever. Players stay connected through the restart.
- `edge`: every update drops everyone connected, so announce a time first.
