#!/usr/bin/env bash
# Test of the compose installation (deploy/compose of this tree) against one local image, without building Tabormat:
#   1. install.sh on its own (download over file:// with SHA256SUMS; a wrong checksum and a missing domain fail first),
#      /health, /setup and the setup token through Caddy, a second install.sh run that changes nothing, the daily timer
#      tabormat-prune (in a folder of the test with a fake systemctl, never the systemd of this machine);
#   1b. HTTP only behind an own TLS proxy: the port of Caddy only on 127.0.0.1, X-Forwarded-For honoured from the loopback (the
#      gateway of the project network) and unreachable from a container; a port outside the loopback refused without
#      TABORMAT_TRUSTED_PROXIES and, with a proxy of another machine there, a forged X-Forwarded-For ignored; the address the
#      application records is read from LoginThrottles after a failed login; the entrypoint of Caddy (busybox of caddy:2) refuses
#      proxies that hold the gateway (172.16.0.0/12, fd00::/8, /0) and install.sh stops with its log; a second installation with
#      the defaults of HTTP only (8080 and a free port of the loopback for HTTPS) next to ports 80 and 443 held on every address
#      (by a helper container, or by whatever holds them on this machine already);
#   2. a changed TABORMAT_IPV6 applied by a plain `docker compose up -d` (the containers lose their service names) repaired by
#      update.sh, the change back repaired by install.sh, and one more change in .env alone that update.sh applies before it
#      updates; an .env without TABORMAT_IPV6 (from before it) that update.sh completes from the probe of Docker (true here, the
#      network gets IPv6 and the application stays healthy);
#      update.sh to a release candidate, to the newest patch found in the registry, nothing newer, the same and an older
#      version, a broken image that is rolled back, the skip of a failed version and the retention of backups (by count, and
#      older than 90 days on every run), and a broken image that changes the database first (update.sh then prints the commands
#      to restore the backup);
#   3. the restore of that backup with exactly the commands update.sh printed, and once more with restore.sh (the command restore
#      of the image).
# The versions are derived images of the given one (another label, an entrypoint that does not exist, or one that records a
# migration and fails) in a throw-away registry on a loopback port. The stack runs as a Compose project of its own with plain HTTP (TABORMAT_HTTP_ONLY=1) on random
# loopback ports (for a while on a random port of the address of the bridge docker0, never of the network of this machine), so it
# never serves on ports 80 and 443 or touches another stack (the helper of 1b only holds 80 and 443 for a minute, when they are free).
# The IPv6 part needs a Docker that makes networks with IPv6 (27+). A fake `stat` shows the folders of the test as root's, so install.sh
# installs the daily timer (it refuses a folder another user than root can change).
#
#   bash tools/test-install.sh [--image IMAGE]     (default: TABORMAT_TEST_IMAGE, else tabormat:local)
#
# Needs docker with the compose plugin, curl, setsid and access to Docker Hub (registry:2, postgres:17, caddy:2). Removes
# everything it made: containers, volumes, networks, the images it tagged, built or pulled (images that were here before stay,
# the tested image too) and its temporary folder. Exit 0 = every check passed.
set -euo pipefail
export LC_ALL=C

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
SRC="$ROOT/deploy/compose"
IMAGE="${TABORMAT_TEST_IMAGE:-tabormat:local}"
while (( $# > 0 )); do
  case "$1" in
    --image) [ $# -ge 2 ] || { echo "--image vyžaduje hodnotu" >&2; exit 2; }; IMAGE="$2"; shift 2 ;;
    -h|--help) sed -n '2,34p' "${BASH_SOURCE[0]}"; exit 0 ;;
    *) echo "neznámý argument '$1' (použití: bash tools/test-install.sh [--image IMAGE])" >&2; exit 2 ;;
  esac
done
# The shell of the caller must not reach Compose or the box scripts: a variable of the environment beats .env in Compose, and an exported
# COMPOSE_PROJECT_NAME would aim `docker compose` in the installation at another project. The test passes what it needs itself.
unset COMPOSE_FILE COMPOSE_PROFILES COMPOSE_PROJECT_NAME COMPOSE_ENV_FILES
while IFS= read -r key; do unset "$key"; done < <(sed -n 's/^#\{0,1\} \{0,1\}\([A-Za-z_][A-Za-z0-9_]*\)=.*/\1/p' "$SRC/env.example")

RUN="$(od -An -tx1 -N4 /dev/urandom | tr -d ' \n')"
PROJECT="tabormat-it-$RUN"
BAD_PROJECT="tabormat-it-$RUN-bad"
PROXY_PROJECT="tabormat-it-$RUN-proxy"
REGISTRY_NAME="tabormat-it-registry-$RUN"
DOMAIN="tabormat-it.test"
HELPERS=(registry:2 postgres:17 caddy:2)
FILES=(compose.yml caddy/Caddyfile env.example install.sh update.sh restore.sh systemd/tabormat-update.service systemd/tabormat-update.timer
  systemd/tabormat-prune.service systemd/tabormat-prune.timer)
WORK=""
REPO=""
IMAGE_ID=""
PASSED=0
FAILURES=0
PREEXISTING="" # " ref ref … " once the preflight has looked; empty until then, so an early exit removes no helper image

say() { printf '%s\n' "$*"; }
ok() { printf 'OK     %s\n' "$*"; PASSED=$((PASSED + 1)); }
bad() { printf 'CHYBA  %s\n' "$*"; FAILURES=$((FAILURES + 1)); }
check() { local what="$1"; shift; if "$@"; then ok "$what"; else bad "$what"; fi; }
fatal() { printf 'CHYBA  %s (test končí)\n' "$*" >&2; exit 1; }
step() { printf '\n== %s (%ss)\n' "$*" "$SECONDS"; }

