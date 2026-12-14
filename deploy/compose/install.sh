#!/usr/bin/env bash
# Installs Tabormat with Docker Compose (README.md next to this file): checks Docker, writes .env with generated secrets,
# starts the application, PostgreSQL and Caddy and prints the address of the first-run wizard with its setup token.
#
#   install.sh [--domain DOMAIN] [--email EMAIL] [--version X.Y.Z] [--dir DIR] [--project NAME] [--http-only] [--no-prune-timer]
#
# Every option has an environment variable (TABORMAT_DOMAIN, TABORMAT_ACME_EMAIL, TABORMAT_VERSION, TABORMAT_DIR,
# TABORMAT_PROJECT, TABORMAT_HTTP_ONLY=1, TABORMAT_NO_PRUNE_TIMER=1); a missing domain or e-mail is asked for on a terminal,
# otherwise it is an error. A first installation also takes TABORMAT_IMAGE, TABORMAT_HTTP_PORT, TABORMAT_HTTPS_PORT,
# TABORMAT_HTTP_BIND and TABORMAT_TRUSTED_PROXIES from the environment.
#
# HTTP only (behind an own TLS proxy) publishes the HTTP port on 127.0.0.1 (8080 unless given: the proxy holds 80 and 443) and the unused
# HTTPS port on a free port of the loopback, and trusts the X-Forwarded-For of the gateway of the project network only, which is where
# Docker hands over a connection to a loopback port: every other client of the port is outside.
# A proxy on another machine needs TABORMAT_HTTP_BIND (an address the proxy reaches) and TABORMAT_TRUSTED_PROXIES (its address);
# a bind outside the loopback without them is refused. Compose reads none of the switches: .env gets the values they give
# (TABORMAT_SITE_SCHEME, TABORMAT_HTTP_BIND, TABORMAT_TRUSTED_PROXIES), and TABORMAT_IPV6=true only when Docker makes a network with IPv6.
#
# Safe to run again: an existing .env is never rewritten (a value that contradicts TABORMAT_HTTP_ONLY is reported) and existing
# files are never replaced; a second run starts what is not running and prints the state of the setup again. When the network of
# the project changed (TABORMAT_IPV6, an edited compose.yml) or a plain `docker compose up -d` already applied the change, every
# container is made again (docker compose down, then up -d): Compose would put the database back into the new network without
# the name of its service. A Caddy that does not stay up (its entrypoint refuses proxies that hold the gateway of the project network
# outside HTTP only on the loopback) stops the script with its log. With systemd the daily timer tabormat-prune (update.sh prune: no
# backup older than 90 days; tabormat-prune-<project> for another project) is installed and
# enabled, only when root alone can change the folder, the folders above it and update.sh (the timer runs it as root); otherwise the
# script prints the line for cron.
#
# The script works on its own as well ("download, read, run"): files missing next to it (compose.yml, caddy/Caddyfile, …) are
# downloaded for the chosen version from GitHub and checked against the SHA256SUMS of the release when it publishes one.
# TABORMAT_DOWNLOAD_BASE and TABORMAT_CHECKSUMS_URL replace both addresses (a mirror, a test with file:// URLs);
# TABORMAT_SYSTEMD_DIR replaces /etc/systemd/system (a test). The lock against a parallel run of install.sh, update.sh or restore.sh
# is the folder of the installation itself (no lock file that root would follow or truncate).
set -euo pipefail
umask 077
export LC_ALL=C

readonly DEFAULT_IMAGE="ghcr.io/macek-systemart/tabormat"
readonly RAW_BASE="https://raw.githubusercontent.com/macek-systemart/tabormat"
readonly RELEASE_BASE="https://github.com/macek-systemart/tabormat/releases/download"
readonly FILES=(compose.yml caddy/Caddyfile env.example update.sh restore.sh systemd/tabormat-update.service systemd/tabormat-update.timer
  systemd/tabormat-prune.service systemd/tabormat-prune.timer)
readonly RE_VERSION='^[0-9]+\.[0-9]+\.[0-9]+(-rc\.[0-9]+)?$'
readonly RE_STABLE='^[0-9]+\.[0-9]+\.[0-9]+$'
readonly RE_DOMAIN='^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$'
readonly RE_EMAIL='^[A-Za-z0-9._%+-]+@([A-Za-z0-9-]+\.)+[A-Za-z0-9-]+$'
readonly RE_PROJECT='^[a-z0-9][a-z0-9_-]*$'
readonly RE_IMAGE='^[a-z0-9]([a-z0-9._/-]*[a-z0-9])?(:[0-9]+(/[a-z0-9]([a-z0-9._/-]*[a-z0-9])?)?)?$'
readonly RE_PORT='^(([0-9]{1,3}\.){3}[0-9]{1,3}:)?[0-9]{0,5}$'
readonly RE_BIND='^(([0-9]{1,3}\.){3}[0-9]{1,3}|\[?[0-9A-Fa-f:]*:[0-9A-Fa-f:.]*\]?)$'
readonly RE_PROXY='^(private_ranges|[0-9A-Fa-f.:]+(/[0-9]{1,3})?)$'

