#!/usr/bin/env bash
# Updates a Tabormat installation made by install.sh (README.md next to this file): backs up the database, /data and .env,
# starts the new version, checks /health and returns to the previous version when the new one does not come up.
#
#   update.sh [X.Y.Z | X.Y.Z-rc.N | patch | minor | latest | prune]        (default: minor)
#
#   X.Y.Z    exactly this version (a release candidate too)
#   patch    the newest X.Y.* of the running X.Y (the systemd timer tabormat-update uses this)
#   minor    the newest X.*.* of the running major version
#   latest   the newest release, a new major version included
#   prune    only the retention of the backups below (no registry, no backup, no restart, no change of .env, no setting of an
#            update and no Docker needed), for the daily timer tabormat-prune that install.sh enables
# A channel picks only released versions (never -rc.N) and skips a version whose update failed before
# (TABORMAT_FAILED_VERSION in .env); nothing newer = exit 0 without a backup or a restart. A version older than the running
# one is refused: going back after a migration means restoring a backup (README.md).
#
# Every run but prune first brings .env to what compose.yml reads: TABORMAT_HTTP_ONLY becomes 1 or empty (0, false and no are off,
# Compose would take any value for true), TABORMAT_SITE_SCHEME follows it, HTTP only gets TABORMAT_HTTP_BIND=127.0.0.1 and
# TABORMAT_TRUSTED_PROXIES=gateway when they are empty (a .env of an older version), and a bind outside the loopback without
# proxies is refused; a .env without TABORMAT_IPV6 (from before it) gets true when Docker makes a network with IPv6 (the probe of
# install.sh), false otherwise, and a value it has stays. Then, when the network of the project changed (TABORMAT_IPV6, an edited
# compose.yml) or a plain `docker compose up -d` applied such a change already, every container is made again (down, up -d) and the
# running version must answer before anything else happens: Compose puts a container it does not recreate into a new network without
# its service name.
# After such a start Caddy must stay up too (its entrypoint refuses proxies that hold the gateway of the project network outside HTTP
# only on the loopback). .env is read as Compose reads it (`export`, indented lines, a comment after " #"). The lock against a parallel
# run is the folder of the installation itself.
#
# Backup before every update: backups/<UTC time>_<running version>/ with tabormat.dump (pg_dump -Fc), data.tar (/data of the
# application without /data/backups), env (a copy of .env, which holds the keys) and manifest.txt. The newest
# TABORMAT_BACKUP_KEEP (10) are kept, and none older than 90 days by the UTC time in its name: that limit is checked on every run,
# an update or not (the daily timer tabormat-prune keeps it), because the privacy policy of the organization promises it. The
# backups hold personal data of children and the keys: the folder is readable by its owner only.
#
# Exit code 0 = updated or nothing to do, 1 = error (nothing changed, or the previous version runs again).
set -euo pipefail
umask 077
export LC_ALL=C

SELF="$(readlink -f "${BASH_SOURCE[0]}")"
DIR="$(dirname "$SELF")"
ENV_FILE="$DIR/.env"
readonly DEFAULT_IMAGE="ghcr.io/macek-systemart/tabormat"
readonly RE_VERSION='^[0-9]+\.[0-9]+\.[0-9]+(-rc\.[0-9]+)?$'
readonly RE_STABLE='^[0-9]+\.[0-9]+\.[0-9]+$'
readonly RE_BACKUP='^[0-9]{8}T[0-9]{6}Z_'
readonly RE_BIND='^(([0-9]{1,3}\.){3}[0-9]{1,3}|\[?[0-9A-Fa-f:]*:[0-9A-Fa-f:.]*\]?)$'
readonly RE_PROXY='^(private_ranges|[0-9A-Fa-f.:]+(/[0-9]{1,3})?)$'
# The copies of the database live at most this long (90 days, like the dumps the application makes).
readonly BACKUP_MAX_AGE_DAYS=90

# Output survives a closed terminal (a dropped SSH session must not stop the update halfway).
say() { printf '%s\n' "$*" || true; }
# shellcheck disable=SC2329 # used by cleanup, which the EXIT trap invokes
warn() { printf 'VAROVÁNÍ: %s\n' "$*" >&2 || true; }
die() { printf 'CHYBA: %s\n' "$*" >&2 || true; exit 1; }

usage() {
  cat <<'EOF'
Použití: update.sh [VERZE | patch | minor | latest | prune]
  X.Y.Z, X.Y.Z-rc.N  přesně tato verze
  patch              nejnovější opravná verze X.Y.* běžící verze (automatická aktualizace)
  minor              nejnovější X.*.* běžící hlavní verze (výchozí)
  latest             nejnovější vydaná verze včetně nové hlavní verze
  prune              jen smaže zálohy starší než 90 dní (denní běh bez automatických aktualizací)
Před aktualizací se zálohuje databáze, /data a .env do backups/. Když nová verze nenaběhne, vrátí se předchozí.
Zálohy starší než 90 dní maže každé spuštění, i bez nové verze.
EOF
}

# --- cleanup ----------------------------------------------------------------------------------------------------------
WORK=""
RESTART_APP=0
# The folder of a backup being made: removed when the script ends before it is finished (a half-made dump holds personal data too).
PARTIAL=""
# shellcheck disable=SC2329 # invoked by the EXIT trap
cleanup() {
  local rc=$?
  trap - EXIT
  if (( RESTART_APP )); then
    dc start tabormat >/dev/null 2>&1 || warn "aplikaci se nepodařilo znovu spustit (docker compose start tabormat)"
  fi
  if [ -n "$WORK" ]; then rm -rf -- "$WORK"; fi
  if [ -n "$PARTIAL" ]; then rm -rf -- "$PARTIAL"; fi
  exit "$rc"
}
trap cleanup EXIT

