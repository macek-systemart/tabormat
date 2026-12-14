#!/usr/bin/env bash
# Test of deploy/compose/update.sh without Docker: the script runs in a throw-away installation folder with a fake `docker` (it records what it
# was asked to do; pg_dump fails with FAKE_PGDUMP_EXIT; FAKE_DAEMON=0 is a daemon that does not answer; FAKE_IPV6=0 makes the network with
# IPv6 fail; FAKE_NET_*, FAKE_PS, FAKE_SERVICE and FAKE_NAMES play the network of the project and its containers (FAKE_NET_WANT=env: IPv6
# as compose.yml reads it from .env), as a Docker CLI before 25 that fails a template with .DNSNames; FAKE_HEALTHY the application,
# FAKE_CADDY the state of Caddy) and
# a fake `curl` that plays a registry with two pages of tags. The whole update with real images
# is tools/test-upgrade.sh (Docker, minutes, by hand); this one checks what the script decides around it: the list of tags across pages, a
# half-made backup that must not stay, the values of .env that Compose reads (converted from an older .env), and a changed network.
#   bash tools/test-update-sh.sh
# Needs bash, GNU coreutils and sha256sum. Exit 0 = every check passed. gate.sh runs it when update.sh or the test changes (changed-tests.mjs):
# changed-tests: deploy/compose/update.sh
set -euo pipefail
export LC_ALL=C
cd "$(dirname "$0")/.."
repo="$PWD"
script="${TABORMAT_TEST_UPDATE_SH:-$repo/deploy/compose/update.sh}"

work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
fakebin="$work/bin"
mkdir -p "$fakebin"
export FAKE_LOG="$work/fake.log"
PASSED=0
FAILURES=0
ok() { printf 'OK     %s\n' "$*"; PASSED=$((PASSED + 1)); }
bad() { printf 'CHYBA  %s\n' "$*"; FAILURES=$((FAILURES + 1)); }
check() { local what="$1"; shift; if "$@"; then ok "$what"; else bad "$what"; fi; }

cat > "$fakebin/docker" <<'EOF'
#!/usr/bin/env bash
log() { printf '%s\n' "$*" >> "$FAKE_LOG"; }
case "${1:-}" in
  compose) shift ;;
  version) [ "${FAKE_DAEMON:-1}" = 1 ] || { echo "Cannot connect to the Docker daemon" >&2; exit 1; }; echo "29.2.1"; exit 0 ;;
  image) [ "${3:-}" = -f ] && printf 'sha256:%s\n' "${5//[^A-Za-z0-9.]/-}"; exit 0 ;;
  network)
    case "${2:-} ${3:-}" in
      "create --ipv6") log "network create ipv6"; [ "${FAKE_IPV6:-1}" = 1 ]; exit ;;
      "rm "*) log "network rm"; exit 0 ;;
      "inspect "*) [ -n "${FAKE_NET_HAVE:-}" ] && echo "$FAKE_NET_HAVE"; exit 0 ;;
    esac
    exit 0 ;;
  inspect)
    # A Docker CLI before 25 knows no .DNSNames and fails the whole template (map has no entry for key).
    case "${3:-}" in *DNSNames*) echo 'template: map has no entry for key "DNSNames"' >&2; exit 1 ;; esac
    [ -z "${FAKE_INSPECT_FAIL:-}" ] || exit 1
    case "${3:-}" in
      *.Image*) echo "${FAKE_CONTAINER_IMAGE:-}" ;;
      *com.docker.compose.service*) echo "${FAKE_SERVICE:-postgres False}" ;;
      *NetworkSettings*) echo "${FAKE_NAMES-[tabormat-postgres-1 postgres]}" ;;
      *StartedAt*) echo "${FAKE_CADDY:-running 2020-01-01T00:00:00.123456789Z}" ;;
      *State*) echo "running 0" ;;
    esac
    exit 0 ;;
  *) exit 0 ;;
