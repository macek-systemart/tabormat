#!/usr/bin/env bash
# Test of deploy/compose/restore.sh without Docker: the script runs in a throw-away installation folder with a fake `docker` (it records what it
# was asked to do; the command restore of the image is played by FAKE_RESTORE_EXIT and records the bytes it got on its standard input;
# FAKE_NET_WANT and FAKE_NET_HAVE play the IPv6 of the network of the project, FAKE_PS and FAKE_NAMES its containers, as a Docker CLI before 25
# that fails a template with .DNSNames). The command itself (checks, pg_restore, files) has its own
# tests (BackupRestorerTests, BackupRestoreTests); this one checks the script around it: which input goes where, --force, the keys of .env,
# the checksums of an update.sh backup, a changed network, and when the application is started again.
#   bash tools/test-restore-sh.sh
# Needs bash, GNU coreutils, tar and sha256sum. Exit 0 = every check passed. gate.sh runs it when restore.sh or the test changes (changed-tests.mjs):
# changed-tests: deploy/compose/restore.sh
set -euo pipefail
export LC_ALL=C
cd "$(dirname "$0")/.."
repo="$PWD"

work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT
fakebin="$work/bin"
mkdir -p "$fakebin"
export FAKE_LOG="$work/fake.log"
export FAKE_STDIN="$work/stdin"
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
  network) [ "${2:-}" = inspect ] && [ -n "${FAKE_NET_HAVE:-}" ] && echo "$FAKE_NET_HAVE"; exit 0 ;;
  inspect)
    # A Docker CLI before 25 knows no .DNSNames and fails the whole template (map has no entry for key).
    case "${3:-}" in *DNSNames*) echo 'template: map has no entry for key "DNSNames"' >&2; exit 1 ;; esac
    case "${3:-}" in
      *com.docker.compose.service*) echo "postgres False" ;;
      *NetworkSettings*) echo "${FAKE_NAMES-[tabormat-postgres-1 postgres]}" ;;
    esac
    exit 0 ;;
  *) exit 0 ;;
esac
while [ $# -gt 0 ]; do
  case "$1" in --project-directory|-f) shift 2 ;; version) exit 0 ;; *) break ;; esac
done
sub="${1:-}"; shift || true
case "$sub" in
  stop|start|down) log "$sub $*" ;;
  up) log "up $*" ;;
  config) [ -n "${FAKE_NET_WANT:-}" ] && printf 'name: tabormat\nnetworks:\n  default:\n    name: tabormat_default\n    enable_ipv6: %s\n' "$FAKE_NET_WANT" ;;
  ps) [ -n "${FAKE_PS:-}" ] && echo "$FAKE_PS" ;;
  exec)
    case "$*" in
      *pg_isready*) exit 0 ;;
      *tabormat\ bash*) [ "${FAKE_HEALTHY:-1}" = 1 ] && printf 'HTTP/1.1 200 OK\r\n\r\nHealthy' ; exit 0 ;;
    esac ;;
  run)
    cat > "$FAKE_STDIN"
    log "run $*"
    case "$*" in
      *--entrypoint\ bash*) exit 0 ;;
      *) echo "${FAKE_RESTORE_MESSAGE:-}" >&2; exit "${FAKE_RESTORE_EXIT:-0}" ;;
    esac ;;
