#!/bin/bash
# Starts SharpMUSH's processes in one container and stops the container when any of them dies, so
# the host restarts it. Everything the game keeps is under /data (the volume).
#
# SHARPMUSH_ROLE picks which of them this container runs (each image sets its own):
#   all   everything, the renderer on a Unix socket (sharpmush-allinone)
#   edge  Caddy, NATS and the connection server: every player's socket (sharpmush-edge). Updating it
#         drops them. The sharpmush-server and sharpmush-renderer images run beside it on the host's
#         private network: the edge reaches the server at SHARPMUSH_SERVER_ADDRESS (host:port) and
#         the renderer at Rendering__Address. Nothing but the edge may be public: NATS, the server
#         and the renderer ask for no credentials.
#
# Until the owner finishes /setup, the portal answers only a browser that opened the setup link
# printed in the log, and telnet listens on an inside port only. Set SHARPMUSH_GUARD=off to skip that.
set -euo pipefail

ROLE=${SHARPMUSH_ROLE:-all}
case "$ROLE" in
	all | edge) ;;
	*) echo "sharpmush-start: SHARPMUSH_ROLE must be all or edge, not $ROLE" >&2; exit 1 ;;
esac

DATA=/data
STATE=$DATA/state
# Fly names the app; Railway names the domain it generated for the service.
DOMAIN=${SHARPMUSH_DOMAIN:-${FLY_APP_NAME:+$FLY_APP_NAME.fly.dev}}
DOMAIN=${DOMAIN:-${RAILWAY_PUBLIC_DOMAIN:-}}
DOMAIN=${DOMAIN:-localhost:8000}
DOMAIN=${DOMAIN#*://}
DOMAIN=${DOMAIN%%/*}
# Who ends TLS. On Fly and Railway the host's proxy does, in front of :8000, and the game is at
# https://<domain>. Otherwise players reach :8000 directly:
#   at localhost: plain HTTP, which browsers treat as secure, so no certificate warning;
#   at an IP address, or any name given with a port (e.g. 192.168.1.10:8000): Caddy serves :8000
#   with a certificate from its own CA, since the portal runs only in a secure context. Browsers warn
#   once, as the CA is not one they trust.
# SHARPMUSH_TLS=internal or off overrides the guess.
case "$DOMAIN" in
	'['*']:'*) host=${DOMAIN%:*} port=${DOMAIN##*:} ;;
	*:*:* | '['*']') host=$DOMAIN port= ;; # an IPv6 address with no port
	*:*) host=${DOMAIN%:*} port=${DOMAIN##*:} ;;
	*) host=$DOMAIN port= ;;
esac
host=${host#[}
host=${host%]}
case "$host" in
	localhost | *.localhost | 127.* | ::1) TLS=off SCHEME=http ;;
	"${FLY_APP_NAME:-}.fly.dev" | "${RAILWAY_PUBLIC_DOMAIN:-}") TLS=off SCHEME=https ;; # the host's proxy
	*:* | *[0-9]) TLS=internal SCHEME=https ;; # an IP address: nothing in front names it
	*) TLS=${port:+internal} SCHEME=https ;;
esac
TLS=${SHARPMUSH_TLS:-${TLS:-off}}
case "$TLS" in
	internal)
		SCHEME=https
		# localhost too, so the machine running the game can still open it there.
		case "$host" in *:*) SHARPMUSH_SITE="https://[$host]:8000" ;; *) SHARPMUSH_SITE="https://$host:8000" ;; esac
		[ "$host" = localhost ] || SHARPMUSH_SITE="$SHARPMUSH_SITE, https://localhost:8000"
		;;
	off) SHARPMUSH_SITE=:8000 ;;
	*) echo "sharpmush-start: SHARPMUSH_TLS must be internal or off, not $TLS" >&2; exit 1 ;;
esac
if [ "$SCHEME" = https ]; then SECURE_COOKIE='; Secure'; else SECURE_COOKIE=; fi
# A browser sends no server name for an IP address; Caddy answers it with this one's certificate.
export SHARPMUSH_SITE SHARPMUSH_DEFAULT_SNI=$host
GUARD_PORT=14201
export SHARPMUSH_SERVER_ADDRESS=${SHARPMUSH_SERVER_ADDRESS:-127.0.0.1:8080}

# setpriv keeps root's environment, so HOME would still name /root and Git (package remotes) would
# fail to read /root/.gitconfig. Every process run as app gets app's own HOME.
APP_HOME=$(getent passwd app | cut -d: -f6)
APP=(setpriv --reuid=app --regid=app --init-groups env HOME="${APP_HOME:-/home/app}" USER=app LOGNAME=app)
as_app() { "${APP[@]}" "$@"; }
# In the background: exec, so the recorded pid is the process itself and a TERM reaches it.
as_app_bg() { exec "${APP[@]}" "$@"; }

mkdir -p "$STATE/guard" "$STATE/tls" /run/sharpmush
chown app:app "$DATA" "$STATE" "$STATE/guard" "$STATE/tls" /run/sharpmush
if [ "$TLS" = internal ]; then
	printf 'tls internal\n' > "$STATE/tls/tls.caddy"
else
	echo "# TLS ends in front of Caddy, or the game is on localhost." > "$STATE/tls/tls.caddy"
fi
for dir in nats caddy; do mkdir -p "$DATA/$dir" && chown app:app "$DATA/$dir"; done

# --- the first-boot guard ------------------------------------------------------------------------

guard_on() { [ "${SHARPMUSH_GUARD:-on}" != off ] && [ ! -f "$STATE/guard-lifted" ]; }

if guard_on; then
	[ -s "$STATE/setup-code" ] || head -c 12 /dev/urandom | od -An -tx1 | tr -d ' \n' > "$STATE/setup-code"
	code=$(cat "$STATE/setup-code")
	cat > "$STATE/guard/guard.caddy" <<EOF
route {
	@setup_link query setup_code=$code
	header @setup_link Set-Cookie "sharpmush_setup=$code; Path=/; Max-Age=604800; HttpOnly$SECURE_COOKIE; SameSite=Lax"
	redir @setup_link /setup 302
	@locked {
		not header Cookie *sharpmush_setup=$code*
		not path /health
	}
	respond @locked "This SharpMUSH server is waiting for its owner to finish setup. The setup link is in the server's log." 403
}
EOF
	TELNET_PORT=$GUARD_PORT
else
	echo "# The guard is off." > "$STATE/guard/guard.caddy"
	TELNET_PORT=4201
fi
chown app:app "$STATE/guard/guard.caddy"

setup_needed() { # 0: setup is pending, 1: finished, 2: no answer. Asked of the server directly,
	# which trusts its proxy to say the request came over HTTPS.
	# /dev/tcp takes an IPv6 address without its brackets.
	local reply host=${SHARPMUSH_SERVER_ADDRESS%:*}
	host=${host#[}
	host=${host%]}
	reply=$(timeout 5 bash -c 'exec 3<>"/dev/tcp/$1/$2" &&
		printf "GET /api/setup/status HTTP/1.0\r\nHost: localhost\r\nX-Forwarded-Proto: https\r\n\r\n" >&3 &&
		cat <&3' _ "$host" "${SHARPMUSH_SERVER_ADDRESS##*:}" 2>/dev/null) || true
	case "$reply" in
		*'"needsSetup":false'*) return 1 ;;
		*'"needsSetup":true'*) return 0 ;;
		*) return 2 ;;
	esac
}

# --- processes -------------------------------------------------------------------------------------

declare -A pid

wait_for() { # wait_for <what> <test command...>
	local what=$1 _
	shift
	for _ in $(seq 1 120); do
		"$@" 2>/dev/null && return 0
		sleep 1
	done
	echo "sharpmush-start: $what did not come up" >&2
	exit 1
}

# Together, the renderer is on a Unix socket; apart, Rendering__Address in the environment names it.
if [ "$ROLE" = all ]; then
	export Rendering__SocketPath=/run/sharpmush/render.sock
	unset Rendering__Address
fi

# Railway's TCP proxy publishes telnet on a port of its own; the game reports that one as its port.
start_connection() {
	(cd /app/connection && exec env \
		NATS_URL=nats://127.0.0.1:4222 \
		ConnectionServer__TelnetPort="$TELNET_PORT" \
		ConnectionServer__TelnetPublicPort="${ConnectionServer__TelnetPublicPort:-${RAILWAY_TCP_PROXY_PORT:-0}}" \
		ForwardedHeaders__KnownProxies__0=127.0.0.1 \
		"${APP[@]}" ./SharpMUSH.SocketServer) &
	pid[connection]=$!
}

# Every interface, so a server run apart reaches it over the private network.
as_app_bg nats-server -a :: -js -sd "$DATA/nats" -m 8222 -c /etc/sharpmush/nats.conf &
pid[nats]=$!
wait_for nats bash -c 'exec 3<>/dev/tcp/127.0.0.1/4222'

if [ "$ROLE" = all ]; then
	(cd /app/renderer && exec "${APP[@]}" ./SharpMUSH.RenderingWorker) &
	pid[renderer]=$!
	wait_for renderer test -S /run/sharpmush/render.sock
fi

start_connection

if [ "$ROLE" = all ]; then
	(cd /app/server && exec env \
		NATS_URL=nats://127.0.0.1:4222 \
		ASPNETCORE_URLS=http://127.0.0.1:8080 \
		ForwardedHeaders__KnownProxies__0=127.0.0.1 \
		SHARPMUSH_LIGHTNING_PATH="$DATA/lightning" \
		SHARPMUSH_LIGHTNING_SYNC=periodic \
		SHARPMUSH_BACKUP_INTERVAL=6h \
		SHARPMUSH_BACKUP_KEEP=2 \
		SHARPMUSH_BACKUP_PATH="$DATA/backup" \
		Wiki__AssetRoot="$DATA/wiki-assets" \
		ASPNETCORE_Kestrel__Certificates__Default__Path= \
		ASPNETCORE_Kestrel__Certificates__Default__Password= \
		"${APP[@]}" dotnet SharpMUSH.Server.dll) &
	pid[server]=$!
fi

XDG_DATA_HOME=$DATA/caddy XDG_CONFIG_HOME=$DATA/caddy as_app_bg caddy run --config /etc/sharpmush/Caddyfile &
pid[caddy]=$!

stop_all() {
	kill -TERM "${pid[@]}" 2>/dev/null || true
	wait || true
}
trap 'stop_all; exit 0' TERM INT

if guard_on; then
	echo
	echo "  Finish setting up SharpMUSH in your browser (only this link gets in until you do):"
	echo "    $SCHEME://$DOMAIN/?setup_code=$code"
	if [ -n "${RAILWAY_TCP_PROXY_DOMAIN:-}" ]; then
		echo "  Telnet opens at $RAILWAY_TCP_PROXY_DOMAIN port ${RAILWAY_TCP_PROXY_PORT:-} once setup is finished."
	else
		echo "  Telnet opens on port 4201 once setup is finished."
	fi
	echo
fi

while sleep 5; do
	for name in "${!pid[@]}"; do
		if ! kill -0 "${pid[$name]}" 2>/dev/null; then
			echo "sharpmush-start: $name stopped; stopping the container so it restarts" >&2
			stop_all
			exit 1
		fi
	done
	if guard_on; then
		set +e; setup_needed; needed=$?; set -e
		if [ "$needed" = 1 ]; then
			echo "# The owner finished /setup; the guard is off." > "$STATE/guard/guard.caddy"
			as_app caddy reload --config /etc/sharpmush/Caddyfile --address localhost:2019
			touch "$STATE/guard-lifted"
			# Telnet moves to the public port; nobody is connected yet, so the restart costs nothing.
			TELNET_PORT=4201
			kill -TERM "${pid[connection]}"
			wait "${pid[connection]}" 2>/dev/null || true
			start_connection
			echo "sharpmush-start: setup finished; the portal and telnet are open"
		fi
	fi
done
