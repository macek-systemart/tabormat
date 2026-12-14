#!/usr/bin/env bash
# Test of deploy/compose/install.sh without Docker: the script runs in a throw-away folder with a fake `docker` (FAKE_PROJECT_CONTAINERS and
# FAKE_PROJECT_VOLUMES say what the Compose project already has, FAKE_IPV6=0 makes the network with IPv6 fail, FAKE_NET_*, FAKE_PS and
# FAKE_ALIASES play the network of the project and its containers, as a Docker CLI before 25 that fails a template with .DNSNames), a fake
# `stat` that shows the files of this user as root's (FAKE_STAT_REAL=1 shows the truth) and a fake `curl` that refuses every download. A run
# of install.sh copied alone stops at the first download; a run of the script of the tree into another folder copies the files, writes .env
# and stops when the fake application never answers. The whole installation is tools/test-install.sh (Docker, minutes, by hand); this one
# checks what the script refuses and what it writes to .env, and the entrypoint of Caddy in compose.yml (run by sh with a fake `ip`).
#   bash tools/test-install-sh.sh
# Needs bash and GNU coreutils. Exit 0 = every check passed. gate.sh runs it when install.sh, compose.yml or the test changes (changed-tests.mjs):
# changed-tests: deploy/compose/install.sh deploy/compose/compose.yml
set -euo pipefail
export LC_ALL=C
cd "$(dirname "$0")/.."
repo="$PWD"
script="${TABORMAT_TEST_INSTALL_SH:-$repo/deploy/compose/install.sh}"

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
case "$*" in
  "version --format"*) echo "29.2.1"; exit 0 ;;
  "compose version"*) echo "5.0.0"; exit 0 ;;
  "ps "*"label=com.docker.compose.project=tabormat"*) [ -n "${FAKE_PROJECT_CONTAINERS:-}" ] && echo "0123456789ab"; exit 0 ;;
  "volume ls "*"label=com.docker.compose.project=tabormat"*) [ -n "${FAKE_PROJECT_VOLUMES:-}" ] && echo "tabormat_postgres"; exit 0 ;;
  "network create --ipv6 "*) log "network create ipv6"; [ "${FAKE_IPV6:-1}" = 1 ]; exit ;;
  "network rm "*) log "network rm"; exit 0 ;;
  "network inspect "*) [ -n "${FAKE_NET_HAVE:-}" ] && echo "$FAKE_NET_HAVE"; exit 0 ;;
  # A Docker CLI before 25 knows no .DNSNames and fails the whole template (map has no entry for key).
  inspect*DNSNames*) echo 'template: :1:71: executing "" at <.DNSNames>: map has no entry for key "DNSNames"' >&2; exit 1 ;;
  inspect*) [ -z "${FAKE_INSPECT_FAIL:-}" ] || exit 1 ;;&
  inspect*com.docker.compose.service*) echo "${FAKE_SERVICE:-postgres False}"; exit 0 ;;
  inspect*NetworkSettings*) echo "${FAKE_ALIASES-[tabormat-postgres-1 postgres]}"; exit 0 ;;
esac
if [ "${1:-}" = compose ]; then
  shift
  while [ $# -gt 0 ]; do case "$1" in --project-directory|-f) shift 2 ;; *) break ;; esac; done
  case "$1" in
    config) [ "${2:-}" = --quiet ] || { [ -n "${FAKE_NET_WANT:-}" ] && printf 'name: tabormat\nnetworks:\n  default:\n    name: tabormat_default\n    enable_ipv6: %s\n' "$FAKE_NET_WANT"; } ;;
    ps) [ -n "${FAKE_PS:-}" ] && echo "$FAKE_PS" ;;
    up|down) log "$*" ;;
  esac