esac
exit 0
EOF
printf '#!/usr/bin/env bash\nexit 0\n' > "$fakebin/flock"
chmod +x "$fakebin"/*
export PATH="$fakebin:$PATH"
export TABORMAT_HEALTH_TIMEOUT=1

# install <env lines…>: a new installation folder with restore.sh, compose.yml and .env.
install() {
  inst="$work/inst-$RANDOM$RANDOM"
  mkdir -p "$inst/backups"
  cp "${TABORMAT_TEST_RESTORE_SH:-$repo/deploy/compose/restore.sh}" "$inst/restore.sh"
  chmod +x "$inst/restore.sh"
  echo "services: {}" > "$inst/compose.yml"
  printf '%s\n' "TABORMAT_VERSION=1.2.3" "POSTGRES_PASSWORD=heslo" "$@" > "$inst/.env"
  : > "$FAKE_LOG"
  rm -f "$FAKE_STDIN"
}

# update_backup <name> <env lines…>: a backup of update.sh in backups/<name> with a manifest of its checksums; secrets.json in data.tar
# when SECRETS_JSON is set.
update_backup() {
  local name="$1" dir data f
  shift
  dir="$inst/backups/$name"
  data="$work/data-$RANDOM"
  mkdir -p "$dir" "$data/uploads"
  printf 'PGDMP-zaloha' > "$dir/tabormat.dump"
  echo "logo" > "$data/uploads/logo.png"
  if [ -n "${SECRETS_JSON:-}" ]; then printf '%s\n' "$SECRETS_JSON" > "$data/secrets.json"; fi
  tar -C "$data" -cf "$dir/data.tar" .
  printf '%s\n' "$@" > "$dir/env"
  {
    printf 'version=1.2.2\n'
    for f in tabormat.dump data.tar env; do printf 'sha256 %s=%s\n' "$f" "$(sha256sum "$dir/$f" | cut -d' ' -f1)"; done
  } > "$dir/manifest.txt"
}

run() {
  set +e
  out="$("$inst/restore.sh" "$@" 2>&1)"
  rc=$?
  set -e
}

logged() { grep -qF -- "$1" "$FAKE_LOG"; }
# started: the whole stack was started after the restore (`up -d`; the database alone is `up -d --no-recreate postgres`).
started() { grep -qxF -- "up -d" "$FAKE_LOG"; }
not_started() { ! started; }
not_logged() { ! grep -qF -- "$1" "$FAKE_LOG"; }
said() { grep -qF -- "$1" <<< "$out"; }

zip="$work/zaloha.zip"
printf 'PK\003\004 obsah zipu' > "$zip"

# --- the ZIP of the application ---------------------------------------------------------------------------------------
install
run "$zip"
check "ZIP: exit 0" [ "$rc" = 0 ]
check "ZIP: the application is stopped for the restore" logged "stop tabormat"
check "ZIP: the command restore gets the ZIP on its standard input" cmp -s "$zip" "$FAKE_STDIN"
check "ZIP: without --force the command is asked without it" logged "run --rm --no-deps -T tabormat restore -"
check "ZIP: … and not with it" not_logged "restore - --force"
check "ZIP: the application is started and answers" started
check "ZIP: the result is said" said "OBNOVA OK"

install
run "$zip" --force
check "ZIP --force: passed to the command" logged "run --rm --no-deps -T tabormat restore - --force"

install
FAKE_RESTORE_EXIT=2 run "$zip"
check "refused by the command: exit 2" [ "$rc" = 2 ]
check "refused by the command: the application runs again" logged "start tabormat"
check "refused by the command: nothing else is run" not_started

install
FAKE_RESTORE_EXIT=1 run "$zip" --force
check "failed command: exit 1" [ "$rc" = 1 ]
check "failed command: the application stays stopped" not_logged "start tabormat"
check "failed command: … and is not started" not_started
check "failed command: the way back is said" said "pre-restore"
check "failed command: … as a command of the host" said "docker compose run --rm --no-deps tabormat restore /data/backups/pre-restore-"

install
FAKE_HEALTHY=0 run "$zip"
check "no /health after the restore: exit 1" [ "$rc" = 1 ]

install
printf 'not a zip' > "$work/fotka.jpg"
run "$work/fotka.jpg"
check "a file that is no ZIP: exit 2 before anything" [ "$rc" = 2 ]
check "a file that is no ZIP: docker is not asked" not_logged "stop"

install
run "$work/neexistuje.zip"
check "a missing backup: exit 2" [ "$rc" = 2 ]

install
run "$zip" --yes
check "an unknown switch: exit 1" [ "$rc" = 1 ]

# --- a backup of update.sh --------------------------------------------------------------------------------------------
NAME="20261212T101500Z_1.2.2"
install
update_backup "$NAME" "TABORMAT_VERSION=1.2.2"
run "$NAME" --force
check "update.sh backup by its name: exit 0" [ "$rc" = 0 ]
check "update.sh backup: the database goes to the command restore with --force" logged "run --rm --no-deps -T tabormat restore - --force"
check "update.sh backup: /data is replaced without its folder backups" logged "! -name backups"
check "update.sh backup: the last input is data.tar" cmp -s "$inst/backups/$NAME/data.tar" "$FAKE_STDIN"
check "update.sh backup: the application is started" started

install
update_backup "$NAME" "TABORMAT_VERSION=1.2.2"
run "$inst/backups/$NAME"
check "update.sh backup by its path: exit 0" [ "$rc" = 0 ]
check "update.sh backup without --force: the command is asked without it" not_logged "restore - --force"

install
update_backup "$NAME" "TABORMAT_VERSION=1.2.2"
FAKE_RESTORE_EXIT=2 run "$NAME"
check "update.sh backup refused by the command: exit 2" [ "$rc" = 2 ]
check "update.sh backup refused by the command: /data stays" not_logged "--entrypoint bash"

install
update_backup "$NAME" "TABORMAT_VERSION=1.2.2"
printf 'x' >> "$inst/backups/$NAME/data.tar"
run "$NAME" --force
check "a damaged update.sh backup: exit 2" [ "$rc" = 2 ]
check "a damaged update.sh backup: the checksum is named" said "data.tar"
check "a damaged update.sh backup: docker is not asked" not_logged "stop"

install "MAIL_SECRETS_KEY=klic-ted"
update_backup "$NAME" "TABORMAT_VERSION=1.2.2" "MAIL_SECRETS_KEY=klic-zalohy"
run "$NAME" --force
check "another MAIL_SECRETS_KEY in .env: exit 2" [ "$rc" = 2 ]
check "another MAIL_SECRETS_KEY in .env: nothing is run" not_logged "stop"
check "another MAIL_SECRETS_KEY in .env: the key is never printed" bash -c '! grep -q "klic-zalohy\|klic-ted" <<< "$1"' _ "$out"

install
update_backup "$NAME" "TABORMAT_VERSION=1.2.2" "MAIL_SECRETS_KEY=klic-zalohy"
run "$NAME" --force
check "a backup with MAIL_SECRETS_KEY in .env, now none: exit 2" [ "$rc" = 2 ]
check "a backup with MAIL_SECRETS_KEY in .env, now none: it says where the key is" said "env"

install "MAIL_SECRETS_KEY=klic-z-aplikace"
SECRETS_JSON='{
  "JwtSecret": "jwt-z-aplikace",
  "MailSecretsKey": "klic-z-aplikace"
}' update_backup "$NAME" "TABORMAT_VERSION=1.2.2"
run "$NAME" --force
check "the key of secrets.json in data.tar, the same in .env: exit 0" [ "$rc" = 0 ]

install "MAIL_SECRETS_KEY=jiny-klic"
SECRETS_JSON='{
  "MailSecretsKey": "klic-z-aplikace"
}' update_backup "$NAME" "TABORMAT_VERSION=1.2.2"
run "$NAME" --force
check "the key of secrets.json in data.tar, another one in .env: exit 2" [ "$rc" = 2 ]

install "JWT_SECRET=jiny-podpis"
update_backup "$NAME" "TABORMAT_VERSION=1.2.2" "JWT_SECRET=podpis-zalohy"
run "$NAME" --force
check "another JWT_SECRET: restored with a warning" [ "$rc" = 0 ]
check "another JWT_SECRET: the warning" said "znovu přihlásit"

# --- a changed network of the project ----------------------------------------------------------------------------------
# Compose makes a changed network again and puts a container it does not recreate back without the name of its service (the
# database started alone would even stay out of it): every container is made again before the database is asked.
install "TABORMAT_IPV6=false"
FAKE_NET_WANT=false FAKE_NET_HAVE=true run "$zip"
check "IPv6 of the network changed: exit 0" [ "$rc" = 0 ]
check "IPv6 of the network changed: down first" [ "$(head -n 1 "$FAKE_LOG")" = "down " ]
check "IPv6 of the network changed: never with the volumes" not_logged "down -v"
check "IPv6 of the network changed: it is said" said "Síť projektu se změnila"
install
FAKE_NET_WANT=true FAKE_NET_HAVE=true run "$zip"
check "the network as compose.yml asks for: no down" not_logged "down"
install
FAKE_NET_WANT=true FAKE_NET_HAVE=true FAKE_PS=0123456789ab run "$zip"
check "containers under the names of their services (a Docker CLI before 25 too): no down" not_logged "down"
install
FAKE_NET_WANT=true FAKE_NET_HAVE=true FAKE_PS=0123456789ab FAKE_NAMES="[tabormat-postgres-1]" run "$zip"
check "a container without the name of its service: down" logged "down"
install
run "$zip"
check "no lock file is left in the folder (the lock is the folder itself)" [ ! -e "$inst/.tabormat.lock" ]

printf '\n%s kontrol prošlo, %s selhalo\n' "$PASSED" "$FAILURES"
(( FAILURES == 0 ))