esac
projdir=""
while [ $# -gt 0 ]; do
  case "$1" in --project-directory) projdir="$2"; shift 2 ;; -f) shift 2 ;; version) exit 0 ;; *) break ;; esac
done
sub="${1:-}"; shift || true
case "$sub" in
  up|stop|start|down|logs) log "$sub $*" ;;
  config)
    want="${FAKE_NET_WANT:-}"
    # As compose.yml reads it: enable_ipv6: ${TABORMAT_IPV6:-false}.
    if [ "$want" = env ]; then want="$(sed -n 's/^TABORMAT_IPV6=//p' "$projdir/.env" | tail -n 1)"; want="${want:-false}"; fi
    [ -n "$want" ] && printf 'name: tabormat\nnetworks:\n  default:\n    name: tabormat_default\n    enable_ipv6: %s\n' "$want" ;;
  ps) [ -n "${FAKE_PS:-}" ] && echo "$FAKE_PS" ;;
  exec)
    case "$*" in
      *pg_isready*) exit 0 ;;
      *psql*) echo "20261201000000_Initial"; exit 0 ;;
      *pg_dump*) log "pg_dump"; printf 'PGDMP-rozpracovany'; exit "${FAKE_PGDUMP_EXIT:-0}" ;;
      *tabormat\ bash*) [ "${FAKE_HEALTHY:-0}" = 1 ] && printf 'HTTP/1.1 200 OK\r\n\r\nHealthy'; exit 0 ;;
    esac ;;
esac
exit 0
EOF
# The registry: the first page has 1.0.0 and 1.1.0 and a Link to the second, which has 1.2.0 and 2.0.0.
cat > "$fakebin/curl" <<'EOF'
#!/usr/bin/env bash
headers=""; body=""; url=""
while [ $# -gt 0 ]; do
  case "$1" in -D) headers="$2"; shift 2 ;; -o) body="$2"; shift 2 ;; -w|--max-time|-H) shift 2 ;; -*) shift ;; *) url="$1"; shift ;; esac
done
case "$url" in
  *last=1.1.0*)
    printf 'HTTP/1.1 200 OK\r\n\r\n' > "$headers"
    printf '{"name":"macek-systemart/tabormat","tags":["1.2.0","2.0.0"]}' > "$body" ;;
  *)
    printf 'HTTP/1.1 200 OK\r\nLink: </v2/macek-systemart/tabormat/tags/list?n=1000&last=1.1.0>; rel="next"\r\n\r\n' > "$headers"
    printf '{"name":"macek-systemart/tabormat","tags":["1.0.0","1.1.0"]}' > "$body" ;;