SELF="$(readlink -f "${BASH_SOURCE[0]}")"
SCRIPT_DIR="$(dirname "$SELF")"

say() { printf '%s\n' "$*"; }
warn() { printf 'VAROVÁNÍ: %s\n' "$*" >&2; }
die() { printf 'CHYBA: %s\n' "$*" >&2; exit 1; }

usage() {
  cat <<'EOF'
Použití: install.sh [volby]
  --domain DOMÉNA     doména instance, např. tabor.example.cz (TABORMAT_DOMAIN)
  --email E-MAIL      e-mail pro certifikát Let's Encrypt (TABORMAT_ACME_EMAIL)
  --version X.Y.Z     verze Tabormatu; výchozí je nejnovější vydaná (TABORMAT_VERSION)
  --dir SLOŽKA        kam instalovat; výchozí je složka skriptu (TABORMAT_DIR)
  --project JMÉNO     jméno projektu Docker Compose, výchozí tabormat (TABORMAT_PROJECT)
  --http-only         bez HTTPS, jen pro zkoušku nebo za vlastní TLS proxy na tomto serveru (TABORMAT_HTTP_ONLY=1);
                      port HTTP jen na 127.0.0.1, proxy na jiném stroji: TABORMAT_HTTP_BIND a TABORMAT_TRUSTED_PROXIES
  --no-prune-timer    nezapínat denní časovač tabormat-prune, který maže zálohy starší než 90 dní (TABORMAT_NO_PRUNE_TIMER=1)
  -h, --help          tato nápověda
Bez terminálu musí být doména a e-mail zadané volbou nebo proměnnou.
EOF
}

# --- cleanup ----------------------------------------------------------------------------------------------------------
CLEANUP_PATHS=()
cleanup() {
  local p
  for p in "${CLEANUP_PATHS[@]}"; do rm -rf -- "$p"; done
}
trap cleanup EXIT
WORK="$(mktemp -d)"
CLEANUP_PATHS+=("$WORK")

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

