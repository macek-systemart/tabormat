#!/usr/bin/env bash
# Zámek CPU (D-148): těžké běhy testů nesmějí soupeřit o procesor s Playwrightem jiného agenta ani s vlastním (D-137: čtyři Chromia
# vyčerpají 4 jádra a testy padají na časových limitech, ne na chybě).
#   bash tools/cpu-lock.sh shared|exclusive <štítek> -- příkaz [argumenty…]
# `shared`    — unit, bUnit, integrační testy, build: smějí běžet spolu, ale ne vedle `exclusive`.
# `exclusive` — Playwright (`tools/e2e-stack.sh test`): běží sám, počká na všechny `shared`.
# Čtenáři-písař nad `flock` (soubor mimo repo, sdílený všemi worktrees na stroji) s přednostním písařem: dokud výhradní žádost čeká,
# nové sdílené se řadí za ni (jinak by ji souvislý proud testů vyhladověl). Při čekání vypíše, na koho se čeká (worktree, štítek, pid).
# Zámek drží tento skript (ne příkaz), takže ho nezdědí démoni, které příkaz spustí (VBCSCompiler, testhost); skončí-li skript, zámek se uvolní.
# Vnořené volání (env TABORMAT_CPU_LOCKED) zámek znovu nebere: shared pod shared i shared pod exclusive projde, exclusive pod shared je chyba.
# Proměnné: TABORMAT_CPU_LOCK=off vypne zámek; TABORMAT_CPU_LOCK_FILE přebije cestu (výchozí /tmp/tabormat-cpu.lock; testy);
# TABORMAT_CPU_LOCK_MAX_WAIT je nejdelší čekání na zámek v minutách (výchozí 45, smí být desetinné), pak exit 75 s výpisem držitele.
# Bez funkčního `flock` se příkaz spustí rovnou, bez zámku (jednořádková hláška). Funkčnost se zkouší na deskriptoru v dočasném souboru:
# Git Bash na Windows najde `flock` z MSYS2 (jiný běhový modul msys-2.0 než jeho bash), který na zděděném deskriptoru hlásí „Bad file descriptor“.
# `bash tools/cpu-lock.sh --probe` jen provede zkoušku (exit 0 = zámek funguje); stejnou zkoušku používají testy.
set -uo pipefail

usage() { echo "usage: bash tools/cpu-lock.sh shared|exclusive <štítek> -- příkaz [argumenty…]" >&2; exit 2; }

flock_works() {
  command -v flock >/dev/null 2>&1 || return 1
  local probe rc
  probe="$(mktemp "${TMPDIR:-/tmp}/tabormat-flock-probe.XXXXXX" 2>/dev/null)" || return 1
  ( exec {fd}>>"$probe" && flock -x -n "$fd" && flock -u "$fd" && flock -s -w 1 "$fd" ) >/dev/null 2>&1
  rc=$?
  rm -f "$probe"
  return "$rc"
}

if [ "${1:-}" = "--probe" ]; then flock_works && exit 0 || exit 1; fi

mode="${1:-}"; label="${2:-}"
case "$mode" in shared|exclusive) ;; *) usage ;; esac
[ -n "$label" ] && [ "${3:-}" = "--" ] && [ "$#" -ge 4 ] || usage
shift 3

if [ "${TABORMAT_CPU_LOCK:-}" = "off" ]; then exec "$@"; fi
if [ -n "${TABORMAT_CPU_LOCKED:-}" ]; then
  if [ "$TABORMAT_CPU_LOCKED" = "shared" ] && [ "$mode" = "exclusive" ]; then
    echo "cpu-lock: '$label' chce výhradní zámek, ale nadřazený proces drží jen sdílený (zvýšení zámku není možné)" >&2; exit 2
  fi
  exec "$@"
fi
if ! flock_works; then
  echo "cpu-lock: flock není k dispozici nebo na deskriptoru nefunguje (Git Bash na Windows?), '$label' běží bez zámku CPU" >&2
  exec "$@"
fi

base="${TABORMAT_CPU_LOCK_FILE:-/tmp/tabormat-cpu.lock}"
registry="$base.d"
mkdir -p "$registry"
# `|` odděluje pole; na stejný zámek se čeká přes dva soubory: brána (řadí žádosti) a data (vlastní zámek).
exec {gate_fd}>>"$base.gate"
exec {data_fd}>>"$base"
self="$registry/$$"

register() { printf '%s|%s|%s|%s|%s|%s\n' "$1" "$mode" "$label" "$$" "$(date +%H:%M:%S)" "$PWD" > "$self"; }
cleanup() { rm -f "$self"; }
trap cleanup EXIT

# Kdo zámek drží nebo na něj čeká (jen živé procesy, bez sebe).
show_others() {
  local f state m l pid since cwd
  for f in "$registry"/*; do
    [ -f "$f" ] && [ "$f" != "$self" ] || continue
    IFS='|' read -r state m l pid since cwd < "$f" || continue
    kill -0 "$pid" 2>/dev/null || { rm -f "$f"; continue; }
    echo "  $state: $m '$l' (pid $pid, od $since, $cwd)" >&2
  done
}

max_wait="${TABORMAT_CPU_LOCK_MAX_WAIT:-45}"
[[ "$max_wait" =~ ^[0-9]+([.][0-9]+)?$ ]] || max_wait=45
max_wait_s="$(awk -v m="$max_wait" 'BEGIN { printf "%d", m * 60 + 0.5 }')"
wait_started=$SECONDS

# Čeká na zámek na deskriptoru: čeká-li déle než dvě vteřiny (krátké řazení v bráně se nehlásí) a pak každou minutu, napíše, na koho čeká.
# Celkové čekání (obě fronty dohromady) je omezené: po TABORMAT_CPU_LOCK_MAX_WAIT minutách exit 75.
acquire() {
  local fd="$1" kind="$2" left slice
  flock "$kind" -w 2 -E 200 "$fd" && return 0
  echo "cpu-lock: '$label' ($mode) čeká na zámek CPU, drží nebo čeká:" >&2
  show_others
  while :; do
    left=$((max_wait_s - (SECONDS - wait_started)))
    if [ "$left" -le 0 ]; then
      echo "cpu-lock: '$label' čekal $max_wait min, drží:" >&2
      show_others
      exit 75
    fi
    slice=$((left < 60 ? left : 60))
    flock "$kind" -w "$slice" -E 200 "$fd"
    case $? in
      0) return 0 ;;
      200) [ "$slice" -lt 60 ] || { echo "cpu-lock: '$label' ($mode) čeká už $(((SECONDS - wait_started) / 60)) min, drží nebo čeká:" >&2; show_others; } ;;
      *) echo "cpu-lock: flock selhal" >&2; exit 1 ;;
    esac
  done
}

register "čeká"
acquire "$gate_fd" -x                       # řada žádostí: písař v ní čeká na čtenáře, čtenáři za ním
if [ "$mode" = "exclusive" ]; then
  acquire "$data_fd" -x
else
  acquire "$data_fd" -s
fi
flock -u "$gate_fd"
register "drží"

export TABORMAT_CPU_LOCKED="$mode"
# Příkaz nedědí deskriptory zámku (démoni by ho drželi věčně); signály se předají, zámek se uvolní až po jeho konci.
"$@" {gate_fd}>&- {data_fd}>&- &
child=$!
trap 'kill -TERM "$child" 2>/dev/null' TERM INT
wait "$child"
rc=$?
while kill -0 "$child" 2>/dev/null; do wait "$child"; rc=$?; done
exit "$rc"