fi
exit 0
EOF
# stat: the files of this user shown as root's, so the folders of the test pass for a root installation (FAKE_STAT_REAL=1: as they are).
real_stat="$(command -v stat)"
cat > "$fakebin/stat" <<EOF
#!/usr/bin/env bash
out="\$("$real_stat" "\$@")" || exit
if [ -n "\${FAKE_STAT_REAL:-}" ]; then printf '%s\n' "\$out"; else printf '%s\n' "\$out" | sed "s/^$(id -u) /0 /;s/^$(id -un) /root /"; fi
EOF
export CURL_LOG="$work/curl.log"
printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$*" >> "$CURL_LOG"\nexit 7\n' > "$fakebin/curl"
printf '#!/usr/bin/env bash\nexit 0\n' > "$fakebin/flock"
printf '#!/usr/bin/env bash\nprintf "systemctl %%s\\n" "$*" >> "$FAKE_LOG"\nexit 0\n' > "$fakebin/systemctl"
chmod +x "$fakebin"/*
export PATH="$fakebin:$PATH"
# The application of the fake never answers: a run that gets as far as starting it gives up at once.
export TABORMAT_HEALTH_TIMEOUT=0

# run [env assignments…]: install.sh copied alone into a new folder, a first installation of the project tabormat. The units of systemd never go
# to this machine: a folder that does not exist stands for /etc/systemd/system.
run() {
  inst="$work/inst-$RANDOM$RANDOM"
  mkdir -p "$inst"
  cp "$script" "$inst/install.sh"
  : > "$CURL_LOG"; : > "$FAKE_LOG"
  set +e
  out="$(env TABORMAT_SYSTEMD_DIR="$work/no-systemd" "$@" TABORMAT_DOMAIN=tabor.example.cz TABORMAT_ACME_EMAIL=it@example.cz TABORMAT_VERSION=1.0.0 \
    bash "$inst/install.sh" < /dev/null 2>&1)"
  rc=$?
  set -e
}

# run_tree [env assignments…] [-- arguments…]: install.sh of the tree into a new folder (the files are copied from deploy/compose, nothing is
# downloaded).
run_tree() {
  local assign=()
  while (( $# > 0 )) && [ "$1" != -- ]; do assign+=("$1"); shift; done
  if (( $# > 0 )); then shift; fi
  inst="$work/inst-$RANDOM$RANDOM"
  : > "$CURL_LOG"; : > "$FAKE_LOG"
  set +e
  out="$(env TABORMAT_SYSTEMD_DIR="$work/no-systemd" ${assign[@]+"${assign[@]}"} TABORMAT_DOMAIN=tabor.example.cz TABORMAT_ACME_EMAIL=it@example.cz \
    TABORMAT_VERSION=1.0.0 TABORMAT_DIR="$inst" bash "$script" "$@" < /dev/null 2>&1)"
  rc=$?
  set -e
}

# rerun [env assignments…]: install.sh again in the folder of the last run (its .env exists now).
rerun() {
  : > "$FAKE_LOG"
  set +e
  out="$(env TABORMAT_SYSTEMD_DIR="$work/no-systemd" "$@" TABORMAT_DIR="$inst" bash "$script" < /dev/null 2>&1)"
  rc=$?
  set -e
}

said() { grep -qF -- "$1" <<< "$out"; }
not_said() { ! said "$1"; }
no_env() { [ ! -e "$inst/.env" ]; }
env_is() { [ -f "$inst/.env" ] && [ "$(sed -n "s/^$1=//p" "$inst/.env" | tail -n 1)" = "$2" ]; }
logged() { grep -qF -- "$1" "$FAKE_LOG"; }
not_logged() { ! logged "$1"; }
set_env() { sed -i "s#^$1=.*#$1=$2#" "$inst/.env"; }

# --- a project of the same name is already on the server --------------------------------------------------------------
# A reinstall after `rm -rf` of the folder (the volumes stayed) or a second folder with the default project name: new secrets would
# replace the containers of the existing instance, whose database keeps the old password.
run FAKE_PROJECT_VOLUMES=1
check "volumes of the project stay: exit 1" [ "$rc" = 1 ]
check "volumes of the project stay: the reason is said" said "projekt Docker Compose 'tabormat' už na tomto serveru je"
check "volumes of the project stay: no .env is written" no_env
check "volumes of the project stay: nothing is downloaded" [ ! -s "$CURL_LOG" ]

run FAKE_PROJECT_CONTAINERS=1
check "containers of the project run from elsewhere: exit 1" [ "$rc" = 1 ]
check "containers of the project run from elsewhere: the reason is said" said "projekt Docker Compose 'tabormat' už na tomto serveru je"

run
check "a new project: past the check, it stops at the first download" said "nejde stáhnout"
check "a new project: … not at the check" not_said "už na tomto serveru je"

# --- HTTPS (the default) ------------------------------------------------------------------------------------------------
run_tree
check "HTTPS: .env is written" [ -f "$inst/.env" ]
check "HTTPS: it got as far as starting the stack" logged "up -d"
check "HTTPS: TABORMAT_SITE_SCHEME empty (automatic HTTPS)" env_is TABORMAT_SITE_SCHEME ""
check "HTTPS: TABORMAT_HTTP_BIND empty (every address)" env_is TABORMAT_HTTP_BIND ""
check "HTTPS: no trusted proxy" env_is TABORMAT_TRUSTED_PROXIES ""
check "HTTPS: the ports 80 and 443" bash -c '[ "$(sed -n "s/^TABORMAT_HTTP_PORT=//p;s/^TABORMAT_HTTPS_PORT=//p" "$1" | paste -sd,)" = 80,443 ]' _ "$inst/.env"
check "HTTPS: no lock file is left in the folder (the lock is the folder itself)" [ ! -e "$inst/.tabormat.lock" ]
# Compose takes any value that is not empty for true: 0, false and no must switch HTTP only off everywhere.
for value in 0 false no; do
  run_tree TABORMAT_HTTP_ONLY="$value"
  check "TABORMAT_HTTP_ONLY=$value: HTTPS (TABORMAT_SITE_SCHEME empty)" env_is TABORMAT_SITE_SCHEME ""
  check "TABORMAT_HTTP_ONLY=$value: TABORMAT_HTTP_ONLY written empty" env_is TABORMAT_HTTP_ONLY ""
  check "TABORMAT_HTTP_ONLY=$value: no trusted proxy" env_is TABORMAT_TRUSTED_PROXIES ""
done
run TABORMAT_HTTP_ONLY=maybe
check "TABORMAT_HTTP_ONLY=maybe: refused" [ "$rc" = 1 ]
check "TABORMAT_HTTP_ONLY=maybe: the reason is said" said "TABORMAT_HTTP_ONLY smí být"
check "TABORMAT_HTTP_ONLY=maybe: no .env" no_env
run_tree TABORMAT_TRUSTED_PROXIES=gateway
check "HTTPS with TABORMAT_TRUSTED_PROXIES=gateway: refused (the port is open to the outside)" [ "$rc" = 1 ]
check "HTTPS with gateway: the reason is said" said "TABORMAT_TRUSTED_PROXIES=gateway platí jen v režimu HTTP-only"
check "HTTPS with gateway: no .env" no_env
# A range of every address holds the gateway of the project network, from which Docker hands over connections from outside too.
run_tree TABORMAT_TRUSTED_PROXIES=0.0.0.0/0
check "HTTPS with TABORMAT_TRUSTED_PROXIES=0.0.0.0/0: refused" [ "$rc" = 1 ]
check "HTTPS with 0.0.0.0/0: no .env" no_env

# --- HTTP only behind an own TLS proxy ------------------------------------------------------------------------------
# Every client of a port published on all addresses may reach Caddy from the gateway of the project network (docker-proxy, IPv6 over
# an IPv4 network, a container of another network): trusting private ranges there let anyone forge X-Forwarded-For.
for value in 1 true yes; do
  run_tree TABORMAT_HTTP_ONLY="$value"
  check "HTTP only ($value): TABORMAT_SITE_SCHEME=http://" env_is TABORMAT_SITE_SCHEME "http://"
  check "HTTP only ($value): the port of HTTP on 127.0.0.1 only" env_is TABORMAT_HTTP_BIND 127.0.0.1
  check "HTTP only ($value): only the gateway of the project network is trusted" env_is TABORMAT_TRUSTED_PROXIES gateway
done
check "HTTP only: TABORMAT_HTTP_ONLY written as 1" env_is TABORMAT_HTTP_ONLY 1
# The own TLS proxy of this server holds 80 and 443 on every address: HTTP only takes 8080 on the loopback and the HTTPS port (Caddy serves
# no TLS) a free port of the loopback, unless the ports are given.
check "HTTP only: the port of HTTP is 8080 (80 belongs to the proxy)" env_is TABORMAT_HTTP_PORT 8080
check "HTTP only: the HTTPS port is a free port of the loopback (443 belongs to the proxy)" env_is TABORMAT_HTTPS_PORT "127.0.0.1:"
run_tree -- --http-only
check "--http-only: the port of HTTP is 8080" env_is TABORMAT_HTTP_PORT 8080
check "--http-only: the HTTPS port on the loopback" env_is TABORMAT_HTTPS_PORT "127.0.0.1:"
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_PORT=9080 TABORMAT_HTTPS_PORT=127.0.0.1:9443
check "HTTP only with the ports given: TABORMAT_HTTP_PORT as given" env_is TABORMAT_HTTP_PORT 9080
check "HTTP only with the ports given: TABORMAT_HTTPS_PORT as given" env_is TABORMAT_HTTPS_PORT 127.0.0.1:9443
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_PORT=127.0.0.1:
check "HTTP only with the address in TABORMAT_HTTP_PORT (127.0.0.1:): accepted, the gateway trusted" env_is TABORMAT_TRUSTED_PROXIES gateway
check "HTTP only with the address in TABORMAT_HTTP_PORT: no second address in TABORMAT_HTTP_BIND" env_is TABORMAT_HTTP_BIND ""
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_BIND=0.0.0.0
check "HTTP only on 0.0.0.0 without TABORMAT_TRUSTED_PROXIES: refused" [ "$rc" = 1 ]
check "HTTP only on 0.0.0.0: the reason and the way are said" said "potřebuje v TABORMAT_TRUSTED_PROXIES přesnou adresu vaší TLS proxy"
check "HTTP only on 0.0.0.0: no .env" no_env
check "HTTP only on 0.0.0.0: nothing is downloaded or started" [ ! -s "$CURL_LOG" ]
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_PORT=0.0.0.0:80
check "HTTP only with 0.0.0.0 in TABORMAT_HTTP_PORT and no proxy: refused" [ "$rc" = 1 ]
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_BIND=10.0.0.2 TABORMAT_TRUSTED_PROXIES=gateway
check "HTTP only on 10.0.0.2 with gateway: refused (the gateway also carries clients from outside)" [ "$rc" = 1 ]
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_BIND=10.0.0.2 TABORMAT_TRUSTED_PROXIES=private_ranges
check "HTTP only on 10.0.0.2 with private_ranges: refused (the private ranges hold the gateway)" [ "$rc" = 1 ]
check "HTTP only on 10.0.0.2 with private_ranges: no .env" no_env
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_BIND=10.0.0.2 TABORMAT_TRUSTED_PROXIES='10.0.0.5/32 ::/0'
check "HTTP only on 10.0.0.2 with ::/0 among the proxies: refused" [ "$rc" = 1 ]
check "HTTP only on 10.0.0.2 with ::/0: no .env" no_env
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_TRUSTED_PROXIES=private_ranges
check "HTTP only on the loopback with private_ranges: accepted (only local clients reach the port)" env_is TABORMAT_TRUSTED_PROXIES private_ranges
run_tree TABORMAT_TRUSTED_PROXIES=private_ranges
check "HTTPS with private_ranges: refused" [ "$rc" = 1 ]
check "HTTPS with private_ranges: no .env" no_env
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_BIND=10.0.0.2 TABORMAT_TRUSTED_PROXIES='10.0.0.5/32 10.0.0.6/32'
check "HTTP only on 10.0.0.2 with the proxies of another machine: accepted" env_is TABORMAT_HTTP_BIND 10.0.0.2
check "HTTP only on 10.0.0.2: the proxies are written as given (quoted)" env_is TABORMAT_TRUSTED_PROXIES "'10.0.0.5/32 10.0.0.6/32'"
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_HTTP_BIND=127.0.0.1 TABORMAT_HTTP_PORT=127.0.0.1:8080
check "an address in TABORMAT_HTTP_PORT and TABORMAT_HTTP_BIND together: refused" said "adresu zadejte jen v TABORMAT_HTTP_BIND"
run_tree TABORMAT_HTTP_ONLY=1 TABORMAT_TRUSTED_PROXIES='10.0.0.5/32;rm'
check "a proxy that is not an address: refused" said "TABORMAT_TRUSTED_PROXIES"
check "a proxy that is not an address: no .env" no_env

# --- an existing .env -------------------------------------------------------------------------------------------------
# install.sh never rewrites .env: a value Compose reads that contradicts TABORMAT_HTTP_ONLY stops it with the lines to set.
run_tree TABORMAT_HTTP_ONLY=1
rerun
check "a second run with a matching .env: past the check, as far as the start" logged "up -d"
set_env TABORMAT_HTTP_ONLY 0
sum="$(sha256sum < "$inst/.env")"
rerun
check "TABORMAT_HTTP_ONLY=0 by hand, TABORMAT_SITE_SCHEME still http://: refused" [ "$rc" = 1 ]
check "… with the lines to set" said "TABORMAT_SITE_SCHEME="
check "… and nothing is started" not_logged "up -d"
check "… and .env is not rewritten" [ "$(sha256sum < "$inst/.env")" = "$sum" ]
set_env TABORMAT_HTTP_ONLY 1
set_env TABORMAT_HTTP_BIND 0.0.0.0
rerun
check "a bind outside the loopback with the gateway in .env: refused" said "potřebuje v TABORMAT_TRUSTED_PROXIES"
set_env TABORMAT_HTTP_BIND 127.0.0.1
rerun
check "the original .env again: as far as the start" logged "up -d"
# Compose reads `export KEY=…`, an indented line and an unquoted value up to " #" (docker compose config): install.sh reads .env the same way.
sed -i 's/^TABORMAT_HTTP_ONLY=.*/TABORMAT_HTTP_ONLY=1 # za nginx/; s/^TABORMAT_SITE_SCHEME=/  TABORMAT_SITE_SCHEME=/' "$inst/.env"
rerun
check "a comment after a value and an indented line, as Compose reads them: as far as the start" logged "up -d"
run_tree
printf 'export TABORMAT_TRUSTED_PROXIES=private_ranges\n' >> "$inst/.env"
rerun
check "an exported TABORMAT_TRUSTED_PROXIES=private_ranges with HTTPS: refused" [ "$rc" = 1 ]
check "… the reason is said" said "TABORMAT_TRUSTED_PROXIES=private_ranges platí jen v režimu HTTP-only"
check "… and nothing is started" not_logged "up -d"