# env_write <file> <key> <value>: replaces every line of the key (or appends it) and keeps the rest of the file. A value with spaces
# (several proxies) goes in single quotes, which Compose takes literally.
env_write() {
  local file="$1" key="$2" val="$3" tmp re='^[][A-Za-z0-9._:/+=@ -]*$'
  [[ "$val" =~ $re ]] || die "interní chyba: nepovolená hodnota pro $key"
  if [[ "$val" == *" "* ]]; then val="'$val'"; fi
  tmp="$(mktemp "$file.XXXXXX")"
  CLEANUP_PATHS+=("$tmp")
  awk -v k="$key" -v v="$val" 'BEGIN { FS = "="; done = 0 }
    $1 == k { print k "=" v; done = 1; next }
    { print }
    END { if (!done) print k "=" v }' "$file" > "$tmp"
  chmod 600 "$tmp"
  mv -f "$tmp" "$file"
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

load_env_keys() {
  mapfile -t ENV_KEYS < <(env_keys "$DIR/.env")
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

# latest_stable <tags>: the newest x.y.z of the tags (release candidates are never chosen on their own).
latest_stable() {
  local tag best="" best_key="" key
  while IFS= read -r tag; do
    [[ "$tag" =~ $RE_STABLE ]] || continue
    key="$(version_key "$tag")"
    if [[ -z "$best" || "$key" > "$best_key" ]]; then best="$tag"; best_key="$key"; fi
  done <<< "$1"
  printf '%s' "$best"
}

# --- checks -----------------------------------------------------------------------------------------------------------
check_tools() {
  local server compose major
  command -v docker >/dev/null 2>&1 || die "Docker není nainstalovaný (návod: https://docs.docker.com/engine/install/)."
  server="$(docker version --format '{{.Server.Version}}' 2>/dev/null)" \
    || die "Docker neběží, nebo k němu nemáte přístup (spusťte jako root, nebo přidejte uživatele do skupiny docker)."
  compose="$(docker compose version --short 2>/dev/null)" \
    || die "Chybí plugin Docker Compose v2 (příkaz docker compose); samostatné docker-compose v1 nestačí."
  compose="${compose#v}"; major="${compose%%.*}"
  if ! [[ "$major" =~ ^[0-9]+$ ]] || (( major < 2 )); then die "Docker Compose $compose je příliš starý, potřeba je verze 2 nebo novější."; fi
  local tool
  for tool in curl flock awk sed sha256sum; do
    command -v "$tool" >/dev/null 2>&1 || die "chybí program $tool"
  done
  say "Docker $server, Docker Compose $compose."
}

# ipv6_works: 0 when Docker makes a network with IPv6 and no subnet of its own (what compose.yml asks for with TABORMAT_IPV6=true:
# Docker 27+ allocates a ULA subnet, the kernel and the daemon must allow IPv6). Tried with a throw-away network, removed at once.
ipv6_works() {
  local probe="tabormat-ipv6-probe-$$-$RANDOM"
  docker network create --ipv6 "$probe" >/dev/null 2>&1 || return 1
  docker network rm "$probe" >/dev/null 2>&1 || warn "zkušební síť $probe se nepodařilo smazat (docker network rm $probe)"
  return 0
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

# proxy_values <http only> <bind> <http port> <trusted proxies>: the values .env must hold for these switches, in SITE_SCHEME,
# HTTP_BIND and TRUSTED (an empty bind and empty proxies take the default of the mode). Dies with the reason when the combination
# would trust what a client outside can send; with PROXY_SUGGEST=1 (a check of .env) the gateway left from HTTP only becomes empty
# proxies with HTTPS instead, so the report lists every line to change.
SITE_SCHEME=""; HTTP_BIND=""; TRUSTED=""; PROXY_SUGGEST=0
proxy_values() {
  local only="$1" port="$3" port_addr="" proxy effective
  HTTP_BIND="$2"; TRUSTED="$4"
  if [[ "$port" == *:* ]]; then port_addr="${port%:*}"; fi
  if [ -n "$HTTP_BIND" ] && [ -n "$port_addr" ]; then
    die "TABORMAT_HTTP_PORT nese adresu ($port) a zároveň je zadané TABORMAT_HTTP_BIND: adresu zadejte jen v TABORMAT_HTTP_BIND, do TABORMAT_HTTP_PORT jen port"
  fi
  if [ -n "$HTTP_BIND" ] && ! [[ "$HTTP_BIND" =~ $RE_BIND ]]; then die "TABORMAT_HTTP_BIND '$HTTP_BIND' není adresa IPv4 ani IPv6"; fi
  for proxy in $TRUSTED; do
    [ "$proxy" = gateway ] && [ "$TRUSTED" = gateway ] && continue
    [[ "$proxy" =~ $RE_PROXY ]] || die "TABORMAT_TRUSTED_PROXIES '$TRUSTED' má být gateway (samotné), private_ranges nebo mezerou oddělené adresy či rozsahy CIDR"
  done
  if [ -n "$only" ]; then
    SITE_SCHEME="http://"
    if [ -z "$HTTP_BIND" ] && [ -z "$port_addr" ]; then HTTP_BIND="127.0.0.1"; fi
    effective="${HTTP_BIND:-$port_addr}"
    if is_loopback "$effective"; then
      TRUSTED="${TRUSTED:-gateway}"
    elif [ -z "$TRUSTED" ] || [ "$TRUSTED" = gateway ] || [[ " $TRUSTED " == *" private_ranges "* ]] || any_wide "$TRUSTED"; then
      die "HTTP-only s portem HTTP na adrese $effective (mimo loopback) potřebuje v TABORMAT_TRUSTED_PROXIES přesnou adresu vaší TLS proxy, např. TABORMAT_TRUSTED_PROXIES=10.0.0.5/32 (ne gateway, private_ranges ani rozsah /0, které obsahují bránu sítě projektu): Caddy věří X-Forwarded-For jen od ní. Bez ní by na port mohl kdokoli zvenku a z brány sítě projektu (odkud Docker předává i spojení zvenku) by šlo podvrhnout adresu návštěvníka (limity přihlášení, audit). Proxy na tomto serveru: TABORMAT_HTTP_BIND=127.0.0.1 a TABORMAT_TRUSTED_PROXIES=gateway."
    fi
  else
    SITE_SCHEME=""
    if [ "$TRUSTED" = gateway ] && (( PROXY_SUGGEST )); then
      TRUSTED=""
    elif [ "$TRUSTED" = gateway ] || [[ " $TRUSTED " == *" private_ranges "* ]] || any_wide "$TRUSTED"; then
      die "TABORMAT_TRUSTED_PROXIES=$TRUSTED platí jen v režimu HTTP-only s portem HTTP na loopbacku: s HTTPS je port otevřený zvenku a spojení zvenku Docker předává i z brány sítě projektu. Nastavte prázdné TABORMAT_TRUSTED_PROXIES (Caddy je první na cestě), nebo přesné adresy proxy před ním."
    fi
    if is_loopback "${HTTP_BIND:-$port_addr}"; then
      warn "port HTTP je jen na loopbacku (${HTTP_BIND:-$port_addr}): s automatickým HTTPS zvenku nefunguje přesměrování na HTTPS ani vydání certifikátu přes port 80 (TABORMAT_HTTP_BIND)."
    fi
  fi
}

# check_proxy_env: on an existing .env, the values Compose reads must agree with TABORMAT_HTTP_ONLY. install.sh never rewrites .env,
# so a difference (a .env of an older version, a switch changed by hand) stops it with the lines to set; update.sh converts .env itself.
check_proxy_env() {
  local only want=() key have expect
  only="$(http_only_flag "$(env_read "$DIR/.env" TABORMAT_HTTP_ONLY)")" \
    || die "TABORMAT_HTTP_ONLY v .env smí být 1 (true, yes) nebo prázdné (0, false, no)"
  PROXY_SUGGEST=1
  proxy_values "$only" "$(env_read "$DIR/.env" TABORMAT_HTTP_BIND)" "$(env_read "$DIR/.env" TABORMAT_HTTP_PORT)" \
    "$(env_read "$DIR/.env" TABORMAT_TRUSTED_PROXIES)"
  for key in TABORMAT_SITE_SCHEME:"$SITE_SCHEME" TABORMAT_HTTP_BIND:"$HTTP_BIND" TABORMAT_TRUSTED_PROXIES:"$TRUSTED"; do
    have="$(env_read "$DIR/.env" "${key%%:*}")"; expect="${key#*:}"
    if [ "$have" != "$expect" ]; then want+=("${key%%:*}=$expect"); fi
  done
  if (( ${#want[@]} > 0 )); then
    die "$(printf '.env neodpovídá TABORMAT_HTTP_ONLY=%s (starší .env nebo ruční změna). install.sh .env nepřepisuje: nastavte v něm' "$only"; printf ' %s' "${want[@]}"; printf ' a spusťte install.sh znovu (update.sh starší .env převede sám).')"
  fi
}

# --- input ------------------------------------------------------------------------------------------------------------
HAVE_TTY=0
if { : < /dev/tty; } 2>/dev/null; then HAVE_TTY=1; fi

# ask <prompt>: one line from the terminal (never from stdin, which may be the script itself).
ask() {
  local answer=""
  (( HAVE_TTY )) || return 1
  printf '%s' "$1" > /dev/tty
  IFS= read -r answer < /dev/tty || return 1
  printf '%s' "$answer"
}

DOMAIN="${TABORMAT_DOMAIN:-}"
EMAIL="${TABORMAT_ACME_EMAIL:-}"
VERSION="${TABORMAT_VERSION:-}"
DIR="${TABORMAT_DIR:-}"
PROJECT="${TABORMAT_PROJECT:-}"
HTTP_ONLY="${TABORMAT_HTTP_ONLY:-}"
IMAGE="${TABORMAT_IMAGE:-$DEFAULT_IMAGE}"
HTTP_PORT="${TABORMAT_HTTP_PORT:-}"
HTTPS_PORT="${TABORMAT_HTTPS_PORT:-}"
BIND_IN="${TABORMAT_HTTP_BIND:-}"
TRUSTED_IN="${TABORMAT_TRUSTED_PROXIES:-}"
NO_PRUNE_TIMER="${TABORMAT_NO_PRUNE_TIMER:-}"
HEALTH_TIMEOUT="${TABORMAT_HEALTH_TIMEOUT:-300}"

while (( $# > 0 )); do
  case "$1" in
    --domain|--email|--version|--dir|--project)
      [ $# -ge 2 ] || die "$1 vyžaduje hodnotu"
      case "$1" in
        --domain) DOMAIN="$2" ;; --email) EMAIL="$2" ;; --version) VERSION="$2" ;; --dir) DIR="$2" ;; --project) PROJECT="$2" ;;
      esac
      shift 2 ;;
    --http-only) HTTP_ONLY=1; shift ;;
    --no-prune-timer) NO_PRUNE_TIMER=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) usage >&2; die "neznámý argument '$1'" ;;
  esac
