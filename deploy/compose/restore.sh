#!/usr/bin/env bash
# Restores a backup into a Tabormat installation made by install.sh (README.md next to this file):
#
#   restore.sh <záloha.zip> [--force]                 the ZIP downloaded in the application (database, files, keys)
#   restore.sh <backups/JMÉNO | JMÉNO> [--force]      a backup of update.sh (tabormat.dump, data.tar, env, manifest.txt)
#
# The database and the files are restored by the command restore of the image (dotnet Tabormat.Api.dll restore), the same one the
# hostings without Docker Compose run. It refuses (exit 2, nothing changes) a backup of a newer version, another key of the mail
# passwords than the backup's, and an instance with accounts or files without --force; with --force it saves the current database
# to /data/backups/pre-restore-*.dump first. .env is never overwritten: its JWT_SECRET and MAIL_SECRETS_KEY are compared with the
# backup and a different MAIL_SECRETS_KEY is refused (the stored mail passwords would not read).
#
# The application is stopped for the restore and started again afterwards; when the restore fails after it changed the instance,
# the application stays stopped (the output says how to go back).
# When the network of the project changed (TABORMAT_IPV6, an edited compose.yml), every container is made again first (down,
# up -d): Compose puts a container it does not recreate into a new network without its service name.
#
# Exit code 0 = restored and /health answers, 1 = error, 2 = refused (nothing changed, the application runs again).
set -euo pipefail
umask 077
export LC_ALL=C

SELF="$(readlink -f "${BASH_SOURCE[0]}")"
DIR="$(dirname "$SELF")"
ENV_FILE="$DIR/.env"
readonly RE_BACKUP='^[0-9]{8}T[0-9]{6}Z_[A-Za-z0-9.+-]+$'

say() { printf '%s\n' "$*" || true; }
warn() { printf 'VAROVÁNÍ: %s\n' "$*" >&2 || true; }
die() { printf 'CHYBA: %s\n' "$*" >&2 || true; exit 1; }
refuse() { printf 'ODMÍTNUTO: %s\nNic se nezměnilo.\n' "$*" >&2 || true; exit 2; }

usage() {
  cat <<'EOF'
Použití: restore.sh <záloha.zip | backups/JMÉNO> [--force]
  záloha.zip      záloha stažená v aplikaci (databáze, soubory, klíče)
  backups/JMÉNO   záloha, kterou udělal update.sh před aktualizací (databáze, /data)
  --force         nahradit instanci, která už má účty nebo soubory (databáze se předtím uloží do /data/backups)
Aplikace se po dobu obnovy zastaví. Soubor .env se nemění.
EOF
}

# --- cleanup ----------------------------------------------------------------------------------------------------------
RESTART_APP=0
# shellcheck disable=SC2329 # invoked by the EXIT trap
cleanup() {
  local rc=$?
  trap - EXIT
  if (( RESTART_APP )); then
    dc start tabormat >/dev/null 2>&1 || warn "aplikaci se nepodařilo znovu spustit (docker compose start tabormat)"
  fi
  exit "$rc"
}
trap cleanup EXIT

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