# --- cleanup ----------------------------------------------------------------------------------------------------------
remove_project() {
  local p="$1" ids=()
  mapfile -t ids < <(docker ps -aq --filter "label=com.docker.compose.project=$p")
  if (( ${#ids[@]} > 0 )); then docker rm -fv "${ids[@]}" >/dev/null 2>&1 || true; fi
  mapfile -t ids < <(docker volume ls -q --filter "label=com.docker.compose.project=$p")
  if (( ${#ids[@]} > 0 )); then docker volume rm "${ids[@]}" >/dev/null 2>&1 || true; fi
  mapfile -t ids < <(docker network ls -q --filter "label=com.docker.compose.project=$p")
  if (( ${#ids[@]} > 0 )); then docker network rm "${ids[@]}" >/dev/null 2>&1 || true; fi
}

cleanup() {
  local rc=$? ref left ids=()
  trap - EXIT
  say ""
  say "== Úklid"
  remove_project "$PROJECT"
  remove_project "$BAD_PROJECT"
  remove_project "$PROXY_PROJECT"
  docker rm -fv "$REGISTRY_NAME" >/dev/null 2>&1 || true
  mapfile -t ids < <(docker ps -aq --filter "label=tabormat-it.run=$RUN")
  if (( ${#ids[@]} > 0 )); then docker rm -fv "${ids[@]}" >/dev/null 2>&1 || true; fi
  if [ -n "$REPO" ]; then
    while IFS= read -r ref; do
      docker rmi "$ref" >/dev/null 2>&1 || true
    done < <(docker image ls "$REPO" --format '{{.Repository}}:{{.Tag}}' 2>/dev/null || true)
  fi
  if [ -n "$PREEXISTING" ]; then
    for ref in "${HELPERS[@]}"; do
      case "$PREEXISTING" in *" $ref "*) ;; *) docker rmi "$ref" >/dev/null 2>&1 || true ;; esac
    done
  fi
  case "$WORK" in
    "${TMPDIR:-/tmp}"/tabormat-it.*) rm -rf -- "$WORK" ;;
  esac
  left="$(docker ps -aq --filter "label=com.docker.compose.project=$PROJECT")$(docker volume ls -q --filter "label=com.docker.compose.project=$PROJECT")"
  left+="$(docker ps -aq --filter "label=com.docker.compose.project=$PROXY_PROJECT")$(docker volume ls -q --filter "label=com.docker.compose.project=$PROXY_PROJECT")"
  left+="$(docker ps -aq --filter "name=$REGISTRY_NAME")$(docker ps -aq --filter "label=tabormat-it.run=$RUN")"
  if [ -n "$REPO" ]; then left+="$(docker image ls -q "$REPO")"; fi
  if [ -n "$left" ]; then printf 'CHYBA  po testu zůstaly objekty Dockeru (%s)\n' "$(printf '%s' "$left" | tr '\n' ' ')" >&2; rc=1; fi
  say "Úklid hotový."
  exit "$rc"
}
trap cleanup EXIT

# --- helpers ----------------------------------------------------------------------------------------------------------
INST=""
# tdc: docker compose over the tested installation, as an operator would run it there.
tdc() { docker compose -p "$PROJECT" --project-directory "$INST" -f "$INST/compose.yml" "$@"; }

env_value() { sed -n "s/^$1=//p" "$INST/.env" | tail -n 1; }

caddy_addr() { tdc port caddy 80 | head -n 1; }

# http_get <path> [curl options…]: "<status> <body>" of a request through Caddy.
http_status() { curl -sS -o /dev/null -w '%{http_code}' --max-time 20 -H "Host: $DOMAIN" "http://$(caddy_addr)$1"; }
http_body() { curl -sS --max-time 20 -H "Host: $DOMAIN" "http://$(caddy_addr)$1"; }

# setup_post <token> <password> <response file>: the first step of the wizard; prints the HTTP status.
setup_post() {
  local body
  body="$(printf '{"setupToken":"%s","organizationName":"Testovací tábor","ownerEmail":"owner@example.com","password":"%s","smtpHost":"smtp.example.com","smtpPort":587,"fromEmail":"tabor@example.com"}' "$1" "$2")"
  curl -sS -o "$3" -w '%{http_code}' --max-time 30 -H "Host: $DOMAIN" -H 'Content-Type: application/json' \
    --data "$body" "http://$(caddy_addr)/api/setup/smtp-test"
}

psql_val() { tdc exec -T postgres psql -U tabormat -d tabormat -Atqc "$1" < /dev/null; }

container_image() { docker inspect -f '{{.Image}}' "$(tdc ps -q tabormat | head -n 1)"; }
# app_becomes_healthy <seconds>: 0 once the HEALTHCHECK of the image reports the application container healthy (its first check runs
# 30 s after the start).
app_becomes_healthy() {
  local deadline=$((SECONDS + $1))
  until [ "$(docker inspect -f '{{if .State.Health}}{{.State.Health.Status}}{{end}}' "$(tdc ps -q tabormat | head -n 1)" 2>/dev/null)" = healthy ]; do
    (( SECONDS < deadline )) || return 1
    sleep 3
  done
}

# backup_of <version>: the name of the backup taken while the version ran.
backup_of() {
  local d
  for d in "$INST"/backups/*_"$1"/; do
    if [ -d "$d" ]; then d="${d%/}"; printf '%s' "${d##*/}"; return 0; fi
  done
}

backup_count() {
  local n=0 d
  for d in "$INST"/backups/*_*/; do if [ -d "$d" ]; then n=$((n + 1)); fi; done
  printf '%s' "$n"
}

# variant <tag> <docker commit --change …> [file]: an image derived from the tested one with another id; the file, when given,
# becomes /usr/local/bin/it-entrypoint. The helper container must not carry Compose labels the image may have (an image built
# by docker compose has those of its project): it would look like a container of that project. It carries the label of this
# run, so the cleanup finds it.
variant() {
  local tag="$1" change="$2" file="${3:-}" cid
  cid="$(docker create --label com.docker.compose.project= --label com.docker.compose.service= --label "tabormat-it.run=$RUN" "$IMAGE_ID")"
  if [ -n "$file" ]; then docker cp "$file" "$cid:/usr/local/bin/it-entrypoint" >/dev/null; fi
  docker commit --change "$change" "$cid" "$REPO:$tag" >/dev/null
  docker rm -v "$cid" >/dev/null
}

publish() {
  docker push -q "$REPO:$1" >/dev/null
  # The installation has to pull it from the registry like a released version.
  docker rmi "$REPO:$1" >/dev/null
}

run_install() {
  local dir="$1" log="$2"
  shift 2
  # setsid: no controlling terminal, so install.sh can never wait for an answer.
  ( cd "$dir" && env "$@" setsid -w bash "$dir/install.sh" > "$log" 2>&1 < /dev/null )
}

# run_update <log> <argument of update.sh> [VAR=value…]
run_update() {
  local log="$1" arg="$2"
  shift 2
  ( cd "$INST" && env "$@" bash "$INST/update.sh" "$arg" > "$log" 2>&1 < /dev/null )
}

has() { grep -qF -- "$2" "$1"; }

# failed_login <address:port> [curl options…]: a failed login through Caddy; prints the HTTP status. The application records the network
# of the client it saw (after X-Forwarded-For from Caddy) in LoginThrottles.
LOGIN_BODY='{"email":"nikdo@example.com","password":"nespravne-heslo"}'
failed_login() {
  local addr="$1"
  shift
  curl -sS -o /dev/null -w '%{http_code}' --max-time 20 -H "Host: $DOMAIN" -H 'Content-Type: application/json' "$@" \
    --data "$LOGIN_BODY" "http://$addr/api/auth/login"
}
recorded_clients() { psql_val 'SELECT string_agg("ClientNetwork", $$ $$ ORDER BY "ClientNetwork") FROM "LoginThrottles"'; }
forget_clients() { psql_val 'DELETE FROM "LoginThrottles"' > /dev/null; }

# from_container <address> <port> [X-Forwarded-For]: a failed login sent from a container on the default bridge of Docker (another
# machine for the stack) to the address and port; prints the status line, nothing when the connection is refused.
from_container() {
  local req xff=""
  if [ -n "${3:-}" ]; then xff="X-Forwarded-For: $3"$'\r\n'; fi
  req="$(printf 'POST /api/auth/login HTTP/1.0\r\nHost: %s\r\nContent-Type: application/json\r\n%sContent-Length: %s\r\n\r\n%s' \
    "$DOMAIN" "$xff" "${#LOGIN_BODY}" "$LOGIN_BODY")"
  # shellcheck disable=SC2016 # expanded by the bash in the container
  docker run --rm -i --label com.docker.compose.project= --label com.docker.compose.service= --label "tabormat-it.run=$RUN" \
    --entrypoint bash "$IMAGE_ID" -c 'exec 3<>"/dev/tcp/$1/$2" || exit 0; cat >&3; IFS= read -r line <&3; printf "%s\n" "${line%$'"'"'\r'"'"'}"' \
    _ "$1" "$2" <<< "$req" 2>/dev/null || true
}

network_ipv6() { docker network inspect -f '{{.EnableIPv6}}' "${PROJECT}_default"; }
network_gateways() { docker network inspect -f '{{range .IPAM.Config}}{{.Gateway}} {{end}}' "${PROJECT}_default"; }
# set_env <key> <value>: one line of .env of the installation changed by hand, as an operator would.
set_env() {
  if grep -q "^$1=" "$INST/.env"; then sed -i "s#^$1=.*#$1=$2#" "$INST/.env"; else printf '%s=%s\n' "$1" "$2" >> "$INST/.env"; fi
}
caddy_ports() { docker port "$(tdc ps -q caddy)" 80/tcp; }
# service_names <service>: the names of its container in the network of the project (Aliases, what the box scripts read: DNSNames is
# unknown to a Docker CLI before 25).
service_names() {
  docker inspect -f "{{with index .NetworkSettings.Networks \"${PROJECT}_default\"}}{{.Aliases}}{{end}}" "$(tdc ps -a -q "$1" | head -n 1)" | tr -d '[]'
}
# caddy_entry <proxies>: the entrypoint of Caddy in a one-off container of the project (the busybox of caddy:2, the gateway of the real
# network) with HTTPS and these proxies, then `caddy version`; its output, and its status as the status of the call.
caddy_entry() {
  tdc run --rm --no-deps -T -e CADDY_SITE_SCHEME= -e CADDY_TRUSTED_PROXIES="$1" caddy caddy version 2>&1 < /dev/null
}

# --- preflight --------------------------------------------------------------------------------------------------------
step "Příprava"
for tool in docker curl setsid sha256sum base64; do command -v "$tool" >/dev/null 2>&1 || fatal "chybí program $tool"; done
docker compose version >/dev/null 2>&1 || fatal "chybí plugin docker compose"
IMAGE_ID="$(docker image inspect -f '{{.Id}}' "$IMAGE" 2>/dev/null)" || fatal "image $IMAGE neexistuje (docker build -t $IMAGE .)"
# publish() removes its tag after the push: an image without another tag (a bare id) would go with it.
[ "$(docker image inspect -f '{{len .RepoTags}}' "$IMAGE")" -gt 0 ] || fatal "image $IMAGE nemá značku (holé ID by test po sobě smazal): docker tag $IMAGE <jméno>:<značka>"
for f in "${FILES[@]}"; do [ -f "$SRC/$f" ] || fatal "ve stromu chybí deploy/compose/$f"; done
PREEXISTING=" "
for ref in "${HELPERS[@]}"; do
  if docker image inspect "$ref" >/dev/null 2>&1; then PREEXISTING+="$ref "; fi
done
WORK="$(mktemp -d "${TMPDIR:-/tmp}/tabormat-it.XXXXXX")"
chmod 700 "$WORK"
say "Image $IMAGE, projekt $PROJECT, složka $WORK"

docker run -d --name "$REGISTRY_NAME" -p 127.0.0.1::5000 registry:2 >/dev/null
REGISTRY="$(docker port "$REGISTRY_NAME" 5000/tcp | head -n 1)"
REPO="$REGISTRY/tabormat-it-$RUN"
for (( i = 0; i < 30; i++ )); do
  if curl -fsS -o /dev/null "http://$REGISTRY/v2/"; then break; fi
  sleep 1
done
docker tag "$IMAGE_ID" "$REPO:1.0.0-rc.1"
variant 1.0.0-rc.2 'LABEL tabormat.test.variant=rc2'
variant 1.0.0 'LABEL tabormat.test.variant=release'
variant 1.0.1 'ENTRYPOINT ["/no-such-command"]'
ID_RC1="$(docker image inspect -f '{{.Id}}' "$REPO:1.0.0-rc.1")"
ID_RC2="$(docker image inspect -f '{{.Id}}' "$REPO:1.0.0-rc.2")"
ID_100="$(docker image inspect -f '{{.Id}}' "$REPO:1.0.0")"
[ "$ID_RC1" != "$ID_RC2" ] && [ "$ID_RC2" != "$ID_100" ] || fatal "odvozené image mají stejné id"
for tag in 1.0.0-rc.1 1.0.0-rc.2 1.0.0; do publish "$tag"; done
say "Registr $REGISTRY: 1.0.0-rc.1, 1.0.0-rc.2, 1.0.0 (rozbitá 1.0.1 přijde později)"

# The checksums a release would publish (paths relative to deploy/compose), and a copy with one wrong hash.
( cd "$SRC" && sha256sum "${FILES[@]}" ) > "$WORK/SHA256SUMS"
# The first character of the first hash changed (0 -> 1, anything else -> 0).
sed '1{s/^0/1/;t;s/^./0/}' "$WORK/SHA256SUMS" > "$WORK/SHA256SUMS.bad"
cmp -s "$WORK/SHA256SUMS" "$WORK/SHA256SUMS.bad" && fatal "poškozená kopie SHA256SUMS se neliší"

# The units of systemd go to a folder of the test and a fake systemctl records what install.sh asks it; a fake stat shows the files of
# this user as root's (install.sh installs the timer only into a folder that root alone can change). HTTP only takes its default
# address (127.0.0.1) with a random port (0).
mkdir -p "$WORK/systemd" "$WORK/bin"
printf '#!/bin/sh\nprintf "%%s\\n" "$*" >> "%s"\n' "$WORK/systemctl.log" > "$WORK/bin/systemctl"
printf '#!/usr/bin/env bash\nout="$(%q "$@")" || exit\nprintf "%%s\\n" "$out" | sed "s/^%s /0 /;s/^%s /root /"\n' "$(command -v stat)" "$(id -u)" "$(id -un)" > "$WORK/bin/stat"
chmod 755 "$WORK/bin/systemctl" "$WORK/bin/stat"
HOOKS=(TABORMAT_SYSTEMD_DIR="$WORK/systemd" PATH="$WORK/bin:$PATH")
INSTALL_ENV=(
  "${HOOKS[@]}" TABORMAT_DOMAIN="$DOMAIN" TABORMAT_ACME_EMAIL=it@example.com TABORMAT_VERSION=1.0.0-rc.1 TABORMAT_HTTP_ONLY=1
  TABORMAT_IMAGE="$REPO" TABORMAT_HTTP_PORT=0 TABORMAT_HTTPS_PORT=127.0.0.1: TABORMAT_DOWNLOAD_BASE="file://$SRC"
)

# --- 1. install -------------------------------------------------------------------------------------------------------
step "Instalace: chybná kontrolní suma a chybějící doména"
mkdir "$WORK/bad"
cp "$SRC/install.sh" "$WORK/bad/"
if run_install "$WORK/bad" "$WORK/install-bad.log" "${INSTALL_ENV[@]}" TABORMAT_PROJECT="$BAD_PROJECT" \
    TABORMAT_CHECKSUMS_URL="file://$WORK/SHA256SUMS.bad"; then
  bad "install.sh se chybnou kontrolní sumou skončil úspěchem"
else
  check "chybná kontrolní suma instalaci zastaví" has "$WORK/install-bad.log" "nesouhlasí"
fi
check "po chybné kontrolní sumě nevznikl .env ani compose.yml" test ! -e "$WORK/bad/.env" -a ! -e "$WORK/bad/compose.yml"
check "po chybné kontrolní sumě neběží žádný kontejner" test -z "$(docker ps -aq --filter "label=com.docker.compose.project=$BAD_PROJECT")"
mkdir -p "$WORK/bad/caddy"
cp "$SRC"/{compose.yml,env.example,update.sh} "$WORK/bad/"
cp "$SRC/caddy/Caddyfile" "$WORK/bad/caddy/"
if run_install "$WORK/bad" "$WORK/install-nodomain.log" "${HOOKS[@]}" TABORMAT_ACME_EMAIL=it@example.com TABORMAT_VERSION=1.0.0-rc.1; then
  bad "install.sh bez domény a bez terminálu skončil úspěchem"
else
  check "bez domény a bez terminálu install.sh skončí chybou" has "$WORK/install-nodomain.log" "chybí doména"
fi

step "Instalace stažením (install.sh samotný, verze 1.0.0-rc.1)"
INST="$WORK/tabormat"
mkdir "$INST"
cp "$SRC/install.sh" "$INST/"
run_install "$INST" "$WORK/install1.log" "${INSTALL_ENV[@]}" TABORMAT_PROJECT="$PROJECT" \
  TABORMAT_CHECKSUMS_URL="file://$WORK/SHA256SUMS" || { cat "$WORK/install1.log" >&2; fatal "install.sh selhal"; }
check "install.sh ověřil kontrolní součty" has "$WORK/install1.log" "Kontrolní součty souhlasí"
for f in "${FILES[@]}"; do check "stažen $f" test -s "$INST/$f"; done
check ".env má práva 600" test "$(stat -c %a "$INST/.env")" = 600
check "update.sh je spustitelný" test -x "$INST/update.sh"
check ".env: TABORMAT_VERSION=1.0.0-rc.1" test "$(env_value TABORMAT_VERSION)" = 1.0.0-rc.1
check ".env: vygenerované heslo databáze (64 hex)" grep -Eq '^POSTGRES_PASSWORD=[0-9a-f]{64}$' "$INST/.env"
check ".env: vygenerovaný JWT_SECRET (64 hex)" grep -Eq '^JWT_SECRET=[0-9a-f]{64}$' "$INST/.env"
check ".env: MAIL_SECRETS_KEY je base64 z 32 bajtů" test "$(env_value MAIL_SECRETS_KEY | base64 -d 2>/dev/null | wc -c)" = 32
TOKEN="$(sed -n 's/^  Setup token: //p' "$WORK/install1.log" | tail -n 1)"
check "install.sh vypsal adresu průvodce" has "$WORK/install1.log" "https://$DOMAIN/setup"
check "install.sh vypsal setup token (aspoň 16 znaků)" test "${#TOKEN}" -ge 16
check "setup token je ten ze souboru /data/setup-token" test "$(tdc exec -T tabormat cat /data/setup-token < /dev/null | tr -d '\r\n')" = "$TOKEN"
check "/health přes Caddy vrací 200" test "$(http_status /health)" = 200
check "/setup přes Caddy vrací stránku aplikace" bash -c '[[ "$1" == *"<html"* || "$1" == *"<!DOCTYPE html"* ]]' _ "$(http_body /setup)"
check "nastavení čeká (api/setup/status)" bash -c '[[ "$1" == *"\"available\":true"* ]]' _ "$(http_body /api/setup/status)"
check "průvodce s chybným tokenem: 403" test "$(setup_post wrong-token-0123456789 'Silne-heslo-123456' "$WORK/setup-403.json")" = 403
check "průvodce s tokenem z instalace token přijme (400 za slabé heslo, ne 403)" \
  test "$(setup_post "$TOKEN" x "$WORK/setup-400.json")" = 400
check "aplikace ani databáze nemají port na hostu" test -z "$(docker port "$(tdc ps -q tabormat)")$(docker port "$(tdc ps -q postgres)")"
check "kontejner aplikace běží z 1.0.0-rc.1" test "$(container_image)" = "$ID_RC1"
check "časovač tabormat-prune-$PROJECT: jednotka služby spouští update.sh prune této instalace" \
  grep -qx "ExecStart=/bin/bash $INST/update.sh prune" "$WORK/systemd/tabormat-prune-$PROJECT.service"
check "časovač tabormat-prune-$PROJECT: jednotka časovače je nainstalovaná" test -s "$WORK/systemd/tabormat-prune-$PROJECT.timer"
check "časovač tabormat-prune-$PROJECT: install.sh ho zapnul" grep -qx "enable --now tabormat-prune-$PROJECT.timer" "$WORK/systemctl.log"
check "časovač tabormat-prune-$PROJECT: install.sh to oznámil" has "$WORK/install1.log" "časovač tabormat-prune-$PROJECT je zapnutý"
check "časovač s výchozím jménem tabormat-prune (jiná instalace) nevznikl" test ! -e "$WORK/systemd/tabormat-prune.timer"
check ".env: TABORMAT_IPV6=true (Docker tohoto stroje vytvoří síť s IPv6; bez ní část testu nejde)" test "$(env_value TABORMAT_IPV6)" = true
check "síť projektu má IPv6" test "$(network_ipv6)" = true

step "Druhé spuštění install.sh"
ENV_SUM="$(sha256sum "$INST/.env")"
run_install "$INST" "$WORK/install2.log" "${HOOKS[@]}" || { cat "$WORK/install2.log" >&2; bad "druhé spuštění install.sh selhalo"; }
check "druhé spuštění .env nezměnilo" test "$(sha256sum "$INST/.env")" = "$ENV_SUM"
check "druhé spuštění to oznámí" has "$WORK/install2.log" "nepřepisuje"
check "druhé spuštění vypíše stejný token" has "$WORK/install2.log" "Setup token: $TOKEN"
check "druhé spuštění kontejnery znovu nevytváří" bash -c '! grep -qF "Síť projektu se změnila" "$1"' _ "$WORK/install2.log"

# --- 1b. HTTP only behind an own TLS proxy ----------------------------------------------------------------------------
step "HTTP-only: port jen na loopbacku, X-Forwarded-For jen z brány sítě projektu"
check ".env: TABORMAT_SITE_SCHEME=http://" test "$(env_value TABORMAT_SITE_SCHEME)" = "http://"
check ".env: TABORMAT_HTTP_BIND=127.0.0.1" test "$(env_value TABORMAT_HTTP_BIND)" = 127.0.0.1
check ".env: TABORMAT_TRUSTED_PROXIES=gateway" test "$(env_value TABORMAT_TRUSTED_PROXIES)" = gateway
check "port HTTP Caddy je publikovaný jen na 127.0.0.1" bash -c '[ -n "$1" ] && ! grep -qv "^127\.0\.0\.1:" <<< "$1"' _ "$(caddy_ports)"
# The bridge docker0: an address of this machine outside the loopback that the network around it never reaches.
BRIDGE_IP="$(docker network inspect -f '{{range .IPAM.Config}}{{.Gateway}}{{end}}' bridge)"
[[ "$BRIDGE_IP" =~ ^[0-9.]+$ ]] || fatal "adresa mostu docker0 nejde zjistit ($BRIDGE_IP)"
HTTP_PORT_NOW="$(caddy_addr)"; HTTP_PORT_NOW="${HTTP_PORT_NOW##*:}"
forget_clients
check "přihlášení z loopbacku s podvrženým X-Forwarded-For: 401" test "$(failed_login "$(caddy_addr)" -H 'X-Forwarded-For: 198.51.100.7')" = 401
check "z loopbacku (TLS proxy na tomto serveru) aplikace vidí adresu z X-Forwarded-For" test "$(recorded_clients)" = 198.51.100.7
check "z kontejneru (jiný stroj) se na port na loopbacku nejde připojit" test -z "$(from_container "$BRIDGE_IP" "$HTTP_PORT_NOW" 198.51.100.8)"

step "HTTP-only na adrese mimo loopback: bez TABORMAT_TRUSTED_PROXIES odmítnuto, s proxy jiného stroje se podvrh nebere"
set_env TABORMAT_HTTP_BIND "$BRIDGE_IP"
if run_install "$INST" "$WORK/install-bind.log" "${HOOKS[@]}"; then
  bad "install.sh s portem mimo loopback a branou sítě jako proxy skončil úspěchem"
else
  check "port mimo loopback bez adresy proxy install.sh odmítne a řekne proč" has "$WORK/install-bind.log" "potřebuje v TABORMAT_TRUSTED_PROXIES"
fi
check "po odmítnutí zůstal port na loopbacku" bash -c '! grep -qv "^127\.0\.0\.1:" <<< "$1"' _ "$(caddy_ports)"
set_env TABORMAT_TRUSTED_PROXIES 203.0.113.10/32
run_install "$INST" "$WORK/install-bind2.log" "${HOOKS[@]}" || { cat "$WORK/install-bind2.log" >&2; bad "install.sh s proxy jiného stroje selhal"; }
check "port HTTP Caddy je na adrese mostu docker0" bash -c '[ -n "$1" ] && ! grep -qv "^$2:" <<< "$1"' _ "$(caddy_ports)" "${BRIDGE_IP//./\\.}"
HTTP_PORT_NOW="$(caddy_ports | head -n 1)"; HTTP_PORT_NOW="${HTTP_PORT_NOW##*:}"
forget_clients
check "přihlášení z kontejneru s podvrženým X-Forwarded-For: 401" test "$(from_container "$BRIDGE_IP" "$HTTP_PORT_NOW" 198.51.100.9)" = "HTTP/1.0 401 Unauthorized"
SEEN="$(recorded_clients)"
check "podvržený X-Forwarded-For od klienta, který není proxy, aplikace nevidí ($SEEN)" bash -c '[ -n "$1" ] && [[ "$1" != *198.51.100.9* ]]' _ "$SEEN"
check "aplikace vidí bránu sítě projektu nebo adresu kontejneru ($SEEN)" \
  bash -c 'for g in $2; do [ "$1" = "$g" ] && exit 0; done; [[ "$1" == 172.* ]]' _ "$SEEN" "$(network_gateways)"

step "Entrypoint Caddy (busybox caddy:2): proxy, které obsahují bránu sítě projektu, odmítne"
say "Brány sítě projektu: $(network_gateways)"
for proxy in 172.16.0.0/12 fd00::/8 0.0.0.0/0 ::/0; do
  rc=0; out="$(caddy_entry "203.0.113.10/32 $proxy")" || rc=$?
  check "entrypoint s HTTPS a $proxy odmítne start" test "$rc" != 0
  check "entrypoint s $proxy řekne proč" bash -c '[[ "$1" == *"TABORMAT_TRUSTED_PROXIES obsahuje"*"$2"* ]]' _ "$out" "$proxy"
done
rc=0; out="$(caddy_entry 203.0.113.10/32)" || rc=$?
check "entrypoint s HTTPS a přesnou adresou proxy (/32) Caddy spustí ($out)" test "$rc" = 0
set_env TABORMAT_TRUSTED_PROXIES 172.16.0.0/12
if run_install "$INST" "$WORK/install-wide.log" "${HOOKS[@]}"; then
  bad "install.sh s TABORMAT_TRUSTED_PROXIES=172.16.0.0/12 (obsahuje bránu) skončil úspěchem"
else
  check "install.sh se 172.16.0.0/12 skončí tím, že Caddy nenaběhl" has "$WORK/install-wide.log" "Caddy nenaběhl"
  check "… a vypíše důvod z logu Caddy" has "$WORK/install-wide.log" "TABORMAT_TRUSTED_PROXIES obsahuje 172.16.0.0/12"
fi
set_env TABORMAT_HTTP_BIND 127.0.0.1
set_env TABORMAT_TRUSTED_PROXIES gateway
run_install "$INST" "$WORK/install-bind3.log" "${HOOKS[@]}" || { cat "$WORK/install-bind3.log" >&2; bad "install.sh zpět na loopback selhal"; }
check "port HTTP Caddy je zase jen na 127.0.0.1" bash -c '[ -n "$1" ] && ! grep -qv "^127\.0\.0\.1:" <<< "$1"' _ "$(caddy_ports)"
check "/health přes Caddy vrací 200" test "$(http_status /health)" = 200
forget_clients

step "HTTP-only s výchozími porty vedle portů 80 a 443 obsazených na všech adresách (vlastní TLS proxy serveru)"
if docker run -d --label "tabormat-it.run=$RUN" -p 80:5000 -p 443:5000 registry:2 > /dev/null 2>&1; then
  say "Porty 80 a 443 na všech adresách drží pomocný kontejner."
else
  docker rm -fv $(docker ps -aq --filter "label=tabormat-it.run=$RUN" --filter status=created) > /dev/null 2>&1 || true
  say "Porty 80 a 443 pomocný kontejner nedostal: drží je už jiný proces tohoto stroje (to je i stav, který test chce)."
fi
PROXY_ENV=(TABORMAT_NO_PRUNE_TIMER=1)
if (exec 3<>/dev/tcp/127.0.0.1/8080) 2>/dev/null; then
  PROXY_ENV+=(TABORMAT_HTTP_PORT=0)
  say "Port 127.0.0.1:8080 je na tomto stroji obsazený: výchozí port HTTP (8080) ověřuje jen test-install-sh.sh, tady náhodný port."
fi
mkdir "$WORK/proxy"
cp "$SRC/install.sh" "$WORK/proxy/"
PROXY_INST="$WORK/proxy"
pdc() { docker compose -p "$PROXY_PROJECT" --project-directory "$PROXY_INST" -f "$PROXY_INST/compose.yml" "$@"; }
if run_install "$PROXY_INST" "$WORK/install-proxy.log" "${HOOKS[@]}" TABORMAT_DOMAIN="$DOMAIN" TABORMAT_ACME_EMAIL=it@example.com \
    TABORMAT_VERSION=1.0.0-rc.1 TABORMAT_HTTP_ONLY=1 TABORMAT_IMAGE="$REPO" TABORMAT_DOWNLOAD_BASE="file://$SRC" \
    TABORMAT_CHECKSUMS_URL="file://$WORK/SHA256SUMS" TABORMAT_PROJECT="$PROXY_PROJECT" "${PROXY_ENV[@]}"; then
  ok "install.sh --http-only s výchozími porty proběhl, i když 80 a 443 drží jiný proces"
  if (( ${#PROXY_ENV[@]} == 1 )); then
    check ".env: TABORMAT_HTTP_PORT=8080" test "$(sed -n 's/^TABORMAT_HTTP_PORT=//p' "$PROXY_INST/.env")" = 8080
    check "port HTTP Caddy je 127.0.0.1:8080" test "$(docker port "$(pdc ps -q caddy)" 80/tcp)" = 127.0.0.1:8080
  fi
  check ".env: TABORMAT_HTTPS_PORT=127.0.0.1: (volný port na loopbacku)" test "$(sed -n 's/^TABORMAT_HTTPS_PORT=//p' "$PROXY_INST/.env")" = "127.0.0.1:"
  check "port HTTPS Caddy je jen na 127.0.0.1" bash -c '[ -n "$1" ] && ! grep -qv "^127\.0\.0\.1:" <<< "$1"' _ "$(docker port "$(pdc ps -q caddy)" 443/tcp)"
  check "/health přes Caddy druhé instalace vrací 200" \
    test "$(curl -sS -o /dev/null -w '%{http_code}' --max-time 20 -H "Host: $DOMAIN" "http://$(docker port "$(pdc ps -q caddy)" 80/tcp | head -n 1)/health")" = 200
else
  cat "$WORK/install-proxy.log" >&2
  bad "install.sh --http-only s výchozími porty vedle obsazených 80 a 443 selhal"
fi
remove_project "$PROXY_PROJECT"
mapfile -t ids < <(docker ps -aq --filter "label=tabormat-it.run=$RUN")
if (( ${#ids[@]} > 0 )); then docker rm -fv "${ids[@]}" > /dev/null 2>&1 || true; fi

psql_val "CREATE TABLE it_marker (v text); INSERT INTO it_marker VALUES ('v1');" >/dev/null

# --- 2. updates -------------------------------------------------------------------------------------------------------
step "TABORMAT_IPV6=false a holé docker compose up -d (kontejnery ztratí jména služeb), opraví update.sh"
set_env TABORMAT_IPV6 false
tdc up -d > "$WORK/up-ipv6.log" 2>&1 || true
check "síť projektu je po holém up -d bez IPv6" test "$(network_ipv6)" = false
LOST_NAMES=""
for svc in tabormat postgres caddy; do
  if [[ " $(service_names "$svc") " != *" $svc "* ]]; then LOST_NAMES+="$svc "; fi
done
if [ -n "$LOST_NAMES" ]; then
  say "Holé up -d: kontejnery ${LOST_NAMES}jsou v nové síti bez jména své služby (chyba, kterou update.sh opravuje)."
else
  say "Holé up -d jména služeb v síti zachovalo (tato verze Compose chybu nemá)."
fi
step "update.sh 1.0.0-rc.2 (rc1 -> rc2)"
run_update "$WORK/update1.log" 1.0.0-rc.2 || { cat "$WORK/update1.log" >&2; bad "update.sh 1.0.0-rc.2 selhal"; }
if [ -n "$LOST_NAMES" ]; then check "update.sh pozná kontejnery bez jmen služeb a vytvoří je znovu" has "$WORK/update1.log" "Síť projektu se změnila"; fi
check "síť projektu zůstala bez IPv6" test "$(network_ipv6)" = false
for svc in tabormat postgres caddy; do check "služba $svc je v síti pod svým jménem" bash -c '[[ " $1 " == *" $2 "* ]]' _ "$(service_names "$svc")" "$svc"; done
check ".env: TABORMAT_VERSION=1.0.0-rc.2" test "$(env_value TABORMAT_VERSION)" = 1.0.0-rc.2
check ".env: TABORMAT_PREVIOUS_VERSION=1.0.0-rc.1" test "$(env_value TABORMAT_PREVIOUS_VERSION)" = 1.0.0-rc.1
check "kontejner aplikace běží z 1.0.0-rc.2" test "$(container_image)" = "$ID_RC2"
check "/health přes Caddy po aktualizaci vrací 200" test "$(http_status /health)" = 200
check "jedna záloha" test "$(backup_count)" = 1
FIRST="$(backup_of 1.0.0-rc.1)"
for f in tabormat.dump data.tar env manifest.txt; do check "záloha obsahuje $f" test -s "$INST/backups/$FIRST/$f"; done
check "složka záloh je jen pro vlastníka" test "$(stat -c %a "$INST/backups")" = 700
check "dump databáze jde přečíst (pg_restore -l)" bash -c 'docker compose --project-directory "$1" -f "$1/compose.yml" exec -T postgres pg_restore -l < "$2" > /dev/null' \
  _ "$INST" "$INST/backups/$FIRST/tabormat.dump"
check "data.tar obsahuje setup-token z /data" bash -c 'tar -tf "$1" | grep -qx "./setup-token"' _ "$INST/backups/$FIRST/data.tar"
check "manifest nese verzi" grep -qx 'version=1.0.0-rc.1' "$INST/backups/$FIRST/manifest.txt"
check "data v databázi přežila aktualizaci" test "$(psql_val 'SELECT string_agg(v, $$,$$ ORDER BY v) FROM it_marker')" = v1
check "/data přežila aktualizaci (stejný setup token)" test "$(tdc exec -T tabormat cat /data/setup-token < /dev/null | tr -d '\r\n')" = "$TOKEN"
psql_val "INSERT INTO it_marker VALUES ('v2');" >/dev/null

step "TABORMAT_IPV6=true zpět, opraví install.sh"
set_env TABORMAT_IPV6 true
run_install "$INST" "$WORK/install-ipv6.log" "${HOOKS[@]}" || { cat "$WORK/install-ipv6.log" >&2; bad "install.sh po změně TABORMAT_IPV6 selhal"; }
check "install.sh pozná změněnou síť a vytvoří kontejnery znovu" has "$WORK/install-ipv6.log" "Síť projektu se změnila"
check "síť projektu má zase IPv6" test "$(network_ipv6)" = true
check "/health přes Caddy po novém vytvoření kontejnerů vrací 200" test "$(http_status /health)" = 200
check "data v databázi přežila nové vytvoření kontejnerů" test "$(psql_val 'SELECT string_agg(v, $$,$$ ORDER BY v) FROM it_marker')" = v1,v2

step "TABORMAT_IPV6=false v .env a update.sh patch (kanál z registru: 1.0.0-rc.2 -> 1.0.0)"
set_env TABORMAT_IPV6 false
run_update "$WORK/update2.log" patch || { cat "$WORK/update2.log" >&2; bad "update.sh patch selhal"; }
check "update.sh pozná změněnou síť (TABORMAT_IPV6) a vytvoří kontejnery znovu" has "$WORK/update2.log" "Síť projektu se změnila"
check "síť projektu je bez IPv6" test "$(network_ipv6)" = false
check "/health přes Caddy po aktualizaci vrací 200" test "$(http_status /health)" = 200
check ".env: TABORMAT_VERSION=1.0.0" test "$(env_value TABORMAT_VERSION)" = 1.0.0
check "kontejner aplikace běží z 1.0.0" test "$(container_image)" = "$ID_100"
check "dvě zálohy" test "$(backup_count)" = 2
check "starší image 1.0.0-rc.1 je uklizený" bash -c '! docker image inspect "$1" > /dev/null 2>&1' _ "$REPO:1.0.0-rc.1"
check "předchozí image 1.0.0-rc.2 zůstal pro návrat" bash -c 'docker image inspect "$1" > /dev/null 2>&1' _ "$REPO:1.0.0-rc.2"
check "novější image 1.0.1 (zatím nevydaný) úklid nechal" bash -c 'docker image inspect "$1" > /dev/null 2>&1' _ "$REPO:1.0.1"
psql_val "INSERT INTO it_marker VALUES ('v3');" >/dev/null

step ".env bez TABORMAT_IPV6 (instalace z doby před ní) a update.sh patch bez novější verze: hodnotu doplní zkouška Dockeru"
sed -i '/^TABORMAT_IPV6=/d' "$INST/.env"
check ".env je bez TABORMAT_IPV6" bash -c '! grep -q "^TABORMAT_IPV6=" "$1"' _ "$INST/.env"
check "síť projektu je před převodem bez IPv6" test "$(network_ipv6)" = false
run_update "$WORK/update-ipv6env.log" patch || { cat "$WORK/update-ipv6env.log" >&2; bad "update.sh s .env bez TABORMAT_IPV6 selhal"; }
check "update.sh převedl .env a ohlásil to" has "$WORK/update-ipv6env.log" "Převedeno .env (hodnoty, které čte compose.yml): TABORMAT_IPV6=true."
# The probe of update.sh is the one of install.sh, which wrote true on this machine (checked after the installation).
check ".env: TABORMAT_IPV6=true (Docker tohoto stroje vytvoří síť s IPv6)" test "$(env_value TABORMAT_IPV6)" = true
check "update.sh pozná změněnou síť a vytvoří kontejnery znovu" has "$WORK/update-ipv6env.log" "Síť projektu se změnila"
check "síť projektu má po převodu IPv6" test "$(network_ipv6)" = true
for svc in tabormat postgres caddy; do check "služba $svc je v síti pod svým jménem" bash -c '[[ " $1 " == *" $2 "* ]]' _ "$(service_names "$svc")" "$svc"; done
check "bez novější verze se neaktualizovalo" has "$WORK/update-ipv6env.log" "Žádná novější verze"
check "kontejner aplikace běží dál z 1.0.0" test "$(container_image)" = "$ID_100"
check "/health přes Caddy po převodu vrací 200" test "$(http_status /health)" = 200
check "kontrola zdraví image hlásí aplikaci jako healthy" app_becomes_healthy 180
check "data v databázi přežila převod" test "$(psql_val 'SELECT string_agg(v, $$,$$ ORDER BY v) FROM it_marker')" = v1,v2,v3
check "převod nezálohoval" test "$(backup_count)" = 2

step "update.sh bez novější verze, se stejnou a se starší verzí (a retence záloh starších než 90 dní)"
# A backup older than 90 days goes on every run, an update or not and however few backups there are; one of 89 days stays.
OLD_BACKUP="20200101T000000Z_0.0.1"
YOUNG_BACKUP="$(date -u -d "@$(( $(date -u +%s) - 89 * 86400 ))" +%Y%m%dT%H%M%SZ)_0.0.2"
for b in "$OLD_BACKUP" "$YOUNG_BACKUP"; do mkdir "$INST/backups/$b"; printf 'version=%s\n' "${b#*_}" > "$INST/backups/$b/manifest.txt"; done
run_update "$WORK/update3.log" patch || bad "update.sh patch bez novější verze skončil chybou"
check "bez novější verze nic nedělá" has "$WORK/update3.log" "Žádná novější verze"
check "záloha starší než 90 dní je smazaná i bez aktualizace a pod TABORMAT_BACKUP_KEEP" test ! -e "$INST/backups/$OLD_BACKUP"
check "smazání staré zálohy je ohlášené" has "$WORK/update3.log" "Retence: smazána záloha $OLD_BACKUP (starší než 90 dní)"
check "záloha stará 89 dní zůstala" test -d "$INST/backups/$YOUNG_BACKUP"
check "zálohy z aktualizací zůstaly" test -d "$INST/backups/$FIRST"
rm -rf -- "${INST:?}/backups/$YOUNG_BACKUP"
run_update "$WORK/update4.log" 1.0.0 || bad "update.sh na běžící verzi skončil chybou"
check "na běžící verzi nic nedělá" has "$WORK/update4.log" "Už běží verze 1.0.0"
if run_update "$WORK/update5.log" 1.0.0-rc.2; then bad "update.sh na starší verzi skončil úspěchem"; else
  check "starší verzi odmítne" has "$WORK/update5.log" "je starší než běžící"
fi
check "žádná z nich nezálohovala" test "$(backup_count)" = 2

step "update.sh patch na rozbitou 1.0.1 (návrat na 1.0.0, retence 2 zálohy)"
publish 1.0.1
if run_update "$WORK/update6.log" patch TABORMAT_BACKUP_KEEP=2 TABORMAT_HEALTH_TIMEOUT=120; then
  bad "aktualizace na rozbitý image skončila úspěchem"
else
  check "selhání je ohlášené" has "$WORK/update6.log" "AKTUALIZACE SELHALA"
  check "předchozí verze znovu běží" has "$WORK/update6.log" "Předchozí verze 1.0.0 znovu běží"
  check "databáze se nezměnila, obnova není potřeba" has "$WORK/update6.log" "Databáze zůstala beze změny"
fi
check ".env: TABORMAT_VERSION zpět na 1.0.0" test "$(env_value TABORMAT_VERSION)" = 1.0.0
check ".env: TABORMAT_FAILED_VERSION=1.0.1" test "$(env_value TABORMAT_FAILED_VERSION)" = 1.0.1
check "kontejner aplikace běží z 1.0.0" test "$(container_image)" = "$ID_100"
check "/health přes Caddy po návratu vrací 200" test "$(http_status /health)" = 200
check "retence nechala 2 zálohy" test "$(backup_count)" = 2
check "retence smazala nejstarší zálohu" test ! -e "$INST/backups/$FIRST"
check "data po návratu nezměněná" test "$(psql_val 'SELECT string_agg(v, $$,$$ ORDER BY v) FROM it_marker')" = v1,v2,v3

step "update.sh patch znovu (selhaná verze se přeskočí)"
run_update "$WORK/update7.log" patch || bad "update.sh patch po selhání skončil chybou"
check "selhanou verzi automaticky nezkouší" has "$WORK/update7.log" "selhala"
check "a nezálohuje" test "$(backup_count)" = 2

step "update.sh 1.0.2, která zapíše migraci a spadne (návrat na 1.0.0 s příkazy obnovy)"
# 1.0.2 records a migration of its own, as a new version that migrates and then fails would, and exits.
cat > "$WORK/it-entrypoint" <<'EOS'
#!/bin/bash
export PGPASSWORD="$POSTGRES_PASSWORD"
psql -h postgres -U tabormat -d tabormat -qc "INSERT INTO \"__EFMigrationsHistory\" VALUES ('99991231000000_ItBroken', '0') ON CONFLICT DO NOTHING"
exit 1
EOS
chmod 755 "$WORK/it-entrypoint"
variant 1.0.2 'ENTRYPOINT ["/usr/local/bin/it-entrypoint"]' "$WORK/it-entrypoint"
publish 1.0.2
if run_update "$WORK/update8.log" 1.0.2 TABORMAT_BACKUP_KEEP=2 TABORMAT_HEALTH_TIMEOUT=120; then
  bad "aktualizace na 1.0.2 skončila úspěchem"
else
  check "selhání je ohlášené" has "$WORK/update8.log" "AKTUALIZACE SELHALA"
  check "předchozí verze znovu běží" has "$WORK/update8.log" "Předchozí verze 1.0.0 znovu běží"
  check "update.sh pozná změněnou databázi" has "$WORK/update8.log" "stihla změnit databázi"
fi
check "kontejner aplikace běží z 1.0.0" test "$(container_image)" = "$ID_100"
check ".env: TABORMAT_FAILED_VERSION=1.0.2" test "$(env_value TABORMAT_FAILED_VERSION)" = 1.0.2
check "retence nechala 2 zálohy" test "$(backup_count)" = 2

# --- 3. restore -------------------------------------------------------------------------------------------------------
step "Obnova zálohy příkazy, které vypsal update.sh"
# The indented lines after "Obnova zálohy backups/…" in the output of update.sh, run as they are.
awk '/^Obnova zálohy backups\//{f = 1; next} f && /^  /{sub(/^  /, ""); print; next} f{exit}' "$WORK/update8.log" > "$WORK/restore.sh"
check "update.sh vypsal příkazy obnovy" grep -q 'pg_restore' "$WORK/restore.sh"
psql_val "INSERT INTO it_marker VALUES ('v4');" >/dev/null
check "soubor v /data vytvořený po záloze" bash -c 'docker compose --project-directory "$1" -f "$1/compose.yml" exec -T tabormat bash -c "echo after-backup > /data/it-after-backup" < /dev/null' _ "$INST"
( cd "$INST" && bash -euo pipefail "$WORK/restore.sh" > "$WORK/restore.log" 2>&1 < /dev/null ) \
  || { cat "$WORK/restore.log" >&2; bad "obnova zálohy selhala"; }
for (( i = 0; i < 60; i++ )); do
  if [ "$(http_status /health 2>/dev/null)" = 200 ]; then break; fi
  sleep 3
done
check "/health po obnově vrací 200" test "$(http_status /health)" = 200
check "databáze je ve stavu zálohy (v1, v2, v3; v4 z doby po záloze zmizel)" test "$(psql_val 'SELECT string_agg(v, $$,$$ ORDER BY v) FROM it_marker')" = v1,v2,v3
# shellcheck disable=SC2016 # $$…$$ is a quote of PostgreSQL
check "migrace zapsaná 1.0.2 po obnově zmizela" test "$(psql_val 'SELECT count(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" = $$99991231000000_ItBroken$$')" = 0
check "/data je ve stavu zálohy (soubor z doby po záloze zmizel)" bash -c 'docker compose --project-directory "$1" -f "$1/compose.yml" exec -T tabormat bash -c "[ ! -e /data/it-after-backup ]" < /dev/null' _ "$INST"
check "/data je ve stavu zálohy (setup token zůstal)" test "$(tdc exec -T tabormat cat /data/setup-token < /dev/null | tr -d '\r\n')" = "$TOKEN"
check "nastavení po obnově dál čeká" bash -c '[[ "$1" == *"\"available\":true"* ]]' _ "$(http_body /api/setup/status)"

step "Obnova téže zálohy skriptem restore.sh (--force)"
BACKUP="$(sed -n 's|.*< backups/\([^/]*\)/tabormat\.dump$|\1|p' "$WORK/restore.sh" | head -n 1)"
check "update.sh vypsal jméno zálohy" test -n "$BACKUP"
check "záloha z výpisu update.sh je ve složce backups/" test -d "$INST/backups/$BACKUP"
check "restore.sh je spustitelný" test -x "$INST/restore.sh"
psql_val "INSERT INTO it_marker VALUES ('v5');" >/dev/null
check "soubor v /data vytvořený před obnovou skriptem" bash -c 'docker compose --project-directory "$1" -f "$1/compose.yml" exec -T tabormat bash -c "echo before-script > /data/it-before-script" < /dev/null' _ "$INST"
TABORMAT_HEALTH_TIMEOUT=180 "$INST/restore.sh" "$BACKUP" --force > "$WORK/restore-sh.log" 2>&1 < /dev/null \
  || { cat "$WORK/restore-sh.log" >&2; bad "restore.sh --force selhal"; }
check "restore.sh ohlásil obnovu" has "$WORK/restore-sh.log" "OBNOVA OK"
check "/health po obnově skriptem vrací 200" test "$(http_status /health)" = 200
check "databáze je ve stavu zálohy (v5 zmizel)" test "$(psql_val 'SELECT string_agg(v, $$,$$ ORDER BY v) FROM it_marker')" = v1,v2,v3
check "/data je ve stavu zálohy (soubor před obnovou skriptem zmizel)" bash -c 'docker compose --project-directory "$1" -f "$1/compose.yml" exec -T tabormat bash -c "[ ! -e /data/it-before-script ]" < /dev/null' _ "$INST"

step "Caddyfile v režimu HTTPS"
check "caddy validate s automatickým HTTPS (bez proxy, jak ho zapíše install.sh)" bash -c 'docker compose --project-directory "$1" -f "$1/compose.yml" run --rm --no-deps -T -e CADDY_SITE_SCHEME= -e CADDY_TRUSTED_PROXIES= caddy caddy validate --config /etc/caddy/Caddyfile --adapter caddyfile > /dev/null 2>&1 < /dev/null' _ "$INST"

step "Paměť kontejnerů"
check "mez paměti aplikace 2g z compose.yml" test "$(docker inspect -f '{{.HostConfig.Memory}}' "$(tdc ps -q tabormat | head -n 1)")" = 2147483648
mapfile -t ids < <(tdc ps -q)
docker stats --no-stream --format '{{.Name}} {{.MemUsage}}' "${ids[@]}" || true
for svc in tabormat postgres caddy; do
  # cgroup v2: the highest use since the container started (startup and migrations included); absent on older kernels.
  peak="$(tdc exec -T "$svc" cat /sys/fs/cgroup/memory.peak < /dev/null 2>/dev/null | tr -d '\r\n' || true)"
  if [[ "$peak" =~ ^[0-9]+$ ]]; then say "$svc: nejvyšší spotřeba od startu $(( peak / 1048576 )) MiB"; fi
done

say ""
say "Výsledek: $PASSED v pořádku, $FAILURES chyb ($SECONDS s)."
(( FAILURES == 0 ))