done

DOMAIN="$(printf '%s' "$DOMAIN" | tr '[:upper:]' '[:lower:]')"
HTTP_ONLY="$(http_only_flag "$HTTP_ONLY")" || die "TABORMAT_HTTP_ONLY smí být 1 (true, yes) nebo prázdné (0, false, no)"
if [ -n "$HTTP_ONLY" ]; then
  # Behind an own TLS proxy on this server, which holds 80 and 443 on every address: HTTP on 8080 (on 127.0.0.1, proxy_values) and the HTTPS
  # port, where Caddy serves nothing without TLS, on a free port of the loopback.
  HTTP_PORT="${HTTP_PORT:-8080}"; HTTPS_PORT="${HTTPS_PORT:-127.0.0.1:}"
else
  HTTP_PORT="${HTTP_PORT:-80}"; HTTPS_PORT="${HTTPS_PORT:-443}"
fi
NO_PRUNE_TIMER="$(http_only_flag "$NO_PRUNE_TIMER")" || die "TABORMAT_NO_PRUNE_TIMER smí být 1 nebo prázdné"
[[ "$HEALTH_TIMEOUT" =~ ^[0-9]{1,5}$ ]] || die "TABORMAT_HEALTH_TIMEOUT musí být počet sekund"

# --- files ------------------------------------------------------------------------------------------------------------
# download_files <version> <file…>: fetches the files of the version into DIR. With SHA256SUMS of the release every file must be
# listed there with the same hash; a release without SHA256SUMS is only a warning.
download_files() {
  local version="$1" base sums_url tmp code rc f expected actual have_sums=0
  shift
  base="${TABORMAT_DOWNLOAD_BASE:-$RAW_BASE/v$version/deploy/compose}"
  sums_url="${TABORMAT_CHECKSUMS_URL:-$RELEASE_BASE/v$version/SHA256SUMS}"
  tmp="$(mktemp -d "$DIR/.download.XXXXXX")"; CLEANUP_PATHS+=("$tmp")

  rc=0
  code="$(curl -fsSL --max-time 60 -o "$tmp/SHA256SUMS" -w '%{http_code}' "$sums_url" 2>/dev/null)" || rc=$?
  if (( rc == 0 )); then
    have_sums=1
  elif { (( rc == 22 )) && [ "$code" = 404 ]; } || (( rc == 37 )); then
    warn "vydání v$version nezveřejňuje SHA256SUMS, stažené soubory nejsou ověřené kontrolním součtem"
  else
    die "kontrolní součty nejde stáhnout ($sums_url, curl $rc, HTTP ${code:-?})"
  fi

  for f in "$@"; do
    mkdir -p "$tmp/$(dirname "$f")"
    say "Stahuji $f (v$version)…"
    curl -fsSL --max-time 120 -o "$tmp/$f" "$base/$f" || die "soubor $f nejde stáhnout z $base"
    if (( have_sums )); then
      expected="$(awk -v n="$f" '$2 == n || $2 == "*" n { print tolower($1); exit }' "$tmp/SHA256SUMS")"
      [ -n "$expected" ] || die "SHA256SUMS vydání v$version neuvádí $f"
      actual="$(sha256sum "$tmp/$f" | cut -d' ' -f1)"
      [ "$expected" = "$actual" ] || die "kontrolní součet $f nesouhlasí s SHA256SUMS vydání v$version, nic se neinstaluje"
    fi
  done
  for f in "$@"; do
    mkdir -p "$DIR/$(dirname "$f")"
    mv -f "$tmp/$f" "$DIR/$f"
  done
  if (( have_sums )); then say "Kontrolní součty souhlasí s SHA256SUMS vydání v$version."; fi
}