# --- .env -------------------------------------------------------------------------------------------------------------
# env_read <file> <key> [default]: the value of the key as Compose reads .env (checked with `docker compose config`): the last line of the
# key wins, with or without `export` and spaces around the key and "=" (or ":"); a quoted value without its quotes and what follows them,
# an unquoted one up to " #" (a comment) and without spaces at its end. Compose also expands $VAR and escapes in "…": the values the
# scripts decide on are checked against patterns without $ and \, so such a value is refused, never read differently.
env_read() {
  local file="$1" key="$2" def="${3:-}" val=""
  if [ -f "$file" ]; then
    val="$(awk -v k="$key" -v sq="'" '
      { sub(/\r$/, ""); line = $0; sub(/^[ \t]+/, "", line); sub(/^export[ \t]+/, "", line) }
      substr(line, 1, length(k)) != k { next }
      { rest = substr(line, length(k) + 1) }
      rest !~ /^[ \t]*[=:]/ { next }
      {
        sub(/^[ \t]*[=:][ \t]*/, "", rest); q = substr(rest, 1, 1)
        if ((q == "\"" || q == sq) && index(substr(rest, 2), q)) { v = substr(rest, 2); v = substr(v, 1, index(v, q) - 1) }
        else { if (index(rest, " #")) rest = substr(rest, 1, index(rest, " #") - 1); sub(/[ \t]+$/, "", rest); v = rest }
        out = v
      }
      END { printf "%s", out }' "$file")"
  fi
  if [ -n "$val" ]; then printf '%s' "$val"; else printf '%s' "$def"; fi
}

# env_keys <file>: every key of .env as Compose reads them (with `export`, indented, a bare key that takes the value of the environment).
env_keys() {
  awk '{ sub(/\r$/, ""); sub(/^[ \t]+/, ""); sub(/^export[ \t]+/, "") }
    match($0, /^[A-Za-z_][A-Za-z0-9_]*/) && substr($0, RLENGTH + 1) ~ /^[ \t]*([=:]|$)/ { print substr($0, 1, RLENGTH) }' "$1" | sort -u
}

# env_set <key> <value>: replaces every line of the key in .env, in any form Compose reads (`export`, indented, a bare key), or appends
# it, and keeps the rest of the file.
env_set() {
  local key="$1" val="$2" tmp
  [[ "$val" =~ ^[A-Za-z0-9._:/+=@-]*$ ]] || die "interní chyba: nepovolená hodnota pro $key"
  tmp="$(mktemp "$ENV_FILE.XXXXXX")"
  awk -v k="$key" -v v="$val" 'BEGIN { done = 0 }
    { line = $0; sub(/\r$/, "", line); sub(/^[ \t]+/, "", line); sub(/^export[ \t]+/, "", line) }
    substr(line, 1, length(k)) == k && substr(line, length(k) + 1) ~ /^[ \t]*([=:]|$)/ { print k "=" v; done = 1; next }
    { print }
    END { if (!done) print k "=" v }' "$ENV_FILE" > "$tmp"
  chmod 600 "$tmp"
  mv -f "$tmp" "$ENV_FILE"
  ENV_KEYS+=("$key")
}

# setting <key> <default>: a variable of the environment wins (a one-off run), then .env, then the default.
setting() {
  local v="${!1:-}"
  if [ -z "$v" ]; then v="$(env_read "$ENV_FILE" "$1" "$2")"; fi
  printf '%s' "$v"
}

ENV_KEYS=()
# dc: docker compose over the installation. The variables of .env are removed from the environment of the call, so .env is the
# only source of the configuration (Compose would otherwise prefer a variable of the shell, e.g. an old TABORMAT_VERSION).
dc() {
  (
    for k in "${ENV_KEYS[@]}"; do unset "$k" 2>/dev/null || true; done
    unset COMPOSE_FILE COMPOSE_PROFILES COMPOSE_PROJECT_NAME COMPOSE_ENV_FILES
    exec docker compose --project-directory "$DIR" -f "$DIR/compose.yml" "$@"
  )
}

# --- versions and the registry ----------------------------------------------------------------------------------------
# version_key <x.y.z[-rc.N]>: a string that sorts like the versions (a release after its release candidates).
version_key() {
  local v="$1" base pre="" ma mi pa
  base="${v%%-*}"
  if [ "$base" != "$v" ]; then pre="${v##*.}"; fi
  IFS=. read -r ma mi pa <<< "$base"
  if [ -n "$pre" ]; then
    printf '%09d.%09d.%09d.0.%09d' "$((10#$ma))" "$((10#$mi))" "$((10#$pa))" "$((10#$pre))"
  else
    printf '%09d.%09d.%09d.1.%09d' "$((10#$ma))" "$((10#$mi))" "$((10#$pa))" 0
  fi
}