ENV_KEYS=()
# dc: docker compose over the installation, with .env as the only source of the configuration (as in update.sh).
dc() {
  (
    for k in "${ENV_KEYS[@]}"; do unset "$k" 2>/dev/null || true; done
    unset COMPOSE_FILE COMPOSE_PROFILES COMPOSE_PROJECT_NAME COMPOSE_ENV_FILES
    exec docker compose --project-directory "$DIR" -f "$DIR/compose.yml" "$@"
  )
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

# app_healthy: the application answers 200 on /health, asked inside its container (its port is not public).
app_healthy() {
  local r
  # shellcheck disable=SC2016 # $1 is expanded by the bash in the container
  r="$(dc exec -T tabormat bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080 && printf "GET %s HTTP/1.0\r\nHost: localhost\r\n\r\n" "$1" >&3 && cat <&3' \
    _ /health 2>/dev/null < /dev/null)" || return 1
  [[ "$r" =~ ^HTTP/1\.[01]\ 200\  ]]
}

wait_app() {
  local deadline=$((SECONDS + $1))
  until app_healthy; do
    if (( SECONDS >= deadline )); then return 1; fi
    sleep 3
  done
}

# restore_command <input file> <force>: the command restore of the image on the input (the standard input of the container). Its exit code.
restore_command() {
  local args=(restore -)
  if (( $2 )); then args+=(--force); fi
  dc run --rm --no-deps -T tabormat "${args[@]}" < "$1"
}

# secrets_value <secrets.json> <key>: a value of the keys file of the application (one key per line, as the application writes it).
secrets_value() {
  sed -n "s/^[[:space:]]*\"$2\"[[:space:]]*:[[:space:]]*\"\([^\"]*\)\".*/\1/p" "$1" | head -n 1
}

# check_keys <backup jwt> <backup mail key>: compares the keys the backup ran with to those .env sets now. A different key of the mail
# passwords is refused; a different signing key only signs everyone out.
check_keys() {
  local jwt="$1" mail="$2" now_jwt now_mail
  now_jwt="$(env_read "$ENV_FILE" JWT_SECRET)"
  now_mail="$(env_read "$ENV_FILE" MAIL_SECRETS_KEY)"
  if [ -n "$mail" ] && [ -n "$now_mail" ] && [ "$mail" != "$now_mail" ]; then
    refuse "MAIL_SECRETS_KEY v $ENV_FILE se liší od klíče zálohy a uložená hesla k poště by nešla přečíst. Nastavte ho na hodnotu ze zálohy, nebo ho z .env odeberte (pak platí klíč ze zálohy)."
  fi
  if [ -n "$jwt" ] && [ -n "$now_jwt" ] && [ "$jwt" != "$now_jwt" ]; then
    warn "JWT_SECRET v .env se liší od klíče zálohy: po obnově se všichni musí znovu přihlásit."
  fi
}

finish() {
  say "Spouštím aplikaci…"
  RESTART_APP=0
  dc up -d >/dev/null || die "docker compose up selhal (docker compose ps, docker compose logs tabormat)"
  if wait_app "${TABORMAT_HEALTH_TIMEOUT:-300}"; then
    say "OBNOVA OK: aplikace běží s obnovenými daty."
    exit 0
  fi
  die "aplikace po obnově neodpovídá na /health (docker compose logs tabormat)"
}

# after_command <exit code>: what the exit code of the command restore means for the installation.
after_command() {
  case "$1" in
    0) ;;
    2) say "Obnova odmítnuta, nic se nezměnilo (důvod výše)."; exit 2 ;;
    *)
      RESTART_APP=0
      say "Obnova selhala (výpis výše). Aplikace zůstává zastavená: když výpis říká „Nic se nezměnilo“, spusťte ji příkazem"
      say "  cd $(printf '%q' "$DIR") && docker compose up -d"
      say "Jinak nejdřív vraťte původní databázi ze souboru pre-restore-….dump, který jmenuje výpis výše (s --force se ukládá):"
      say "  cd $(printf '%q' "$DIR") && docker compose run --rm --no-deps tabormat restore /data/backups/pre-restore-ČAS.dump --force"
      say "a pak aplikaci spusťte (docker compose up -d)."
      exit 1 ;;
  esac
}

# --- the ZIP of the application ---------------------------------------------------------------------------------------
restore_zip() {
  local zip="$1" force="$2" rc=0
  say "Obnova zálohy aplikace $zip"
  RESTART_APP=1
  dc stop tabormat >/dev/null
  restore_command "$zip" "$force" || rc=$?
  after_command "$rc"
  finish
}