# ensure_files: compose.yml and the rest next to .env. Files that exist are kept; missing ones are copied from the folder of
# the script (a checkout of the repository) or downloaded.
ensure_files() {
  local f missing=() copy=1
  for f in "${FILES[@]}"; do [ -f "$DIR/$f" ] || missing+=("$f"); done
  (( ${#missing[@]} > 0 )) || return 0
  if [ "$SCRIPT_DIR" != "$DIR" ]; then
    for f in "${missing[@]}"; do [ -f "$SCRIPT_DIR/$f" ] || copy=0; done
  else
    copy=0
  fi
  if (( copy )); then
    for f in "${missing[@]}"; do
      mkdir -p "$DIR/$(dirname "$f")"
      cp "$SCRIPT_DIR/$f" "$DIR/$f"
    done
    say "Soubory zkopírovány ze $SCRIPT_DIR: ${missing[*]}"
  else
    download_files "$VERSION" "${missing[@]}"
  fi
  chmod 644 "$DIR"/compose.yml "$DIR"/caddy/Caddyfile "$DIR"/env.example 2>/dev/null || true
  chmod 755 "$DIR"/update.sh "$DIR"/restore.sh 2>/dev/null || true
}

# --- secrets ----------------------------------------------------------------------------------------------------------
rand_hex() {
  if command -v openssl >/dev/null 2>&1; then openssl rand -hex "$1"; else od -An -tx1 -N "$1" /dev/urandom | tr -d ' \n'; fi
}

rand_key32() {
  if command -v openssl >/dev/null 2>&1; then openssl rand -base64 32; else head -c 32 /dev/urandom | base64 | tr -d '\n'; fi
}

write_env() {
  local tmp
  tmp="$(mktemp "$DIR/.env.new.XXXXXX")"; CLEANUP_PATHS+=("$tmp")
  cat "$DIR/env.example" > "$tmp"
  env_write "$tmp" COMPOSE_PROJECT_NAME "$PROJECT"
  env_write "$tmp" TABORMAT_DOMAIN "$DOMAIN"
  env_write "$tmp" ACME_EMAIL "$EMAIL"
  env_write "$tmp" TABORMAT_VERSION "$VERSION"
  env_write "$tmp" POSTGRES_PASSWORD "$(rand_hex 32)"
  env_write "$tmp" JWT_SECRET "$(rand_hex 32)"
  env_write "$tmp" MAIL_SECRETS_KEY "$(rand_key32)"
  env_write "$tmp" TABORMAT_IMAGE "$IMAGE"
  env_write "$tmp" TABORMAT_HTTP_PORT "$HTTP_PORT"
  env_write "$tmp" TABORMAT_HTTPS_PORT "$HTTPS_PORT"
  env_write "$tmp" TABORMAT_HTTP_ONLY "$HTTP_ONLY"
  env_write "$tmp" TABORMAT_SITE_SCHEME "$SITE_SCHEME"
  env_write "$tmp" TABORMAT_HTTP_BIND "$HTTP_BIND"
  env_write "$tmp" TABORMAT_TRUSTED_PROXIES "$TRUSTED"
  env_write "$tmp" TABORMAT_IPV6 "$IPV6"
  chmod 600 "$tmp"
  mv -f "$tmp" "$DIR/.env"
}

# --- the running application ------------------------------------------------------------------------------------------
# app_get <path>: the response of the application to GET <path>, asked inside its container (no port of the app is public,
# and the certificate or DNS may not be ready yet).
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

# wait_app <seconds>: 0 once /health answers 200; WAIT_FAIL says why not.
WAIT_FAIL=""
wait_app() {
  local deadline=$((SECONDS + $1)) cid state
  WAIT_FAIL=""
  while :; do
    if app_healthy; then return 0; fi
    cid="$(dc ps -a -q tabormat 2>/dev/null | head -n 1)"
    if [ -n "$cid" ]; then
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

setup_token() {
  local token
  token="$(env_read "$DIR/.env" SETUP_TOKEN)"
  if [ -z "$token" ]; then
    token="$(dc exec -T tabormat cat /data/setup-token 2>/dev/null < /dev/null | tr -d '\r\n' || true)"
  fi
  if [ -z "$token" ]; then
    token="$(dc logs --no-color tabormat 2>/dev/null | sed -n 's/.*enter the setup token "\{0,1\}\([A-Za-z0-9_-]*\).*/\1/p' | tail -n 1 || true)"
  fi
  printf '%s' "$token"
}

# --- the network of the project ---------------------------------------------------------------------------------------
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

# recreate_stack: every container of the project made again with the network as compose.yml and .env give it (the data stay in the volumes).
recreate_stack() {
  say "Síť projektu se změnila ($RECREATE_WHY): všechny kontejnery se vytvoří znovu (docker compose down, pak docker compose up -d), data zůstávají ve svazcích."
  dc down || die "docker compose down selhal (výpis výše)"
  dc up -d || die "docker compose up selhal (výpis výše)"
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

# --- the daily retention of the backups -------------------------------------------------------------------------------
# root_only <file>: 0 when nobody but root can change the file, its folder and the folders above it: every one owned by root and not
# writable by its group or others (a folder above with the sticky bit, like /tmp, may be: nobody else can rename what root owns in it).
# The timer and the line for the crontab of root run update.sh as root, so a script another user can change would run his code as root.
# The first path that fails goes to UNSAFE.
UNSAFE=""
root_only() {
  local p="$1" level=0 uid mode
  while :; do
    if [ -L "$p" ] || ! read -r uid mode < <(stat -c '%u %a' -- "$p" 2>/dev/null); then UNSAFE="$p"; return 1; fi
    if [ "$uid" != 0 ] || { (( (8#$mode & 8#022) != 0 )) && { (( level < 2 )) || (( (8#$mode & 8#1000) == 0 )); }; }; then
      UNSAFE="$p ($(stat -c '%U %A' -- "$p" 2>/dev/null))"
      return 1
    fi
    [ "$p" != / ] || return 0
    p="$(dirname -- "$p")"; level=$((level + 1))
  done
}

# prune_timer: the units tabormat-prune.service and .timer (tabormat-prune-<project>.* for another project than tabormat; update.sh prune
# every day: no backup of update.sh older than 90 days) in systemd with the folder of this
# installation. A unit of that name that differs (another installation, an own edit) is kept and the timer is not enabled. Without
# systemd, the right to write its units, or with a folder another user than root can change, the line for cron instead.
prune_timer() {
  local unit_dir="${TABORMAT_SYSTEMD_DIR:-/etc/systemd/system}" unit u src dst changed=0 differs=0 cron owner
  unit="tabormat-prune"
  if [ "$PROJECT" != tabormat ]; then unit="tabormat-prune-$PROJECT"; fi
  cron="$(printf '%s /bin/bash %q prune' '17 4 * * *' "$DIR/update.sh")"
  if ! root_only "$DIR/update.sh"; then
    owner="$(stat -c '%U' -- "$DIR" 2>/dev/null || echo '?')"
    warn "časovač $unit se nezapíná: $UNSAFE nepatří rootovi, nebo do něj smí zapisovat i jiný uživatel. Časovač spouští update.sh jako root,"
    warn "takže by jako root běžel skript, který může změnit někdo jiný. Instalujte do složky roota (sudo ./install.sh --dir /opt/tabormat),"
    warn "nebo složce, složkám nad ní a update.sh dejte vlastníka root bez práva zápisu pro skupinu a ostatní (chmod go-w) a spusťte install.sh znovu."
    if [ "$owner" != root ] && [ "$owner" != '?' ]; then
      warn "Do té doby zálohy starší než 90 dní denně smaže řádek v crontab vlastníka složky (crontab -u $owner -e):"
      warn "  $cron"
    fi
    return 0
  fi
  if [ -n "$NO_PRUNE_TIMER" ]; then
    warn "časovač $unit se nezapíná (--no-prune-timer). Zálohy starší než 90 dní pak maže jen update.sh; denně je smaže řádek v crontab uživatele root:"
    warn "  $cron"
    return 0
  fi
  if ! command -v systemctl >/dev/null 2>&1 || { [ ! -d /run/systemd/system ] && [ -z "${TABORMAT_SYSTEMD_DIR:-}" ]; } \
     || [ ! -d "$unit_dir" ] || [ ! -w "$unit_dir" ] || ! [[ "$DIR" =~ ^[A-Za-z0-9._/-]+$ ]]; then
    warn "časovač systemd $unit nejde zapnout (bez systemd, bez práva zapisovat do $unit_dir, nebo složka instalace se znaky mimo A-Za-z0-9._/-)."
    warn "Zálohy starší než 90 dní denně smaže řádek v crontab uživatele root (crontab -e):"
    warn "  $cron"
    return 0
  fi
  for u in service timer; do
    src="$WORK/$unit.$u"; dst="$unit_dir/$unit.$u"
    sed "s#/opt/tabormat#$DIR#g" "$DIR/systemd/tabormat-prune.$u" > "$src"
    if [ -e "$dst" ] && ! cmp -s "$src" "$dst"; then differs=1; fi
  done
  if (( differs )); then
    warn "$unit_dir/$unit.service nebo .timer se liší od systemd/tabormat-prune.* této instalace (jiná instalace se stejným jménem projektu, nebo"
    warn "vlastní úprava): nepřepisuje se a časovač se pro tuto instalaci nezapíná. Zálohy starší než 90 dní této instalace denně smaže řádek"
    warn "v crontab uživatele root (crontab -e):"
    warn "  $cron"
    return 0
  fi
  for u in service timer; do
    dst="$unit_dir/$unit.$u"
    if [ ! -e "$dst" ]; then install -m 644 "$WORK/$unit.$u" "$dst"; changed=1; fi
  done
  if (( changed )); then systemctl daemon-reload || true; fi
  if ! systemctl enable --now "$unit.timer" >/dev/null 2>&1; then
    warn "časovač $unit nejde zapnout (systemctl enable --now $unit.timer, journalctl -u $unit.timer)."
    warn "Než to opravíte, zálohy starší než 90 dní denně smaže řádek v crontab uživatele root (crontab -e):"
    warn "  $cron"
    return 0
  fi
  say "Denní časovač $unit je zapnutý: zálohy starší než 90 dní smaže každý den (systemctl list-timers $unit.timer)."
}

# check_proxy: whether Caddy answers for the domain (a warning only: DNS and the certificate may take a while).
check_proxy() {
  local addr
  if [ "$(env_read "$DIR/.env" TABORMAT_SITE_SCHEME)" = "http://" ]; then
    addr="$(dc port caddy 80 2>/dev/null | head -n 1)"
    addr="${addr/0.0.0.0/127.0.0.1}"; addr="${addr/\[::\]/127.0.0.1}"
    if [ -n "$addr" ] && curl -fsS -g -o /dev/null --max-time 10 -H "Host: $DOMAIN" "http://$addr/health"; then
      say "Caddy odpovídá na http://$addr (jen HTTP, TABORMAT_HTTP_ONLY=1)."
    else
      warn "Caddy na HTTP neodpovídá (docker compose logs caddy)."
    fi
    return 0
  fi
  if curl -fsS -o /dev/null --max-time 15 "https://$DOMAIN/health"; then
    say "HTTPS funguje: https://$DOMAIN"
  else
    warn "https://$DOMAIN zatím neodpovídá. Zkontrolujte, že DNS záznam A (AAAA jen s IPv6) domény míří na tento server a porty 80 a 443 jsou"
    warn "otevřené; Caddy certifikát vydá sám, jakmile doménu uvidí (průběh: docker compose logs caddy)."
  fi
}

# --- main -------------------------------------------------------------------------------------------------------------
check_tools

DIR="${DIR:-$SCRIPT_DIR}"
mkdir -p "$DIR"
DIR="$(cd "$DIR" && pwd -P)"
exec 9< "$DIR"
flock -w 30 9 || die "v $DIR právě běží jiná instalace nebo aktualizace"

if [ -f "$DIR/.env" ]; then
  say "Konfigurace $DIR/.env už existuje, nepřepisuje se."
  for pair in "TABORMAT_DOMAIN:$DOMAIN" "ACME_EMAIL:$EMAIL" "COMPOSE_PROJECT_NAME:$PROJECT"; do
    if [ -n "${pair#*:}" ] && [ "${pair#*:}" != "$(env_read "$DIR/.env" "${pair%%:*}")" ]; then
      warn "zadaná hodnota ${pair%%:*} se liší od .env a nepoužije se (změna = úprava .env a docker compose up -d)"
    fi
  done
  DOMAIN="$(env_read "$DIR/.env" TABORMAT_DOMAIN)"
  VERSION="$(env_read "$DIR/.env" TABORMAT_VERSION)"
  PROJECT="$(env_read "$DIR/.env" COMPOSE_PROJECT_NAME tabormat)"
  [ -n "$DOMAIN" ] && [ -n "$VERSION" ] || die ".env nemá TABORMAT_DOMAIN nebo TABORMAT_VERSION; opravte ho podle env.example"
  [[ "$PROJECT" =~ $RE_PROJECT ]] || die "COMPOSE_PROJECT_NAME '$PROJECT' v .env smí obsahovat jen a-z, 0-9, _ a -"
  check_proxy_env
  IMAGE="$(env_read "$DIR/.env" TABORMAT_IMAGE "$DEFAULT_IMAGE")"
  ensure_files
else
  if [ -z "$DOMAIN" ]; then DOMAIN="$(ask 'Doména instance (např. tabor.example.cz): ' | tr '[:upper:]' '[:lower:]')" || true; fi
  [ -n "$DOMAIN" ] || { usage >&2; die "chybí doména (--domain nebo TABORMAT_DOMAIN)"; }
  [[ "$DOMAIN" =~ $RE_DOMAIN ]] || die "'$DOMAIN' není doména (jen písmena, číslice, pomlčky a tečky, bez https:// a cesty)"
  if [ -z "$EMAIL" ]; then EMAIL="$(ask 'E-mail pro certifikát Let'"'"'s Encrypt: ')" || true; fi
  [ -n "$EMAIL" ] || { usage >&2; die "chybí e-mail (--email nebo TABORMAT_ACME_EMAIL)"; }
  [[ "$EMAIL" =~ $RE_EMAIL ]] || die "'$EMAIL' není e-mailová adresa"
  PROJECT="${PROJECT:-tabormat}"
  [[ "$PROJECT" =~ $RE_PROJECT ]] || die "jméno projektu smí obsahovat jen a-z, 0-9, _ a - (začíná písmenem nebo číslicí)"
  # A project of the same name on this server (a reinstall after the folder was removed without `docker compose down -v`, or a second folder with
  # the default name): new secrets would take its containers over, while its database keeps the old password.
  if [ -n "$(docker ps -a -q --filter "label=com.docker.compose.project=$PROJECT" 2>/dev/null)$(docker volume ls -q --filter "label=com.docker.compose.project=$PROJECT" 2>/dev/null)" ]; then
    die "projekt Docker Compose '$PROJECT' už na tomto serveru je (kontejnery nebo svazky s daty), ale $DIR nemá .env: nové heslo databáze a klíče by převzaly jeho kontejnery. Spusťte install.sh ve složce té instalace, obnovte .env ze zálohy (backups/<čas>_<verze>/env), zvolte jiné jméno (--project), nebo data vědomě smažte: docker compose -p $PROJECT down -v"
  fi
  [[ "$IMAGE" =~ $RE_IMAGE ]] || die "TABORMAT_IMAGE '$IMAGE' není jméno image bez značky"
  [[ "$HTTP_PORT" =~ $RE_PORT && "$HTTPS_PORT" =~ $RE_PORT ]] || die "TABORMAT_HTTP_PORT a TABORMAT_HTTPS_PORT jsou port nebo adresa:port"
  proxy_values "$HTTP_ONLY" "$BIND_IN" "$HTTP_PORT" "$TRUSTED_IN"
  if ipv6_works; then
    IPV6=true
  else
    IPV6=false
    warn "Docker na tomto serveru nevytvoří síť s IPv6 (potřeba Docker 27+ a jádro s IPv6): instance poběží jen na IPv4 (TABORMAT_IPV6=false), záznam AAAA nenastavujte."
  fi
  if [ -z "$VERSION" ]; then
    say "Hledám nejnovější vydanou verzi $IMAGE…"
    tags="$(registry_tags "$IMAGE")" || exit 1
    VERSION="$(latest_stable "$tags")"
    [ -n "$VERSION" ] || die "registr zatím nemá vydanou verzi x.y.z; zadejte ji volbou --version"
  fi
  [[ "$VERSION" =~ $RE_VERSION ]] || die "verze '$VERSION' nemá tvar x.y.z nebo x.y.z-rc.N"
  ensure_files
  write_env
  say "Vytvořen $DIR/.env (práva 600) s vygenerovaným heslem databáze a klíči."
fi
load_env_keys

ref="$IMAGE:$VERSION"
if ! docker image inspect "$ref" >/dev/null 2>&1; then
  say "Stahuji $ref…"
  docker pull "$ref" || die "image $ref nejde stáhnout"
fi
dc config --quiet || die "compose.yml s hodnotami z .env není platný (výpis výše)"
prune_timer

say "Spouštím Tabormat $VERSION…"
if stack_needs_recreate; then
  recreate_stack
else
  dc up -d || die "docker compose up selhal (výpis výše)"
fi
say "Čekám, až aplikace odpoví (první start zakládá databázi)…"
if ! wait_app "$HEALTH_TIMEOUT"; then
  dc logs --no-color --tail 60 tabormat >&2 || true
  die "$WAIT_FAIL; logy výše, celé: docker compose logs tabormat"
fi
wait_caddy
say "Aplikace běží."
check_proxy

say ""
status="$(app_get /api/setup/status)" || status=""
if [[ "$status" == *'"available":true'* ]]; then
  token="$(setup_token)"
  say "Dokončete nastavení v průvodci prvním spuštěním:"
  say "  Adresa:      https://$DOMAIN/setup"
  if [ -n "$token" ]; then
    say "  Setup token: $token"
  else
    warn "setup token se nepodařilo zjistit; najdete ho v logu: docker compose logs tabormat | grep 'setup token'"
  fi
else
  say "Instance je už nastavená, přihlaste se na https://$DOMAIN"
fi
say ""
say "Instalace: $DIR (konfigurace .env, zálohy backups/). Aktualizace: $DIR/update.sh (README.md)."