# registry_tags <image>: every tag of the repository of the image, one per line (Docker Registry HTTP API v2; an anonymous pull
# token when the registry asks for one, pages followed through the Link header). Called in a command substitution: its
# files live in WORK, which the main shell removes.
registry_tags() {
  local image="$1" host path scheme url code challenge realm service scope token="" next pages=0
  local auth=()
  host="${image%%/*}"; path="${image#*/}"
  if [ "$host" = "$image" ] || [[ "$host" != *.* && "$host" != *:* && "$host" != localhost ]]; then
    die "obraz $image není v registru s adresou (např. ghcr.io/…); zadejte přesnou verzi"
  fi
  case "$host" in localhost|localhost:*|127.*) scheme=http ;; *) scheme=https ;; esac
  url="$scheme://$host/v2/$path/tags/list?n=1000"
  while [ -n "$url" ]; do
    pages=$((pages + 1))
    (( pages <= 100 )) || die "registr vrací příliš mnoho stránek značek"
    code="$(curl -sS --max-time 30 -D "$WORK/headers" -o "$WORK/body" -w '%{http_code}' ${auth[@]+"${auth[@]}"} "$url")" \
      || die "registr $host nejde kontaktovat"
    if [ "$code" = 401 ] && (( ${#auth[@]} == 0 )); then
      challenge="$(grep -i '^www-authenticate:' "$WORK/headers" | head -n 1 | tr -d '\r')"
      realm="$(printf '%s' "$challenge" | sed -n 's/.*realm="\([^"]*\)".*/\1/p')"
      service="$(printf '%s' "$challenge" | sed -n 's/.*service="\([^"]*\)".*/\1/p')"
      scope="$(printf '%s' "$challenge" | sed -n 's/.*scope="\([^"]*\)".*/\1/p')"
      [ -n "$realm" ] || die "registr $host chce přihlášení, které skript neumí (obraz musí být veřejný)"
      token="$(curl -fsS --max-time 30 -G "$realm" --data-urlencode "service=$service" \
        --data-urlencode "scope=${scope:-repository:$path:pull}" | sed -n 's/.*"token"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p')" \
        || die "registr $host nevydal přístupový token"
      [ -n "$token" ] || die "registr $host nevydal přístupový token"
      auth=(-H "Authorization: Bearer $token")
      continue
    fi
    [ "$code" = 200 ] || die "registr $host odpověděl na seznam značek kódem $code"
    # The body is one line without its newline: the last tag of a page ends with one here, or it would run into the first of the next page.
    tr -d '\r\n' < "$WORK/body" | sed -n 's/.*"tags"[[:space:]]*:[[:space:]]*\[\([^]]*\)\].*/\1/p' | { tr ',' '\n'; echo; } \
      | sed -n 's/^[[:space:]]*"\([^"]*\)"[[:space:]]*$/\1/p'
    next="$(tr -d '\r' < "$WORK/headers" | sed -n 's/^[Ll][Ii][Nn][Kk]:[[:space:]]*<\([^>]*\)>.*rel="next".*/\1/p' | head -n 1)"
    case "$next" in
      "") url="" ;;
      /*) url="$scheme://$host$next" ;;
      "$scheme://$host/"*) url="$next" ;;
      *) die "registr $host odkazuje na další stránku mimo sebe" ;;
    esac
  done
}

# pick_channel <channel> <current> <tags>: the newest released version the channel allows (empty when there is none).
pick_channel() {
  local channel="$1" current="$2" tags="$3" major minor tag key best="" best_key=""
  IFS=. read -r major minor _ <<< "${current%%-*}"
  while IFS= read -r tag; do
    [[ "$tag" =~ $RE_STABLE ]] || continue
    case "$channel" in
      patch) [[ "$tag" == "$major.$minor."* ]] || continue ;;
      minor) [[ "$tag" == "$major."* ]] || continue ;;
    esac
    key="$(version_key "$tag")"
    if [[ -z "$best" || "$key" > "$best_key" ]]; then best="$tag"; best_key="$key"; fi
  done <<< "$tags"
  printf '%s' "$best"
}

# --- the running stack ------------------------------------------------------------------------------------------------
# image_id <ref>: the image of the reference, pulled first when it is not on this machine (a version tag never moves, so an
# image that is here is the one of the release; a local build works without a registry).
image_id() {
  if ! docker image inspect "$1" >/dev/null 2>&1; then
    say "Stahuji $1…" >&2
    docker pull "$1" >/dev/null || die "image $1 nejde stáhnout"
  fi
  docker image inspect -f '{{.Id}}' "$1"
}

# app_get <path>: the response of the application to GET <path>, asked inside its container (its port is not public).
app_get() {
  # shellcheck disable=SC2016 # $1 is expanded by the bash in the container
  dc exec -T tabormat bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET %s HTTP/1.0\r\nHost: localhost\r\n\r\n" "$1" >&3 && cat <&3' \
    _ "$1" 2>/dev/null < /dev/null
}

app_healthy() {
  local r
  r="$(app_get /health)" || return 1
  [[ "$r" =~ ^HTTP/1\.[01]\ 200\  ]]
}

# wait_app <seconds> <image id>: 0 once the container of the image answers 200 on /health; WAIT_FAIL says why not. A container
# that exits or restarts three times fails at once instead of waiting for the timeout.
WAIT_FAIL=""
wait_app() {
  local deadline=$((SECONDS + $1)) want="$2" cid state image
  WAIT_FAIL=""
  while :; do
    cid="$(dc ps -a -q tabormat 2>/dev/null | head -n 1)"
    if [ -n "$cid" ]; then
      image="$(docker inspect -f '{{.Image}}' "$cid" 2>/dev/null || true)"
      if [ "$image" != "$want" ]; then WAIT_FAIL="kontejner aplikace běží z jiného image ($image)"; return 1; fi
      if app_healthy; then return 0; fi
      state="$(docker inspect -f '{{.State.Status}} {{.RestartCount}}' "$cid" 2>/dev/null || true)"
      case "$state" in
        exited*|dead*) WAIT_FAIL="kontejner aplikace skončil ($state)"; return 1 ;;
      esac
      if [[ "${state#* }" =~ ^[0-9]+$ ]] && (( ${state#* } >= 3 )); then WAIT_FAIL="aplikace se opakovaně restartuje"; return 1; fi
    fi
    if (( SECONDS >= deadline )); then WAIT_FAIL="aplikace neodpověděla na /health do $1 s"; return 1; fi
    sleep 3
  done
}

wait_postgres() {
  local i
  dc up -d --no-recreate postgres >/dev/null 2>&1 || true
  for (( i = 0; i < 60; i++ )); do
    if dc exec -T postgres pg_isready -h 127.0.0.1 -U tabormat -d tabormat >/dev/null 2>&1 < /dev/null; then return 0; fi
    sleep 2
  done
  die "databáze neběží (docker compose logs postgres)"
}

# last_migration: the newest applied migration of the application (empty when the table does not exist).
last_migration() {
  dc exec -T postgres psql -U tabormat -d tabormat -Atqc \
    'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1' 2>/dev/null < /dev/null || true
}

# --- the network of the project ---------------------------------------------------------------------------------------
# ipv6_works: 0 when Docker makes a network with IPv6 and no subnet of its own (what compose.yml asks for with TABORMAT_IPV6=true:
# Docker 27+ allocates a ULA subnet, the kernel and the daemon must allow IPv6). Tried with a throw-away network, removed at once.
ipv6_works() {
  local probe="tabormat-ipv6-probe-$$-$RANDOM"
  docker network create --ipv6 "$probe" >/dev/null 2>&1 || return 1
  docker network rm "$probe" >/dev/null 2>&1 || warn "zkušební síť $probe se nepodařilo smazat (docker network rm $probe)"
  return 0
}

# convert_ipv6_env: an .env from before TABORMAT_IPV6 gets the value install.sh writes (true only when Docker makes a network with IPv6).
# compose.yml reads a missing key as false, and a network without IPv6 hands every visitor over IPv6 to Caddy from the gateway of the
# project network (one shared limit of sign-ins). A key .env already has (empty too) stays as it is; stack_needs_recreate then makes a
# changed network again. A daemon that does not answer is no answer about IPv6 (a false written then would stay): the run stops.
convert_ipv6_env() {
  local v=false
  if env_keys "$ENV_FILE" | grep -x TABORMAT_IPV6 >/dev/null; then return 0; fi
  docker version --format '{{.Server.Version}}' >/dev/null 2>&1 \
    || die "Docker neběží, nebo k němu nemáte přístup (spusťte jako root, nebo přidejte uživatele do skupiny docker)."
  if ipv6_works; then v=true; fi
  env_set TABORMAT_IPV6 "$v"
  say "Převedeno .env (hodnoty, které čte compose.yml): TABORMAT_IPV6=$v."
  if [ "$v" = false ]; then
    warn "Docker na tomto serveru nevytvoří síť s IPv6 (potřeba Docker 27+ a jádro s IPv6): instance běží jen na IPv4 (TABORMAT_IPV6=false); záznam AAAA domény nemějte, spojení přes IPv6 by Docker předal z brány sítě projektu."
  fi
}

# stack_needs_recreate: 0 (the reason in RECREATE_WHY) when the network of the project has another IPv6 than compose.yml with .env
# gives it, or a container of the project is not in it under the name of its service. Compose makes a changed network again and
# puts a container it does not recreate back into it without that name (the application then cannot resolve postgres); a single
# `up -d` of one service even leaves the container out of the network. Only making every container again keeps the names.
RECREATE_WHY=""
stack_needs_recreate() {
  local cfg net want have id svc names
  RECREATE_WHY=""
  cfg="$(dc config 2>/dev/null)" || return 1
  net="$(printf '%s\n' "$cfg" | awk '/^networks:/ { n = 1; next } n && /^[^ ]/ { n = 0 } n && /^  default:/ { d = 1; next }
    d && /^  [^ ]/ { d = 0 } d && $1 == "name:" { print $2; exit }')"
  want="$(printf '%s\n' "$cfg" | awk '/^networks:/ { n = 1; next } n && /^[^ ]/ { n = 0 } n && /^  default:/ { d = 1; next }
    d && /^  [^ ]/ { d = 0 } d && $1 == "enable_ipv6:" { print $2; exit }')"
  [ -n "$net" ] || return 1
  have="$(docker network inspect -f '{{.EnableIPv6}}' "$net" 2>/dev/null || true)"
  [ -n "$have" ] || return 1
  if [ "$have" != "${want:-false}" ]; then RECREATE_WHY="IPv6 sítě $net: $have -> ${want:-false}"; return 0; fi
  while IFS= read -r id; do
    [ -n "$id" ] || continue
    # A container of `docker compose run` carries the label of its service but never its name in the network.
    # A failed inspect (the container is gone, a Docker that does not know the template) is "unknown", never a reason to recreate; an
    # empty answer is a container outside the network. Only .Aliases, which carries the name of the service in every Docker: .DNSNames is
    # unknown to a Docker CLI before 25, which then fails the whole template.
    svc="$(docker inspect -f '{{index .Config.Labels "com.docker.compose.service"}} {{index .Config.Labels "com.docker.compose.oneoff"}}' "$id" 2>/dev/null)" || return 1
    if [[ "$svc" == *" True" ]]; then continue; fi
    svc="${svc%% *}"
    names="$(docker inspect -f "{{with index .NetworkSettings.Networks \"$net\"}}{{.Aliases}}{{end}}" "$id" 2>/dev/null)" || return 1
    names=" ${names//[\[\]]/ } "
    if [ -n "$svc" ] && [[ "$names" != *" $svc "* ]]; then RECREATE_WHY="kontejner služby $svc není v síti $net pod jménem $svc"; return 0; fi
  done < <(dc ps -a -q 2>/dev/null || true)
  return 1
}

# wait_caddy: dies with the log of Caddy when it does not stay up after a start (its entrypoint refuses proxies that hold the gateway of the
# project network outside HTTP only on the loopback, a broken Caddyfile): the application would answer, the instance would not. Caddy that
# has run for 3 s is up; one that restarts or has stopped is not. No container of Caddy (a compose.yml without it) is nothing to check.
wait_caddy() {
  local cid state started deadline=$((SECONDS + 30))
  cid="$(dc ps -a -q caddy 2>/dev/null | head -n 1)"
  [ -n "$cid" ] || return 0
  while :; do
    read -r state started < <(docker inspect -f '{{.State.Status}} {{.State.StartedAt}}' "$cid" 2>/dev/null) || state=""
    case "$state" in
      running) if (( $(date -u +%s) - $(date -u -d "$started" +%s 2>/dev/null || echo 0) >= 3 )); then return 0; fi ;;
      restarting|exited|dead) break ;;
    esac
    (( SECONDS < deadline )) || break
    sleep 1
  done
  dc logs --no-color --tail 20 caddy >&2 || true
  die "Caddy nenaběhl (${state:-stav neznámý}; log výše, celý: docker compose logs caddy). Instance bez něj není dostupná."
}

# --- the switches of the proxy ----------------------------------------------------------------------------------------
# http_only_flag <value>: 1 for 1/true/yes/on, empty for empty/0/false/no/off (any case); status 1 for anything else.
http_only_flag() {
  case "$(printf '%s' "$1" | tr '[:upper:]' '[:lower:]')" in
    1|true|yes|on) printf 1 ;;
    ""|0|false|no|off) ;;
    *) return 1 ;;
  esac
}

is_loopback() { case "$1" in 127.*|::1|"[::1]") return 0 ;; *) return 1 ;; esac; }

# any_wide <proxies>: 0 when one of them is a range of every address (/0), which holds the gateway of the project network too.
any_wide() {
  local p
  for p in $1; do case "$p" in */0|*/00|*/000) return 0 ;; esac; done
  return 1
}

# convert_proxy_env: .env as compose.yml reads it (the rules of install.sh): TABORMAT_HTTP_ONLY 1 or empty, TABORMAT_SITE_SCHEME after
# it, and with HTTP only the bind 127.0.0.1 and the gateway as the proxy where .env has none (the gateway left by HTTP only with HTTPS
# becomes no proxy). Dies when HTTP only publishes the port outside the loopback without the proxies to trust there.
ENV_CONVERTED=0
convert_proxy_env() {
  local raw only bind port trusted port_addr="" proxy scheme changed=()
  raw="$(env_read "$ENV_FILE" TABORMAT_HTTP_ONLY)"
  only="$(http_only_flag "$raw")" || die "TABORMAT_HTTP_ONLY v .env smí být 1 (true, yes) nebo prázdné (0, false, no); opravte .env."
  bind="$(env_read "$ENV_FILE" TABORMAT_HTTP_BIND)"
  port="$(env_read "$ENV_FILE" TABORMAT_HTTP_PORT)"
  trusted="$(env_read "$ENV_FILE" TABORMAT_TRUSTED_PROXIES)"
  if [[ "$port" == *:* ]]; then port_addr="${port%:*}"; fi
  if [ -n "$bind" ] && [ -n "$port_addr" ]; then
    die "TABORMAT_HTTP_PORT v .env nese adresu ($port) a zároveň je nastavené TABORMAT_HTTP_BIND: adresu nechte jen v TABORMAT_HTTP_BIND."
  fi
  if [ -n "$bind" ] && ! [[ "$bind" =~ $RE_BIND ]]; then die "TABORMAT_HTTP_BIND '$bind' v .env není adresa IPv4 ani IPv6."; fi
  for proxy in $trusted; do
    [ "$proxy" = gateway ] && [ "$trusted" = gateway ] && continue
    [[ "$proxy" =~ $RE_PROXY ]] || die "TABORMAT_TRUSTED_PROXIES v .env má být gateway (samotné), private_ranges nebo adresy či rozsahy CIDR."
  done
  scheme=""
  if [ -n "$only" ]; then
    scheme="http://"
    if [ -z "$bind" ] && [ -z "$port_addr" ]; then bind="127.0.0.1"; fi
    if is_loopback "${bind:-$port_addr}"; then
      if [ -z "$trusted" ]; then
        # A compose.yml of an older version hands the value to Caddy as it is, and Caddy would not start with "gateway".
        if grep -q 'CADDY_TRUSTED_PROXIES" = gateway' "$DIR/compose.yml"; then
          trusted="gateway"
        else
          warn "compose.yml je starší než update.sh a v režimu HTTP-only věří X-Forwarded-For ze všech privátních sítí. Stáhněte compose.yml a caddy/Caddyfile běžící verze (README.md, Aktualizace) a spusťte install.sh."
        fi
      fi
    elif [ -z "$trusted" ] || [ "$trusted" = gateway ] || [[ " $trusted " == *" private_ranges "* ]] || any_wide "$trusted"; then
      die "HTTP-only s portem HTTP na adrese ${bind:-$port_addr} (mimo loopback) potřebuje v TABORMAT_TRUSTED_PROXIES přesnou adresu vaší TLS proxy (např. 10.0.0.5/32; ne gateway, private_ranges ani rozsah /0, které obsahují bránu sítě projektu): jinak by šlo podvrhnout adresu návštěvníka. Proxy na tomto serveru: TABORMAT_HTTP_BIND=127.0.0.1 a TABORMAT_TRUSTED_PROXIES=gateway. Opravte .env."
    fi
  else
    if [ "$trusted" = gateway ]; then trusted=""; fi
    if [[ " $trusted " == *" private_ranges "* ]] || any_wide "$trusted"; then
      die "TABORMAT_TRUSTED_PROXIES=$trusted: private_ranges v .env s HTTPS (ani rozsah /0): port je otevřený zvenku a spojení zvenku Docker předává i z brány sítě projektu, takže by šlo podvrhnout adresu návštěvníka. Nastavte prázdné TABORMAT_TRUSTED_PROXIES (Caddy je první na cestě), nebo přesné adresy proxy před ním."
    fi
    if is_loopback "${bind:-$port_addr}"; then
      warn "port HTTP je jen na loopbacku (${bind:-$port_addr}): s automatickým HTTPS zvenku nefunguje přesměrování na HTTPS ani vydání certifikátu přes port 80 (TABORMAT_HTTP_BIND v .env)."
    fi
  fi
  if [ "$raw" != "$only" ]; then env_set TABORMAT_HTTP_ONLY "$only"; changed+=("TABORMAT_HTTP_ONLY=$only"); fi
  if [ "$(env_read "$ENV_FILE" TABORMAT_SITE_SCHEME)" != "$scheme" ]; then env_set TABORMAT_SITE_SCHEME "$scheme"; changed+=("TABORMAT_SITE_SCHEME=$scheme"); fi
  if [ "$(env_read "$ENV_FILE" TABORMAT_HTTP_BIND)" != "$bind" ]; then env_set TABORMAT_HTTP_BIND "$bind"; changed+=("TABORMAT_HTTP_BIND=$bind"); fi
  if [ "$(env_read "$ENV_FILE" TABORMAT_TRUSTED_PROXIES)" != "$trusted" ]; then
    env_set TABORMAT_TRUSTED_PROXIES "$trusted"; changed+=("TABORMAT_TRUSTED_PROXIES=$trusted")
  fi
  if (( ${#changed[@]} > 0 )); then
    say "Převedeno .env (hodnoty, které čte compose.yml): ${changed[*]}."
    ENV_CONVERTED=1
  fi
}

# --- backups ----------------------------------------------------------------------------------------------------------
BACKUP_NAME=""
# backup_run <version> <image id>: stops the application, dumps the database and /data, copies .env. The application stays
# stopped (the caller starts the new version); the EXIT trap starts it again when the script ends before that.
backup_run() {
  local version="$1" id="$2" name partial mig f
  name="$(date -u +%Y%m%dT%H%M%SZ)_$version"
  mkdir -p "$DIR/backups"
  chmod 700 "$DIR/backups"
  partial="$DIR/backups/.partial-$name"
  rm -rf -- "$DIR"/backups/.partial-*
  PARTIAL="$partial"
  mkdir "$partial"

  say "Zastavuji aplikaci po dobu zálohy…"
  RESTART_APP=1
  dc stop tabormat >/dev/null
  say "Záloha databáze…"
  dc exec -T postgres pg_dump -U tabormat -Fc tabormat > "$partial/tabormat.dump" < /dev/null || die "pg_dump selhal"
  dc exec -T postgres pg_restore -l < "$partial/tabormat.dump" > /dev/null || die "záloha databáze je poškozená (pg_restore -l)"
  say "Záloha souborů /data…"
  dc run --rm --no-deps -T --entrypoint tar tabormat -C /data --exclude=./backups -cf - . > "$partial/data.tar" < /dev/null \
    || die "záloha /data selhala"
  cp "$ENV_FILE" "$partial/env"
  mig="$(last_migration)"
  {
    printf 'version=%s\n' "$version"
    printf 'image=%s:%s\n' "$IMAGE" "$version"
    printf 'image_id=%s\n' "$id"
    printf 'created_utc=%s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    printf 'ef_migration=%s\n' "$mig"
    for f in tabormat.dump data.tar env; do
      printf 'sha256 %s=%s\n' "$f" "$(sha256sum "$partial/$f" | cut -d' ' -f1)"
    done
  } > "$partial/manifest.txt"
  mv "$partial" "$DIR/backups/$name"
  PARTIAL=""
  BACKUP_NAME="$name"
  say "Záloha hotová: backups/$name ($(du -sh "$DIR/backups/$name" | cut -f1))"
}

prune_backups() {
  local keep="$1" d dirs=() i
  for d in "$DIR"/backups/*/; do
    d="${d%/}"
    if [[ "${d##*/}" =~ $RE_BACKUP ]]; then dirs+=("$d"); fi
  done
  for (( i = 0; i < ${#dirs[@]} - keep; i++ )); do
    rm -rf -- "${dirs[i]}"
    say "Retence: smazána záloha ${dirs[i]##*/}"
  done
}

# prune_old_backups: removes the backups older than BACKUP_MAX_AGE_DAYS by the UTC time in their name, however few there are. The name
# is the time the backup was made (backup_run); the time of the folder changes with its content and does not count.
prune_old_backups() {
  local cutoff d name
  # A half-made backup of a run that was killed (the EXIT trap removes it otherwise); the lock keeps another run from making one now.
  rm -rf -- "$DIR"/backups/.partial-*
  cutoff="$(date -u -d "@$(( $(date -u +%s) - BACKUP_MAX_AGE_DAYS * 86400 ))" +%Y%m%dT%H%M%SZ)"
  for d in "$DIR"/backups/*/; do
    [ -d "$d" ] || continue
    d="${d%/}"
    name="${d##*/}"
    [[ "$name" =~ $RE_BACKUP ]] || continue
    if [[ "${name:0:16}" < "$cutoff" ]]; then
      rm -rf -- "$d"
      say "Retence: smazána záloha $name (starší než $BACKUP_MAX_AGE_DAYS dní)"
    fi
  done
}

# prune_images <running> <previous>: removes the version tags of the image older than the running version, except the previous
# one (docker rmi refuses an image a container uses). Newer tags (pulled ahead by hand) stay.
prune_images() {
  local tag running_key
  running_key="$(version_key "$1")"
  while IFS= read -r tag; do
    [[ "$tag" =~ $RE_VERSION ]] || continue
    if [ "$tag" = "$1" ] || [ "$tag" = "$2" ]; then continue; fi
    [[ "$(version_key "$tag")" < "$running_key" ]] || continue
    docker rmi "$IMAGE:$tag" > /dev/null 2>&1 || true
  done < <(docker image ls "$IMAGE" --format '{{.Tag}}' 2>/dev/null || true)
}

restore_hint() {
  local name="$1" dir
  dir="$(printf '%q' "$DIR")"
  cat <<EOF
Obnova zálohy backups/$name (databáze a /data do stavu před aktualizací):
  cd $dir
  docker compose stop tabormat
  docker compose exec -T postgres dropdb -U tabormat --force tabormat
  docker compose exec -T postgres createdb -U tabormat tabormat
  docker compose exec -T postgres pg_restore -U tabormat -d tabormat < backups/$name/tabormat.dump
  docker compose run --rm --no-deps -T --entrypoint bash tabormat -c 'find /data -mindepth 1 -maxdepth 1 ! -name backups -exec rm -rf {} + && tar -C /data -xf -' < backups/$name/data.tar
  docker compose up -d
EOF
}

# --- main -------------------------------------------------------------------------------------------------------------
arg="minor"
case "${1:-}" in
  -h|--help) usage; exit 0 ;;
  "") ;;
  *) arg="$1" ;;
esac
[ $# -le 1 ] || { usage >&2; die "update.sh bere nejvýš jeden argument"; }

command -v flock >/dev/null 2>&1 || die "chybí program flock"
[ -f "$ENV_FILE" ] && [ -f "$DIR/compose.yml" ] || die "v $DIR chybí .env nebo compose.yml; nejdřív spusťte install.sh"

exec 9< "$DIR"
flock -w 600 9 || die "v $DIR běží jiná instalace nebo aktualizace přes 10 minut"
trap '' HUP PIPE
# The retention first, before Docker and the settings of an update are checked: it must hold on every run, and a value only an update
# reads (an invalid TABORMAT_BACKUP_KEEP, no TABORMAT_VERSION) must not keep backups older than 90 days.
prune_old_backups
if [ "$arg" = prune ]; then exit 0; fi

command -v docker >/dev/null 2>&1 || die "Docker není nainstalovaný"
docker compose version >/dev/null 2>&1 || die "chybí plugin Docker Compose v2 (příkaz docker compose)"
for tool in curl awk sed sha256sum; do command -v "$tool" >/dev/null 2>&1 || die "chybí program $tool"; done
WORK="$(mktemp -d)"
mapfile -t ENV_KEYS < <(env_keys "$ENV_FILE")

IMAGE="$(env_read "$ENV_FILE" TABORMAT_IMAGE "$DEFAULT_IMAGE")"
CURRENT="$(env_read "$ENV_FILE" TABORMAT_VERSION)"
PREVIOUS="$(env_read "$ENV_FILE" TABORMAT_PREVIOUS_VERSION)"
FAILED="$(env_read "$ENV_FILE" TABORMAT_FAILED_VERSION)"
KEEP="$(setting TABORMAT_BACKUP_KEEP 10)"
TIMEOUT="$(setting TABORMAT_HEALTH_TIMEOUT 300)"
[ -n "$CURRENT" ] || die ".env nemá TABORMAT_VERSION"
if ! [[ "$KEEP" =~ ^[0-9]{1,4}$ ]] || (( 10#$KEEP < 1 )); then die "TABORMAT_BACKUP_KEEP musí být celé číslo od 1"; fi
[[ "$TIMEOUT" =~ ^[0-9]{1,5}$ ]] || die "TABORMAT_HEALTH_TIMEOUT musí být počet sekund"
KEEP=$((10#$KEEP)); TIMEOUT=$((10#$TIMEOUT))
convert_proxy_env
convert_ipv6_env
if stack_needs_recreate; then
  say "Síť projektu se změnila ($RECREATE_WHY): všechny kontejnery se vytvoří znovu (docker compose down, pak docker compose up -d), data zůstávají ve svazcích."
  running_id="$(image_id "$IMAGE:$CURRENT")"
  dc down || die "docker compose down selhal (výpis výše)"
  dc up -d || die "docker compose up selhal (výpis výše)"
  wait_app "$TIMEOUT" "$running_id" || die "Tabormat $CURRENT po novém vytvoření kontejnerů nenaběhl ($WAIT_FAIL); docker compose logs tabormat"
  wait_caddy
  say "Kontejnery vytvořené znovu, Tabormat $CURRENT běží."
elif (( ENV_CONVERTED )) && [ -n "$(dc ps -q tabormat 2>/dev/null)" ]; then
  # The running containers get the converted values now, not with the next new version (Compose changes only what reads them).
  say "Spouštím běžící verzi $CURRENT s převedeným .env…"
  running_id="$(image_id "$IMAGE:$CURRENT")"
  dc up -d || die "docker compose up selhal (výpis výše)"
  wait_app "$TIMEOUT" "$running_id" || die "Tabormat $CURRENT s převedeným .env nenaběhl ($WAIT_FAIL); docker compose logs tabormat caddy"
  wait_caddy
fi

if [[ "$arg" =~ $RE_VERSION ]]; then
  TARGET="$arg"
elif [[ "$arg" =~ ^(patch|minor|latest)$ ]]; then
  [[ "$CURRENT" =~ $RE_VERSION ]] || die "TABORMAT_VERSION '$CURRENT' není přesná verze x.y.z; aktualizujte zadáním verze (update.sh X.Y.Z)"
  say "Hledám novou verzi ($arg) v registru $IMAGE…"
  tags="$(registry_tags "$IMAGE")" || exit 1
  TARGET="$(pick_channel "$arg" "$CURRENT" "$tags")"
  if [ -z "$TARGET" ] || ! [[ "$(version_key "$TARGET")" > "$(version_key "$CURRENT")" ]]; then
    say "Žádná novější verze ($arg) než běžící $CURRENT."
    exit 0
  fi
  if [ "$TARGET" = "$FAILED" ]; then
    say "Verze $TARGET při minulé aktualizaci selhala, automaticky se znovu nezkouší (ručně: update.sh $TARGET)."
    exit 0
  fi
else
  usage >&2
  die "neznámý argument '$arg'"
fi

if [ "$TARGET" = "$CURRENT" ]; then
  say "Už běží verze $CURRENT."
  exit 0
fi
if [[ "$CURRENT" =~ $RE_VERSION ]] && [[ "$(version_key "$TARGET")" < "$(version_key "$CURRENT")" ]]; then
  die "verze $TARGET je starší než běžící $CURRENT. Návrat na starší verzi znamená obnovit zálohu z doby před aktualizací (README.md, Obnova zálohy)."
fi

say "Aktualizace Tabormatu $CURRENT -> $TARGET ($DIR)"
target_id="$(image_id "$IMAGE:$TARGET")"
current_id="$(image_id "$IMAGE:$CURRENT")"
wait_postgres
mig_before="$(last_migration)"
backup_run "$CURRENT" "$current_id"

env_set TABORMAT_PREVIOUS_VERSION "$CURRENT"
env_set TABORMAT_VERSION "$TARGET"
say "Spouštím $TARGET…"
if dc up -d && wait_app "$TIMEOUT" "$target_id"; then
  RESTART_APP=0
  if [ "$FAILED" = "$TARGET" ]; then env_set TABORMAT_FAILED_VERSION ""; fi
  prune_backups "$KEEP"
  prune_images "$TARGET" "$CURRENT"
  say "AKTUALIZACE OK: Tabormat $TARGET běží (záloha před aktualizací: backups/$BACKUP_NAME)."
  exit 0
fi
RESTART_APP=0

say "AKTUALIZACE SELHALA: ${WAIT_FAIL:-docker compose up skončil chybou}"
say "--- posledních 40 řádků logu aplikace ---"
dc logs --no-color --tail 40 tabormat || true
say "Vracím předchozí verzi $CURRENT…"
env_set TABORMAT_VERSION "$CURRENT"
env_set TABORMAT_PREVIOUS_VERSION "$PREVIOUS"
env_set TABORMAT_FAILED_VERSION "$TARGET"
if dc up -d && wait_app "$TIMEOUT" "$current_id"; then
  say "Předchozí verze $CURRENT znovu běží."
else
  say "Ani předchozí verze nenaběhla (${WAIT_FAIL:-docker compose up skončil chybou}); zkontrolujte docker compose ps a docker compose logs."
fi
mig_after="$(last_migration)"
if [ "$mig_after" = "$mig_before" ]; then
  say "Databáze zůstala beze změny (poslední migrace ${mig_before:-žádná}), obnova zálohy není potřeba."
else
  say "Nová verze stihla změnit databázi (migrace ${mig_before:-žádná} -> ${mig_after:-?}); předchozí verze s ní nemusí fungovat."
  restore_hint "$BACKUP_NAME"
fi
prune_backups "$KEEP"
say "Automatická aktualizace verzi $TARGET přeskočí; ruční pokus: $DIR/update.sh $TARGET"
exit 1