esac
printf '200'
EOF
printf '#!/usr/bin/env bash\nexit 0\n' > "$fakebin/flock"
chmod +x "$fakebin"/*
export PATH="$fakebin:$PATH"
# An update that gets as far as starting the new version gives up at once (the fake has no container to wait for).
export TABORMAT_HEALTH_TIMEOUT=1

# install <env lines…>: a new installation folder with update.sh, compose.yml and .env of version 1.0.0.
install() {
  inst="$work/inst-$RANDOM$RANDOM"
  mkdir -p "$inst/backups"
  cp "$script" "$inst/update.sh"
  chmod +x "$inst/update.sh"
  echo "services: {}" > "$inst/compose.yml"
  printf '%s\n' "TABORMAT_VERSION=1.0.0" "POSTGRES_PASSWORD=heslo" "$@" > "$inst/.env"
  : > "$FAKE_LOG"
}

run() {
  set +e
  out="$("$inst/update.sh" "$@" 2>&1)"
  rc=$?
  set -e
}

logged() { grep -qF -- "$1" "$FAKE_LOG"; }
not_logged() { ! grep -qF -- "$1" "$FAKE_LOG"; }
said() { grep -qF -- "$1" <<< "$out"; }
not_said() { ! said "$1"; }
no_partial() { ! compgen -G "$inst/backups/.partial-*" > /dev/null; }
exists() { [ -e "$1" ]; }
gone() { [ ! -e "$1" ]; }
env_is() { [ "$(sed -n "s/^$1=//p" "$inst/.env" | tail -n 1)" = "$2" ]; }
env_lacks() { ! grep -q "^$1=" "$inst/.env"; }
compose_of_tree() { cp "$repo/deploy/compose/compose.yml" "$inst/compose.yml"; }
recent="$(date -u +%Y%m%dT%H%M%SZ)_0.9.0"
# The id the fake docker gives the default image of update.sh in version 1.0.0 (docker image inspect -f above), so a container runs it.
IMAGE_100="ghcr.io/macek-systemart/tabormat:1.0.0"
ID_100="sha256:${IMAGE_100//[^A-Za-z0-9.]/-}"

# --- the tags of the registry -----------------------------------------------------------------------------------------
install
FAKE_PGDUMP_EXIT=1 run minor
check "two pages of tags: the newest 1.x of both pages is chosen" said "Aktualizace Tabormatu 1.0.0 -> 1.2.0"

# --- a backup that fails ----------------------------------------------------------------------------------------------
install
FAKE_PGDUMP_EXIT=1 run 1.1.0
check "pg_dump fails: exit 1" [ "$rc" = 1 ]
check "pg_dump fails: the reason is said" said "pg_dump selhal"
check "pg_dump fails: the application runs again" logged "start tabormat"
check "pg_dump fails: the half-made dump (personal data) does not stay in backups" no_partial

# A run killed in the middle of a backup (power, SIGKILL) left a half-made dump: the next run removes it, even with nothing to update.
install
mkdir -p "$inst/backups/.partial-20261201T000000Z_0.9.0" "$inst/backups/$recent"
printf 'PGDMP' > "$inst/backups/.partial-20261201T000000Z_0.9.0/tabormat.dump"
run 1.0.0
check "nothing to update: exit 0" [ "$rc" = 0 ]
check "nothing to update: a half-made dump of a killed run is removed" no_partial
check "nothing to update: a finished backup stays" exists "$inst/backups/$recent"

# --- prune: only the retention -----------------------------------------------------------------------------------------
# For an owner who wants no automatic updates but the 90 days of the privacy policy: no registry, no backup, no restart.
install "TABORMAT_HTTP_ONLY=0"
mkdir -p "$inst/backups/20200101T000000Z_0.9.0" "$inst/backups/$recent" "$inst/backups/.partial-20261201T000000Z_0.9.0"
run prune
check "prune: exit 0" [ "$rc" = 0 ]
check "prune: a backup older than 90 days is removed" gone "$inst/backups/20200101T000000Z_0.9.0"
check "prune: a younger one stays" exists "$inst/backups/$recent"
check "prune: a half-made dump is removed" no_partial
check "prune: no registry is asked" not_said "Hledám"
check "prune: nothing is started or stopped" [ ! -s "$FAKE_LOG" ]

# --- the values of .env that compose.yml reads ----------------------------------------------------------------------
# Compose takes any value that is not empty for true, so compose.yml reads only values update.sh and install.sh derive: an .env of an
# older version is converted (0, false and no switch HTTP only off), and nothing is refused that the owner meant as off.
for value in 0 false no; do
  install "TABORMAT_HTTP_ONLY=$value"
  mkdir -p "$inst/backups/20200101T000000Z_0.9.0"
  run 1.0.0
  check "TABORMAT_HTTP_ONLY=$value: exit 0" [ "$rc" = 0 ]
  check "TABORMAT_HTTP_ONLY=$value: converted to empty (HTTPS)" env_is TABORMAT_HTTP_ONLY ""
  check "TABORMAT_HTTP_ONLY=$value: no plain HTTP for Caddy" env_is TABORMAT_SITE_SCHEME ""
  check "TABORMAT_HTTP_ONLY=$value: no trusted proxy" env_is TABORMAT_TRUSTED_PROXIES ""
  check "TABORMAT_HTTP_ONLY=$value: the conversion is said" said "Převedeno .env"
  check "TABORMAT_HTTP_ONLY=$value: the 90-day limit of the backups still holds" gone "$inst/backups/20200101T000000Z_0.9.0"
done
install "TABORMAT_HTTP_ONLY=maybe"
run 1.0.0
check "TABORMAT_HTTP_ONLY=maybe: exit 1" [ "$rc" = 1 ]
check "TABORMAT_HTTP_ONLY=maybe: the reason is said" said "TABORMAT_HTTP_ONLY v .env smí být"
check "TABORMAT_HTTP_ONLY=maybe: nothing is stopped or started" [ ! -s "$FAKE_LOG" ]

# HTTP only of an older version: the port on every address and every private network trusted. The bind moves to the loopback and only
# the gateway of the project network is trusted, when compose.yml knows the gateway.
for value in 1 true; do
  install "TABORMAT_HTTP_ONLY=$value"
  compose_of_tree
  run 1.0.0
  check "HTTP only ($value) of an older .env: exit 0" [ "$rc" = 0 ]
  check "HTTP only ($value): TABORMAT_HTTP_ONLY=1" env_is TABORMAT_HTTP_ONLY 1
  check "HTTP only ($value): TABORMAT_SITE_SCHEME=http://" env_is TABORMAT_SITE_SCHEME "http://"
  check "HTTP only ($value): the port of HTTP on 127.0.0.1" env_is TABORMAT_HTTP_BIND 127.0.0.1
  check "HTTP only ($value): only the gateway trusted" env_is TABORMAT_TRUSTED_PROXIES gateway
done
install "TABORMAT_HTTP_ONLY=1" "TABORMAT_HTTP_PORT=127.0.0.1:8080"
compose_of_tree
run 1.0.0
check "HTTP only with the address in TABORMAT_HTTP_PORT: no second address" env_lacks TABORMAT_HTTP_BIND
check "HTTP only with the address in TABORMAT_HTTP_PORT: the gateway trusted" env_is TABORMAT_TRUSTED_PROXIES gateway
install "TABORMAT_HTTP_ONLY=1"
run 1.0.0
check "HTTP only with a compose.yml of an older version: no gateway (that Caddy would not start with it)" env_lacks TABORMAT_TRUSTED_PROXIES
check "HTTP only with a compose.yml of an older version: it is said" said "compose.yml je starší než update.sh"
check "HTTP only with a compose.yml of an older version: the bind on the loopback anyway" env_is TABORMAT_HTTP_BIND 127.0.0.1
install "TABORMAT_HTTP_ONLY=1" "TABORMAT_HTTP_BIND=0.0.0.0"
compose_of_tree
run 1.0.0
check "HTTP only on 0.0.0.0 without proxies: exit 1" [ "$rc" = 1 ]
check "HTTP only on 0.0.0.0 without proxies: the reason is said" said "potřebuje v TABORMAT_TRUSTED_PROXIES"
check "HTTP only on 0.0.0.0 without proxies: .env not touched" env_lacks TABORMAT_SITE_SCHEME
install "TABORMAT_HTTP_ONLY=1" "TABORMAT_HTTP_BIND=0.0.0.0" "TABORMAT_TRUSTED_PROXIES=private_ranges"
compose_of_tree
run 1.0.0
check "HTTP only on 0.0.0.0 with private_ranges (they hold the gateway): exit 1" [ "$rc" = 1 ]
check "… the reason is said" said "ne gateway, private_ranges ani rozsah /0"
install "TABORMAT_TRUSTED_PROXIES=private_ranges"
run 1.0.0
check "HTTPS with private_ranges: exit 1" [ "$rc" = 1 ]
check "HTTPS with private_ranges: nothing is stopped or started" [ ! -s "$FAKE_LOG" ]
install "TABORMAT_HTTP_ONLY=1" "TABORMAT_HTTP_BIND=0.0.0.0" "TABORMAT_TRUSTED_PROXIES='10.0.0.5/32 10.0.0.6/32'"
compose_of_tree
run 1.0.0
check "HTTP only on 0.0.0.0 with the proxies of another machine: exit 0" [ "$rc" = 0 ]
check "… the proxies stay as they were" env_is TABORMAT_TRUSTED_PROXIES "'10.0.0.5/32 10.0.0.6/32'"
install "TABORMAT_HTTP_ONLY=" "TABORMAT_TRUSTED_PROXIES=gateway"
run 1.0.0
check "HTTPS with the gateway left from HTTP only: the gateway is dropped" env_is TABORMAT_TRUSTED_PROXIES ""
install "TABORMAT_HTTP_ONLY=1" "TABORMAT_SITE_SCHEME=http://" "TABORMAT_HTTP_BIND=127.0.0.1" "TABORMAT_TRUSTED_PROXIES=gateway" "TABORMAT_IPV6=false"
compose_of_tree
sum="$(sha256sum < "$inst/.env")"
run 1.0.0
check "a converted .env: nothing to convert again" [ "$(sha256sum < "$inst/.env")" = "$sum" ]
check "a converted .env: no conversion said" not_said "Převedeno"
# The running containers get the converted values at once (no new version to start them).
install "TABORMAT_HTTP_ONLY=0"
FAKE_PS=0123456789ab FAKE_HEALTHY=1 FAKE_CONTAINER_IMAGE="$ID_100" run 1.0.0
check "a conversion with a running stack: up -d" logged "up -d"
check "a conversion with a running stack: exit 0" [ "$rc" = 0 ]
install "TABORMAT_HTTP_ONLY=0"
FAKE_PS=0123456789ab FAKE_HEALTHY=1 FAKE_CONTAINER_IMAGE="$ID_100" FAKE_CADDY="exited 2026-12-13T10:00:00Z" run 1.0.0
check "a conversion after which Caddy does not run: exit 1" [ "$rc" = 1 ]
check "a conversion after which Caddy does not run: it is said" said "Caddy nenaběhl"
install "TABORMAT_HTTP_ONLY=0"
run prune
check "prune does not convert .env" env_is TABORMAT_HTTP_ONLY 0
# The daily retention needs none of the settings of an update: a value update.sh refuses must not keep backups older than 90 days.
for line in "TABORMAT_BACKUP_KEEP=0" "TABORMAT_BACKUP_KEEP=10 # deset záloh" "TABORMAT_HEALTH_TIMEOUT=pět minut" "TABORMAT_VERSION="; do
  install "$line"
  mkdir -p "$inst/backups/20200101T000000Z_0.9.0" "$inst/backups/$recent"
  run prune
  check "prune with $line: exit 0" [ "$rc" = 0 ]
  check "prune with $line: a backup older than 90 days is removed" gone "$inst/backups/20200101T000000Z_0.9.0"
  check "prune with $line: a younger one stays" exists "$inst/backups/$recent"
done
# Compose reads an unquoted value up to " #", an indented line and `export KEY=…` (docker compose config); update.sh reads .env the same way.
install "TABORMAT_BACKUP_KEEP=10 # deset záloh"
run 1.0.0
check "TABORMAT_BACKUP_KEEP with a comment after it: accepted" [ "$rc" = 0 ]
install "export TABORMAT_TRUSTED_PROXIES=private_ranges"
run 1.0.0
check "an exported TABORMAT_TRUSTED_PROXIES=private_ranges with HTTPS: exit 1" [ "$rc" = 1 ]
check "an exported private_ranges with HTTPS: the reason is said" said "private_ranges v .env s HTTPS"
install "  TABORMAT_HTTP_ONLY=1"
compose_of_tree
run 1.0.0
check "an indented TABORMAT_HTTP_ONLY=1: HTTP only (TABORMAT_SITE_SCHEME=http://)" env_is TABORMAT_SITE_SCHEME "http://"
install "export TABORMAT_HTTP_ONLY=0"
run 1.0.0
check "an exported TABORMAT_HTTP_ONLY=0: converted to empty" env_is TABORMAT_HTTP_ONLY ""
check "an exported TABORMAT_HTTP_ONLY=0: the exported line does not stay to win" bash -c '! grep -q "^export TABORMAT_HTTP_ONLY" "$1"' _ "$inst/.env"
install "TABORMAT_TRUSTED_PROXIES=0.0.0.0/0"
run 1.0.0
check "HTTPS with 0.0.0.0/0 (every address, the gateway too): exit 1" [ "$rc" = 1 ]
check "HTTPS with 0.0.0.0/0: nothing is stopped or started" [ ! -s "$FAKE_LOG" ]
install
run 1.0.0
check "no lock file is left in the folder (the lock is the folder itself)" [ ! -e "$inst/.tabormat.lock" ]

# --- a changed network of the project ----------------------------------------------------------------------------------
# Compose makes a changed network again (TABORMAT_IPV6, an edited compose.yml) and puts a container it does not recreate back without the
# name of its service: the application no longer finds postgres. Every container is made again before anything else.
install "TABORMAT_IPV6=false"
FAKE_NET_WANT=false FAKE_NET_HAVE=true FAKE_PS=0123456789ab FAKE_HEALTHY=1 FAKE_CONTAINER_IMAGE="$ID_100" run 1.0.0
check "IPv6 of the network changed: exit 0" [ "$rc" = 0 ]
check "IPv6 of the network changed: every container made again (down)" logged "down"
check "IPv6 of the network changed: … then up -d" [ "$(grep -E '^(down|up)' "$FAKE_LOG" | head -n 2 | cut -d' ' -f1 | paste -sd,)" = "down,up" ]
check "IPv6 of the network changed: it is said" said "Síť projektu se změnila"
check "IPv6 of the network changed: never with the volumes" not_logged "down -v"
# Caddy refuses to start (its entrypoint refuses proxies that hold the gateway): the application answers, the instance does not.
install "TABORMAT_IPV6=false"
FAKE_NET_WANT=false FAKE_NET_HAVE=true FAKE_PS=0123456789ab FAKE_HEALTHY=1 FAKE_CONTAINER_IMAGE="$ID_100" \
  FAKE_CADDY="restarting 2026-12-13T10:00:00.5Z" run 1.0.0
check "Caddy restarts after the containers are made again: exit 1" [ "$rc" = 1 ]
check "Caddy restarts after the containers are made again: it is said" said "Caddy nenaběhl"
check "Caddy restarts after the containers are made again: its log is asked for" logged "logs"
install
FAKE_NET_WANT=false FAKE_NET_HAVE=false FAKE_PS=0123456789ab FAKE_NAMES="[tabormat-postgres-1]" \
  FAKE_HEALTHY=1 FAKE_CONTAINER_IMAGE="$ID_100" run 1.0.0
check "a container without the name of its service (a plain up -d after the change): made again" logged "down"
install
FAKE_NET_WANT=false FAKE_NET_HAVE=false FAKE_PS=0123456789ab run 1.0.0
check "the network as compose.yml asks for (a Docker CLI before 25 too): nothing made again" not_logged "down"
install
FAKE_NET_WANT=false FAKE_NET_HAVE=false FAKE_PS=0123456789ab FAKE_NAMES="" FAKE_HEALTHY=1 FAKE_CONTAINER_IMAGE="$ID_100" run 1.0.0
check "a container outside the network (an empty answer): made again" logged "down"
install
FAKE_NET_WANT=false FAKE_NET_HAVE=false FAKE_PS=0123456789ab FAKE_INSPECT_FAIL=1 run 1.0.0
check "docker inspect fails (unknown): nothing made again" not_logged "down"
install
FAKE_NET_WANT=false FAKE_NET_HAVE=false FAKE_PS=0123456789ab FAKE_SERVICE="tabormat True" FAKE_NAMES="[tabormat-tabormat-run-1]" run 1.0.0
check "a left-over container of docker compose run (never named after its service): nothing made again" not_logged "down"
install
FAKE_NET_WANT=true FAKE_NET_HAVE=false FAKE_PS=0123456789ab FAKE_HEALTHY=0 FAKE_CONTAINER_IMAGE="$ID_100" run 1.1.0
check "the application does not come up after the network change: exit 1" [ "$rc" = 1 ]
check "… the reason is said" said "po novém vytvoření kontejnerů nenaběhl"
check "… and no update follows" not_said "Aktualizace Tabormatu"

# --- TABORMAT_IPV6 missing from an older .env ------------------------------------------------------------------------
# compose.yml reads ${TABORMAT_IPV6:-false}: an .env from before the variable keeps the network without IPv6, and Docker hands every visitor over
# IPv6 to Caddy from the gateway of the project network (one shared limit of sign-ins). update.sh asks Docker as install.sh does and writes the
# value; a value already in .env stays. A changed network makes every container again.
install
FAKE_NET_WANT=env FAKE_NET_HAVE=false FAKE_PS=0123456789ab FAKE_HEALTHY=1 FAKE_CONTAINER_IMAGE="$ID_100" run 1.0.0
check "TABORMAT_IPV6 missing, Docker makes a network with IPv6: exit 0" [ "$rc" = 0 ]
check "… TABORMAT_IPV6=true written" env_is TABORMAT_IPV6 true
check "… the network of the probe is removed" logged "network rm"
check "… it is said" said "TABORMAT_IPV6=true"
check "… the network changed: every container made again (down, then up -d)" \
  [ "$(grep -E '^(down|up)' "$FAKE_LOG" | head -n 2 | cut -d' ' -f1 | paste -sd,)" = "down,up" ]
install
FAKE_IPV6=0 FAKE_NET_WANT=env FAKE_NET_HAVE=false FAKE_PS=0123456789ab run 1.0.0
check "TABORMAT_IPV6 missing, Docker cannot make a network with IPv6: exit 0" [ "$rc" = 0 ]
check "… TABORMAT_IPV6=false written" env_is TABORMAT_IPV6 false
check "… it is said" said "TABORMAT_IPV6=false"
check "… the network is as it was: nothing made again" not_logged "down"
# A daemon that does not answer (stopped, no access) is no answer about IPv6: a false written now would stay for good.
install
FAKE_DAEMON=0 FAKE_IPV6=0 run 1.0.0
check "TABORMAT_IPV6 missing, Docker does not answer: exit 1" [ "$rc" = 1 ]
check "… the reason is said" said "Docker neběží"
check "… TABORMAT_IPV6 not written (the next run asks again)" env_lacks TABORMAT_IPV6
check "… Docker not asked for IPv6" not_logged "network create"
install
run prune
check "prune does not write TABORMAT_IPV6" env_lacks TABORMAT_IPV6
check "prune does not ask Docker for IPv6" not_logged "network create"
install "TABORMAT_HTTP_ONLY=maybe"
run 1.0.0
check "a refused .env: TABORMAT_IPV6 not written" env_lacks TABORMAT_IPV6
check "a refused .env: Docker not asked for IPv6" not_logged "network create"
for line in "TABORMAT_IPV6=false" "TABORMAT_IPV6=true" "TABORMAT_IPV6=" "export TABORMAT_IPV6=false" "  TABORMAT_IPV6=false"; do
  install "$line"
  sum="$(sha256sum < "$inst/.env")"
  # Docker would answer the other way than the value in .env.
  if [[ "$line" == *true ]]; then probe=0; else probe=1; fi
  FAKE_IPV6=$probe run 1.0.0
  check "'$line' in .env: exit 0" [ "$rc" = 0 ]
  check "'$line' in .env: .env unchanged" [ "$(sha256sum < "$inst/.env")" = "$sum" ]
  check "'$line' in .env: Docker not asked for IPv6" not_logged "network create"
done

printf '\n%d OK, %d CHYBA\n' "$PASSED" "$FAILURES"
(( FAILURES == 0 ))