# --- IPv6 of the network of the project ----------------------------------------------------------------------------
run_tree
check "Docker makes a network with IPv6: TABORMAT_IPV6=true" env_is TABORMAT_IPV6 true
check "… the network of the probe is removed" logged "network rm"
run_tree FAKE_IPV6=0
check "Docker cannot make a network with IPv6: TABORMAT_IPV6=false" env_is TABORMAT_IPV6 false
check "… and it is said" said "TABORMAT_IPV6=false"

# --- a changed network of the project -------------------------------------------------------------------------------
# Compose makes a changed network again and puts a container it does not recreate back without the name of its service.
run_tree
rerun FAKE_NET_WANT=true FAKE_NET_HAVE=false
check "network without IPv6, compose.yml asks for it: every container is made again (down)" logged "down"
check "… then up -d" logged "up -d"
check "… and it is said" said "Síť projektu se změnila"
rerun FAKE_NET_WANT=true FAKE_NET_HAVE=true
check "network as compose.yml asks for: no down" not_logged "down"
# Only a failed docker inspect is "unknown": a Docker CLI before 25 failed every template that named .DNSNames, and every run (the daily timer
# of update.sh too) recreated the whole stack.
rerun FAKE_NET_WANT=true FAKE_NET_HAVE=true FAKE_PS=0123456789ab
check "containers under the names of their services (a Docker CLI before 25 too): no down" not_logged "down"
rerun FAKE_NET_WANT=true FAKE_NET_HAVE=true FAKE_PS=0123456789ab FAKE_ALIASES="[tabormat-postgres-1]"
check "a container without the name of its service: every container is made again (down)" logged "down"
rerun FAKE_NET_WANT=true FAKE_NET_HAVE=true FAKE_PS=0123456789ab FAKE_ALIASES=""
check "a container outside the network (an empty answer): down" logged "down"
rerun FAKE_NET_WANT=true FAKE_NET_HAVE=true FAKE_PS=0123456789ab FAKE_INSPECT_FAIL=1
check "docker inspect fails (unknown): no down" not_logged "down"
rerun FAKE_NET_WANT=true FAKE_NET_HAVE=true FAKE_PS=0123456789ab FAKE_SERVICE="tabormat True" FAKE_ALIASES="[tabormat-tabormat-run-1]"
check "a left-over container of docker compose run: no down" not_logged "down"