# --- a backup of update.sh --------------------------------------------------------------------------------------------
restore_update_backup() {
  local dir="$1" force="$2" name f want have rc=0 jwt mail work
  name="$(basename "$dir")"
  for f in tabormat.dump data.tar env manifest.txt; do
    [ -f "$dir/$f" ] || refuse "záloha $name nemá soubor $f"
  done
  for f in tabormat.dump data.tar env; do
    want="$(sed -n "s/^sha256 $f=\([0-9a-f]\{64\}\)$/\1/p" "$dir/manifest.txt")"
    have="$(sha256sum "$dir/$f" | cut -d' ' -f1)"
    [ -n "$want" ] && [ "$want" = "$have" ] || refuse "soubor $f zálohy $name nesouhlasí s manifest.txt (poškozená záloha)"
  done

  # The keys of the backup: .env of that time, else /data/secrets.json in data.tar (keys the application made).
  jwt="$(env_read "$dir/env" JWT_SECRET)"
  mail="$(env_read "$dir/env" MAIL_SECRETS_KEY)"
  work="$(mktemp -d)"
  if tar -xf "$dir/data.tar" -C "$work" ./secrets.json 2>/dev/null; then
    [ -n "$jwt" ] || jwt="$(secrets_value "$work/secrets.json" JwtSecret)"
    [ -n "$mail" ] || mail="$(secrets_value "$work/secrets.json" MailSecretsKey)"
  fi
  rm -rf -- "$work"
  if [ -n "$(env_read "$dir/env" MAIL_SECRETS_KEY)" ] && [ -z "$(env_read "$ENV_FILE" MAIL_SECRETS_KEY)" ]; then
    refuse "záloha $name měla MAIL_SECRETS_KEY v .env, současný .env ho nemá: nastavte ho na hodnotu z $dir/env, jinak by uložená hesla k poště nešla přečíst."
  fi
  check_keys "$jwt" "$mail"

  say "Obnova zálohy $name (databáze a /data)"
  RESTART_APP=1
  dc stop tabormat >/dev/null
  say "Obnovuji databázi…"
  restore_command "$dir/tabormat.dump" "$force" || rc=$?
  after_command "$rc"
  say "Obnovuji /data…"
  RESTART_APP=0
  dc run --rm --no-deps -T --entrypoint bash tabormat -c \
    'find /data -mindepth 1 -maxdepth 1 ! -name backups -exec rm -rf {} + && tar -C /data -xf -' < "$dir/data.tar" \
    || die "obnova /data selhala; databáze už je obnovená. Zopakujte obnovu se zálohou znovu (restore.sh $name --force)."
  finish
}

# --- main -------------------------------------------------------------------------------------------------------------
input=""
force=0
for arg in "$@"; do
  case "$arg" in
    -h|--help) usage; exit 0 ;;
    --force) force=1 ;;
    -*) usage >&2; die "neznámý přepínač '$arg'" ;;
    *) [ -z "$input" ] || { usage >&2; die "restore.sh bere jednu zálohu"; }; input="$arg" ;;
  esac
done
[ -n "$input" ] || { usage >&2; exit 1; }

command -v docker >/dev/null 2>&1 || die "Docker není nainstalovaný"
docker compose version >/dev/null 2>&1 || die "chybí plugin Docker Compose v2 (příkaz docker compose)"
for tool in flock sed sha256sum tar; do command -v "$tool" >/dev/null 2>&1 || die "chybí program $tool"; done
[ -f "$ENV_FILE" ] && [ -f "$DIR/compose.yml" ] || die "v $DIR chybí .env nebo compose.yml; nejdřív spusťte install.sh"

# The input: a file (the ZIP of the application), or a folder of update.sh (a path, or a name in backups/).
if [ -f "$input" ]; then
  kind=zip
  input="$(readlink -f "$input")"
  [ "$(head -c 4 "$input" | od -An -tx1 | tr -d ' \n')" = 504b0304 ] || refuse "$input není ZIP zálohy z aplikace (ani složka zálohy update.sh)"
elif [ -d "$input" ]; then
  kind=update
  input="$(readlink -f "$input")"
elif [[ "$input" =~ $RE_BACKUP ]] && [ -d "$DIR/backups/$input" ]; then
  kind=update
  input="$DIR/backups/$input"
else
  refuse "záloha $input neexistuje (ZIP z aplikace, nebo složka v $DIR/backups)"
fi

# The lock is the folder of the installation itself (as in install.sh and update.sh): no lock file that root would follow or truncate.
exec 9< "$DIR"
flock -w 600 9 || die "v $DIR běží instalace, aktualizace nebo obnova přes 10 minut"
trap '' HUP PIPE
mapfile -t ENV_KEYS < <(env_keys "$ENV_FILE")

if stack_needs_recreate; then
  say "Síť projektu se změnila ($RECREATE_WHY): všechny kontejnery se vytvoří znovu (docker compose down, pak docker compose up -d), data zůstávají ve svazcích."
  dc down || die "docker compose down selhal (výpis výše)"
  dc up -d || die "docker compose up selhal (výpis výše)"
fi
wait_postgres
if [ "$kind" = zip ]; then
  restore_zip "$input" "$force"
else
  restore_update_backup "$input" "$force"
fi