# --- the daily retention of the backups -----------------------------------------------------------------------------
mkdir -p "$work/systemd"
run_tree TABORMAT_SYSTEMD_DIR="$work/systemd"
check "systemd: tabormat-prune.timer installed" [ -f "$work/systemd/tabormat-prune.timer" ]
check "systemd: the service runs update.sh prune of this installation" grep -qx "ExecStart=/bin/bash $inst/update.sh prune" "$work/systemd/tabormat-prune.service"
check "systemd: … in its folder" grep -qx "WorkingDirectory=$inst" "$work/systemd/tabormat-prune.service"
check "systemd: the timer is enabled and started" logged "systemctl enable --now tabormat-prune.timer"
check "systemd: it is said" said "časovač tabormat-prune je zapnutý"
check "systemd: the update timer is not turned on" not_logged "tabormat-update"
rm -f "$work/systemd"/*
run_tree TABORMAT_SYSTEMD_DIR="$work/systemd" TABORMAT_NO_PRUNE_TIMER=1
check "--no-prune-timer: no unit" [ ! -e "$work/systemd/tabormat-prune.timer" ]
check "--no-prune-timer: nothing enabled" not_logged "systemctl"
check "--no-prune-timer: the line for cron is printed" said "17 4 * * * /bin/bash $inst/update.sh prune"
run_tree
check "no systemd (or no right to its folder): the line for cron is printed" said "17 4 * * * /bin/bash $inst/update.sh prune"
check "no systemd: nothing enabled" not_logged "systemctl"
# The units carry the name of the project: a second installation on the server gets its own timer for its own backups.
rm -f "$work/systemd"/*
run_tree TABORMAT_SYSTEMD_DIR="$work/systemd" TABORMAT_PROJECT=tabor2
check "another project: its own units (tabormat-prune-tabor2)" [ -f "$work/systemd/tabormat-prune-tabor2.timer" ]
check "another project: the service runs update.sh prune of its folder" grep -qx "ExecStart=/bin/bash $inst/update.sh prune" "$work/systemd/tabormat-prune-tabor2.service"
check "another project: its timer is enabled" logged "systemctl enable --now tabormat-prune-tabor2.timer"
check "another project: it is said" said "časovač tabormat-prune-tabor2 je zapnutý"
check "another project: no unit of the default name" [ ! -e "$work/systemd/tabormat-prune.timer" ]
rerun TABORMAT_SYSTEMD_DIR="$work/systemd"
check "a second run of another project (the project from .env): its own timer again" logged "systemctl enable --now tabormat-prune-tabor2.timer"
check "a second run of another project: still no unit of the default name" [ ! -e "$work/systemd/tabormat-prune.timer" ]
# A unit of the same name that differs (the folder of another installation, an own edit) is kept, and nothing says the timer runs for this one.
rm -f "$work/systemd"/*
run_tree TABORMAT_SYSTEMD_DIR="$work/systemd"
first="$inst"
run_tree TABORMAT_SYSTEMD_DIR="$work/systemd"
check "a unit of another installation: it is kept" grep -qx "ExecStart=/bin/bash $first/update.sh prune" "$work/systemd/tabormat-prune.service"
check "a unit of another installation: nothing is enabled" not_logged "systemctl enable"
check "a unit of another installation: no timer is said to run" not_said "je zapnutý"
check "a unit of another installation: the line for cron of this one is printed" said "17 4 * * * /bin/bash $inst/update.sh prune"
# The timer runs update.sh as root: a folder (or a folder above it, or update.sh) that another user may change gets no unit, and no line for the
# crontab of root either.
rm -f "$work/systemd"/*
run_tree TABORMAT_SYSTEMD_DIR="$work/systemd" FAKE_STAT_REAL=1
check "a folder root does not own (a clone in a home): no unit" [ ! -e "$work/systemd/tabormat-prune.timer" ]
check "a folder root does not own: nothing enabled" not_logged "systemctl"
check "a folder root does not own: the reason is said" said "nepatří rootovi"
check "a folder root does not own: the line for the crontab of its owner" said "crontab -u $(id -un) -e"
check "a folder root does not own: … with this installation" said "17 4 * * * /bin/bash $inst/update.sh prune"
check "a folder root does not own: no line for the crontab of root" not_said "crontab uživatele root"
run_tree TABORMAT_SYSTEMD_DIR="$work/systemd"
rm -f "$work/systemd"/*
chmod g+w "$inst/update.sh"
rerun TABORMAT_SYSTEMD_DIR="$work/systemd"
check "update.sh writable by its group: no unit" [ ! -e "$work/systemd/tabormat-prune.timer" ]
check "update.sh writable by its group: the reason is said" said "nepatří rootovi"
chmod g-w "$inst/update.sh"

# --- the entrypoint of Caddy (compose.yml) --------------------------------------------------------------------------
# It runs before Caddy and knows the gateway of the project network: outside HTTP only on the loopback, a proxy that holds the gateway would let
# anyone Docker hands over through it forge X-Forwarded-For. Run by sh with a fake `ip` (the gateways 172.18.0.1 and fd12:3456:789a::1).
awk '/^      - \|$/ { f = 1; next } f && /^      - caddy-entrypoint$/ { exit } f { sub(/^        /, ""); gsub(/\$\$/, "$"); print }' \
  "$repo/deploy/compose/compose.yml" > "$work/entrypoint.sh"
mkdir -p "$work/ipbin"
cat > "$work/ipbin/ip" <<'EOF'
#!/bin/sh
case "$*" in
  "-4 route show default") echo "default via 172.18.0.1 dev eth0" ;;
  "-6 route show default") echo "default via fd12:3456:789a::1 dev eth0 metric 1024 pref medium" ;;
esac
EOF
chmod +x "$work/ipbin/ip"
# entry <scheme> <published HTTP> <trusted proxies>: the entrypoint with the environment compose.yml gives Caddy; the command prints the proxies.
entry() {
  set +e
  out="$(env PATH="$work/ipbin:$PATH" CADDY_SITE_SCHEME="$1" CADDY_HTTP_PUBLISHED="$2" CADDY_TRUSTED_PROXIES="$3" \
    sh -ec "$(cat "$work/entrypoint.sh")" caddy-entrypoint printenv CADDY_TRUSTED_PROXIES 2>&1)"
  rc=$?
  set -e
}
check "compose.yml: Caddy is told the address of HTTP exactly as it is published" \
  [ "$(grep -cF '${TABORMAT_HTTP_BIND:+${TABORMAT_HTTP_BIND}:}${TABORMAT_HTTP_PORT:-80}' "$repo/deploy/compose/compose.yml")" = 2 ]
entry "" 80 ""
check "entrypoint: HTTPS without proxies starts" [ "$rc" = 0 ]
entry "" 80 "203.0.113.10/32 198.51.100.0/24"
check "entrypoint: HTTPS with proxies outside the network of the project starts" [ "$rc:$out" = "0:203.0.113.10/32 198.51.100.0/24" ]
for proxy in 172.16.0.0/12 172.18.0.0/16 172.18.0.1 fd00::/8 fd12:3456:789a::/48 0.0.0.0/0 ::/0 gateway private_ranges; do
  entry "" 80 "203.0.113.10/32 $proxy"
  check "entrypoint: HTTPS with $proxy (holds the gateway): refused" [ "$rc" = 1 ]
  check "entrypoint: HTTPS with $proxy: the range is named" said "$proxy"
done
entry "http://" 127.0.0.1:8080 gateway
check "entrypoint: HTTP only on the loopback with gateway: the gateways of the network" [ "$rc:$out" = "0:172.18.0.1 fd12:3456:789a::1 " ]
entry "http://" "[::1]:8080" gateway
check "entrypoint: HTTP only on [::1] with gateway: the gateways" [ "$rc" = 0 ]
entry "http://" 127.0.0.1:8080 private_ranges
check "entrypoint: HTTP only on the loopback with private_ranges (only this server reaches the port): starts" [ "$rc:$out" = "0:private_ranges" ]
entry "http://" 10.0.0.2:8080 10.0.0.5/32
check "entrypoint: HTTP only on 10.0.0.2 with the proxy of another machine: starts" [ "$rc:$out" = "0:10.0.0.5/32" ]
for proxy in gateway 172.18.0.0/16 private_ranges; do
  entry "http://" 10.0.0.2:8080 "$proxy"
  check "entrypoint: HTTP only on 10.0.0.2 with $proxy: refused" [ "$rc" = 1 ]
done
entry "http://" 8080 gateway
check "entrypoint: HTTP only on every address with gateway: refused" [ "$rc" = 1 ]

printf '\n%d OK, %d CHYBA\n' "$PASSED" "$FAILURES"
(( FAILURES == 0 ))
