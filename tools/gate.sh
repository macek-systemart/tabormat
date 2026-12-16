#!/usr/bin/env bash
# Lokální quality gate (docs/TESTING.md). Jediné závazné ověření před commitem; CI je jen pojistka.
#   bash tools/gate.sh step                   — secrety → návod → build testovacích projektů (0 varování) → unit testy backendu ‖ frontendu
#   bash tools/gate.sh changed [--base <ref>] [--it "<filtr NUnit>"] [--e2e "<argumenty playwright test>"]
#                                             — jako step, ale build celého řešení; k tomu jen to, co se změnilo od posledního zeleného běhu
#                                               (tools/changed-tests.mjs): integrační třídy, e2e specy, strážci, drifty, testy skriptů serveru.
#                                               Stack e2e po sobě nesundává.
#   bash tools/gate.sh full                   — po buildu současně: unit testy · integrační testy v shardech (Docker) · image a stack e2e ·
#                                               drift EF/OpenAPI, zranitelnosti (.NET, npm); Playwright v kontejneru naskočí, až unit a integrační testy
#                                               skončí (jinak by tři skupiny procesů dusily CPU a e2e padalo na časové limity); na velkém stroji
#                                               (TABORMAT_BIG_HOST=1, od 12 jader) nečeká; nakonec testy skriptů serveru
#   --force                                   — spustí znovu, i když je strom už zelený (viz značka)
# Plná sada (full) patří před produkci; při práci stačí step a changed.
# Značka zeleného běhu: po zeleném běhu se do <git common dir>/tabormat-gate/<režim>-<hash stromu> zapíše sha, čas a stroj. Stejný strom (hash pracovního
# stromu bez ignorovaných souborů, po commitu = HEAD^{tree}) se v témže nebo slabším režimu nespouští znovu: full platí i pro changed a step, changed i pro step.
# Stroj: tools/hw-profile.mjs určí paralelismus (IT_SHARDS, E2E_WORKERS, NUNIT_WORKERS, TABORMAT_TIMEOUT_FACTOR, TABORMAT_BIG_HOST); co je v prostředí
# nastavené, se nepřepisuje. Zaseknutí: --blame-hang (test nad 5 min, integrační nad 10 min) a časový limit každé větve (unit 15 min, integrační 30 min,
# e2e 75 min, krát TABORMAT_TIMEOUT_FACTOR; čekání na zámek CPU se do limitu nepočítá, jen u Playwrightu ano: zámek bere e2e-stack.sh).
# Každá fáze má časovou značku, na konci se vytiskne tabulka (fáze, trvání, výsledek). Souběžné větve píšou do vlastních logů
# artifacts/gate/<větev>.log; selhání kterékoli větve = exit 1 s výpisem jejího logu, ostatní větve se zastaví.
# Exit 0 = zelené. Výstup testů zůstává v gitignored složkách (TestResults, test-results, artifacts).
set -euo pipefail
cd "$(dirname "$0")/.."

usage() { echo "usage: bash tools/gate.sh step|full|changed [--force] [changed: --base <ref> --it \"<filtr NUnit>\" --e2e \"<argumenty playwright test>\"]" >&2; exit 2; }

mode="${1:-step}"
case "$mode" in step|full|changed) shift || true ;; --force) mode=step ;; *) usage ;; esac
FORCE=0 BASE="" IT_EXTRA="" E2E_EXTRA=""
while [ $# -gt 0 ]; do
  case "$1" in
    --force) FORCE=1 ;;
    --base) [ $# -ge 2 ] || usage; BASE="$2"; shift ;;
    --it) [ $# -ge 2 ] || usage; IT_EXTRA="$2"; shift ;;
    --e2e) [ $# -ge 2 ] || usage; E2E_EXTRA="$2"; shift ;;
    *) usage ;;
  esac
  shift
done
{ [ "$mode" = changed ] || [ -z "$BASE$IT_EXTRA$E2E_EXTRA" ]; } || usage

LOGS=artifacts/gate
GATE_START=$SECONDS
PHASES=()   # "úroveň|název|sekundy|výsledek"
BRANCH_NAMES=()
BRANCH_PIDS=()

section() { printf '\n== %s ==\n' "$1"; }
fmt() { printf '%d:%02d' $(($1 / 60)) $(($1 % 60)); }

# --- Značka zeleného běhu -------------------------------------------------------------------------------------------------------------------------
GATE_DIR="$(git rev-parse --path-format=absolute --git-common-dir)/tabormat-gate"

# Hash pracovního stromu: dočasný index nad HEAD + všechno, co není ignorované (i necommitnuté a nové soubory); skutečný index se nemění.
tree_hash() {
  local dir idx rc=0
  dir="$(mktemp -d)"; idx="$dir/index"
  { GIT_INDEX_FILE="$idx" git read-tree HEAD && GIT_INDEX_FILE="$idx" git -c core.safecrlf=false add -A && GIT_INDEX_FILE="$idx" git write-tree; } || rc=$?
  rm -rf "$dir"
  return "$rc"
}

# Režimy, jejichž zelený běh platí i pro daný (slabší) režim.
covering_modes() {
  case "$1" in
    step) echo "step changed full" ;;
    changed) echo "changed full" ;;
    *) echo "full" ;;
  esac
}

marker_hit() {
  local m f
  for m in $(covering_modes "$mode"); do
    f="$GATE_DIR/$m-$TREE"
    [ -f "$f" ] || continue
    local time host
    time="$(sed -n 's/.*time=\([^ ]*\).*/\1/p' "$f")"; host="$(sed -n 's/.*host=\(.*\)$/\1/p' "$f")"
    echo "GATE $mode: už zelené na tomto stromu ($time, $host) — přeskočeno, --force spustí znovu"
    return 0
  done
  return 1
}

write_marker() {
  local now
  now="$(tree_hash)" || return 0
  if [ "$now" != "$TREE" ]; then
    echo "GATE $mode: strom se během běhu změnil, značka zeleného běhu se nezapíše" >&2
    return 0
  fi
  mkdir -p "$GATE_DIR"
  printf 'sha=%s time=%s host=%s\n' "$(git rev-parse HEAD)" "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$(hostname)" > "$GATE_DIR/$mode-$TREE"
}

# Výslovný výběr (--base, --it, --e2e) se značkou nepřeskakuje: značka platí jen pro výchozí výběr. Se zadanou --base se značka nezapisuje
# (užší báze by tvrdila víc, než se ověřilo).
TREE="$(tree_hash)" || { echo "hash pracovního stromu se nepodařilo spočítat" >&2; exit 1; }
if [ "$FORCE" = 0 ] && [ -z "$BASE$IT_EXTRA$E2E_EXTRA" ] && marker_hit; then exit 0; fi

# --- Stroj ----------------------------------------------------------------------------------------------------------------------------------------
eval "$(node tools/hw-profile.mjs)" || true
echo "${TABORMAT_HW_SUMMARY:-stroj: profil nedostupný, platí výchozí hodnoty}"
# timeout s --kill-after (GNU coreutils i uutils v Ubuntu 26.04); zkouší se chování, ne jméno implementace.
timeout --kill-after=1 5 true 2>/dev/null || { echo "chybí timeout s --kill-after (GNU coreutils nebo uutils; macOS: brew install coreutils)" >&2; exit 2; }

print_table() {
  printf '\n== souhrn (%s) ==\n' "$mode"
  printf '%-48s %8s  %s\n' "fáze" "trvání" "výsledek"
  local row level name secs result indent
  for row in "${PHASES[@]}"; do
    IFS='|' read -r level name secs result <<<"$row"
    indent=""; [ "$level" = "1" ] && indent="  "
    printf '%-48s %8s  %s\n' "$indent$name" "$(fmt "$secs")" "$result"
  done
  printf '%-48s %8s\n' "celkem" "$(fmt $((SECONDS - GATE_START)))"
}

# Sekvenční fáze: výstup jde na terminál, selhání ukončí bránu.
phase() {
  local name="$1" t0=$SECONDS rc=0; shift
  section "$name"
  "$@" || rc=$?
  PHASES+=("0|$name|$((SECONDS - t0))|$([ "$rc" = 0 ] && echo OK || echo SELHALO)")
  [ "$rc" = 0 ] || { print_table; echo "GATE $mode: SELHALO ($name)" >&2; exit 1; }
}

# Podfáze uvnitř větve: zapíše řádek do artifacts/gate/<větev>.phases (tabulka je přidá pod větev).
subphase() {
  local branch="$1" name="$2" t0=$SECONDS rc=0; shift 2
  printf '\n== %s ==\n' "$name"
  "$@" || rc=$?
  printf '%s|%s|%s\n' "$name" "$((SECONDS - t0))" "$([ "$rc" = 0 ] && echo OK || echo SELHALO)" >> "$LOGS/$branch.phases"
  return "$rc"
}

# Větev běží na pozadí ve vlastní skupině procesů a píše do vlastního logu.
branch() {
  local name="$1"; shift
  : > "$LOGS/$name.phases"
  (
    t0=$SECONDS rc=0
    "$@" > "$LOGS/$name.log" 2>&1 || rc=$?
    echo "$rc $((SECONDS - t0))" > "$LOGS/$name.status"
    exit "$rc"
  ) &
  BRANCH_NAMES+=("$name")
  BRANCH_PIDS+=("$!")
}

stop_branches() {
  local pid
  for pid in "${BRANCH_PIDS[@]}"; do
    kill -TERM -- "-$pid" 2>/dev/null || kill -TERM "$pid" 2>/dev/null || true
  done
}

# Čeká na všechny větve; první selhání ostatní zastaví. Vrací 0, když všechny skončily zeleně.
join_branches() {
  local failed="" i pid alive
  while :; do
    alive=0
    for i in "${!BRANCH_PIDS[@]}"; do
      pid="${BRANCH_PIDS[$i]}"
      [ -n "$pid" ] || continue
      if kill -0 "$pid" 2>/dev/null; then
        alive=1
      else
        wait "$pid" 2>/dev/null || { [ -n "$failed" ] || failed="${BRANCH_NAMES[$i]}"; }
        BRANCH_PIDS[$i]=""
      fi
    done
    if [ -n "$failed" ] && [ "$alive" = 1 ]; then
      echo "větev $failed selhala, ostatní se zastavují" >&2
      for i in "${!BRANCH_PIDS[@]}"; do
        [ -z "${BRANCH_PIDS[$i]}" ] || { kill -TERM -- "-${BRANCH_PIDS[$i]}" 2>/dev/null || kill -TERM "${BRANCH_PIDS[$i]}" 2>/dev/null || true; }
      done
      wait 2>/dev/null || true
      alive=0
    fi
    [ "$alive" = 0 ] && break
    sleep 1
  done
  local name rc secs line sub subsecs subresult result any_failed=0
  for name in "${BRANCH_NAMES[@]}"; do
    rc=""; secs=0
    [ -f "$LOGS/$name.status" ] && read -r rc secs < "$LOGS/$name.status"
    if [ -z "$rc" ]; then result="zastaveno"; any_failed=1
    elif [ "$rc" != 0 ]; then result="SELHALO"; any_failed=1
    else result="OK"; fi
    PHASES+=("0|větev $name|$secs|$result")
    while IFS='|' read -r sub subsecs subresult; do
      [ -n "$sub" ] && PHASES+=("1|$sub|$subsecs|$subresult")
    done < "$LOGS/$name.phases"
  done
  if [ "$any_failed" != 0 ]; then
    for name in "${BRANCH_NAMES[@]}"; do
      rc=""
      [ -f "$LOGS/$name.status" ] && read -r rc _ < "$LOGS/$name.status"
      if [ -n "$rc" ] && [ "$rc" != 0 ]; then
        printf '\n==== log větve %s (%s/%s.log, posledních 150 řádků) ====\n' "$name" "$LOGS" "$name" >&2
        tail -n 150 "$LOGS/$name.log" >&2
      fi
    done
  fi
  BRANCH_NAMES=()
  BRANCH_PIDS=()
  return "$any_failed"
}

# Při přerušení (Ctrl-C) nebo chybě zastaví větve a smaže e2e stack (jen ten, který postavil full; changed ho nechává běžet).
cleanup() {
  local rc=$?
  trap - EXIT INT TERM
  [ "${#BRANCH_PIDS[@]}" -eq 0 ] || stop_branches
  if [ -f "$LOGS/e2e-stack-up" ]; then
    bash tools/e2e-stack.sh down >/dev/null 2>&1 || true
    rm -f "$LOGS/e2e-stack-up"
  fi
  exit "$rc"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
set -m

mkdir -p "$LOGS"
find "$LOGS" -mindepth 1 -delete

prepare() {
  dotnet tool restore >/dev/null || return 1
  [ -d src/Tabormat.Frontend/node_modules ] || (cd src/Tabormat.Frontend && npm ci --no-audit --no-fund)
}

secrets() {
  # Pracovní strom trackovaných a staged souborů: GitHub tokeny, živé Stripe klíče, webhook secrety, privátní klíče
  # a commitnuté .env (agentní nástroje umí importovat MCP konfiguraci i s tokeny do konfigurace v repu).
  if git grep -nIE 'github_pat_[A-Za-z0-9_]{20,}|gh[pousr]_[A-Za-z0-9]{30,}|(sk|rk)_live_[A-Za-z0-9]{10,}|whsec_[A-Za-z0-9]{16,}|-----BEGIN [A-Z ]*PRIVATE KEY-----' \
       | sed -E 's/^([^:]+:[0-9]+):.*/\1/' >&2; then
    echo "V trackovaném souboru je secret (výše soubor:řádek) — odstraň ho, secrety patří do gitignored .env / .env.local" >&2; return 1
  fi
  if git ls-files | grep -E '(^|/)[^/]*\.env$' >&2; then
    echo "Commitnutý .env soubor (výše) — patří do .gitignore" >&2; return 1
  fi
  echo "žádné secrety"
}

# Brána proti úniku (gitleaks, trufflehog, denylist) nad vším, co jde commitnout. Denylist má jen správce projektu (gitignored
# .leak-denylist); bez něj se krok viditelně přeskočí a kontrolu udělá CI se secretem LEAK_DENYLIST.
leak_check() {
  if [ ! -f .leak-denylist ]; then
    echo "leak-check přeskočen: chybí .leak-denylist (má ho jen správce projektu, CI kontroluje vždy)"; return 0
  fi
  bash tools/leak-check.sh --git .
}

# Uživatelský návod (tools/manual.mjs): každá obrazovka má kapitolu se screenshotem; v `changed` se změněnou obrazovkou se mění i návod.
manual_check() {
  node --test tools/test-manual.mjs >/dev/null || { node --test tools/test-manual.mjs >&2; return 1; }
  node tools/manual.mjs --check || return 1
  [ "$mode" != changed ] || node tools/manual.mjs --changed ${BASE:+--base "$BASE"}
}

# Těžké běhy berou zámek CPU (D-148): build a testy sdílený (smějí běžet spolu), Playwright výhradní (tools/e2e-stack.sh test), takže cizí
# build nebo testy neběží vedle Playwrightu jiného agenta. Zámek drží jen krátký obal každého příkazu; větve brány se mezi sebou neblokují.
limit_s() { awk -v m="$1" -v f="${TABORMAT_TIMEOUT_FACTOR:-1}" 'BEGIN { printf "%d", m * f * 60 }'; }
limit_min() { awk -v m="$1" -v f="${TABORMAT_TIMEOUT_FACTOR:-1}" 'BEGIN { printf "%g", m * f }'; }

# Spustí externí příkaz na pozadí a čeká na něj; TERM a INT brány se předají dál. Coreutils timeout běží ve vlastní skupině procesů, takže by ho
# skupinový TERM větve (Ctrl-C, selhání jiné větve) minul a testy by dobíhaly osiřelé (bez zámku CPU se ho cpu-lock.sh nezúčastní).
forwarding() {
  local rc=0 child saved
  saved="$(trap -p TERM INT)"
  "$@" &
  child=$!
  trap 'kill -TERM "$child" 2>/dev/null' TERM INT
  wait "$child" || rc=$?
  while kill -0 "$child" 2>/dev/null; do wait "$child" || rc=$?; done
  trap - TERM INT
  eval "$saved"
  return "$rc"
}

# Těžký příkaz: sdílený zámek CPU a uvnitř něj časový limit v minutách (čekání na zámek se do limitu nepočítá, to hlídá cpu-lock.sh sám).
# Coreutils timeout při vypršení ukončí celý strom procesů (exit 124, po 30 s KILL).
heavy() {
  local label="$1" minutes="$2" rc=0; shift 2
  forwarding bash tools/cpu-lock.sh shared "$label" -- timeout --kill-after=30 "$(limit_s "$minutes")" "$@" || rc=$?
  if [ "$rc" = 124 ] || [ "$rc" = 137 ]; then echo "větev $label překročila limit $(limit_min "$minutes") min" >&2; fi
  return "$rc"
}

# Příkaz pod časovým limitem mimo zámek CPU (e2e-stack.sh si zámek bere sám); skript pod ním při TERM uklidí kontejner. Do limitu se počítá i čekání
# na výhradní zámek v e2e-stack.sh (výchozí nejvýš 45 min, pak exit 75).
limited() {
  local label="$1" minutes="$2" rc=0; shift 2
  forwarding timeout --kill-after=60 "$(limit_s "$minutes")" "$@" || rc=$?
  if [ "$rc" = 124 ] || [ "$rc" = 137 ]; then echo "větev $label překročila limit $(limit_min "$minutes") min" >&2; fi
  return "$rc"
}

# step staví jen testovací projekty s jejich závislostmi (bez AppHostu s Aspire a integračních testů), changed a full celé řešení.
BUILD_TARGET=Tabormat.slnx
BUILD_LABEL="build celého řešení (Release, warnings as errors)"
if [ "$mode" = step ]; then
  BUILD_TARGET=tools/gate-step.slnf
  BUILD_LABEL="build testovacích projektů (Release, warnings as errors)"
fi
build() { heavy build 20 dotnet build "$BUILD_TARGET" -c Release -nologo -v q; }

# --blame-hang: test, který běží déle než 5 min, ukončí testhost a log řekne který (bez dumpu, ten má stovky MB). NUnit.NumberOfTestWorkers jde
# NUnit3TestAdapteru přes runsettings; unit a bUnit běží naráz, proto každý dostane polovinu jader (NUNIT_WORKERS).
BLAME=(--blame-hang --blame-hang-timeout 5m --blame-hang-dump-type none)
unit_backend() { heavy unit-backend 15 dotnet test tests/Tabormat.Tests -c Release --no-build --nologo "${BLAME[@]}" -- "NUnit.NumberOfTestWorkers=${NUNIT_WORKERS:-2}"; }
unit_frontend() { heavy unit-frontend 15 dotnet test tests/Tabormat.Frontend.Tests -c Release --no-build --nologo "${BLAME[@]}" -- "NUnit.NumberOfTestWorkers=${NUNIT_WORKERS:-2}"; }

# Integrační testy: zámek (shared) a limit (IT_TIMEOUT_MIN, výchozí 30) si bere it-shards.mjs sám; changed předává filtr NUnit.
integration() {
  local rc=0
  if [ -n "${IT_FILTER:-}" ]; then node tools/it-shards.mjs run --filter "$IT_FILTER" || rc=$?; else node tools/it-shards.mjs run || rc=$?; fi
  if [ "$rc" = 124 ]; then echo "větev integration překročila limit" >&2; fi
  return "$rc"
}

# EF, OpenAPI, zranitelnosti. OpenAPI přebuilduje Tabormat.Api (-p:GenerateOpenApi=true); image e2e se staví v Dockeru nad vlastní kopií zdrojů,
# takže se s tím buildem o obj nepře.
ef_drift() {
  dotnet ef migrations has-pending-model-changes -p src/Tabormat.Infrastructure -s src/Tabormat.Api -c TabormatDbContext --no-build --configuration Release
}

openapi_drift() {
  bash tools/gen-api-client.sh --client >/dev/null || return 1
  git diff --exit-code -- src/Tabormat.Api/contract \
    || { echo "OpenAPI kontrakt se liší od commitnuté verze — commitni výstup tools/gen-api-client.sh" >&2; return 1; }
  git diff --exit-code -- src/Tabormat.Frontend/ApiClient/TabormatApiClient.Generated.cs \
    || { echo "NSwag klient neodpovídá kontraktu — commitni výstup tools/gen-api-client.sh --client (B-001)" >&2; return 1; }
}

vulnerable_dotnet() {
  local vuln
  vuln="$(dotnet list Tabormat.slnx package --vulnerable --include-transitive 2>&1 || true)"
  if printf '%s\n' "$vuln" | grep -E '^\s+>' | grep -qE '\b(High|Critical)\b'; then
    printf '%s\n' "$vuln" | grep -E 'Project|^\s+>' >&2
    echo "Zranitelný .NET balíček (High/Critical)" >&2; return 1
  fi
  printf '%s\n' "$vuln" | grep -E '^\s+>' || echo "žádné zranitelné .NET balíčky"
}

vulnerable_npm() {
  # Audit čte jen package-lock.json (node_modules netřeba), vyžaduje síť; nedostupný registr gate shodí.
  local dir
  for dir in web src/Tabormat.Frontend tests/e2e; do
    [ -f "$dir/package-lock.json" ] || continue
    echo "$dir"
    (cd "$dir" && npm audit --omit=dev --audit-level=high) \
      || { echo "Zranitelná produkční npm závislost (High/Critical) nebo audit selhal v $dir" >&2; return 1; }
  done
}

drift() {
  subphase drift "EF model vs. migrace" ef_drift || return 1
  subphase drift "OpenAPI kontrakt a NSwag klient bez driftu" openapi_drift || return 1
  subphase drift "zranitelné .NET balíčky (D-005)" vulnerable_dotnet || return 1
  subphase drift "zranitelné npm balíčky (D-005)" vulnerable_npm
}

# changed: jen drifty, které výběr vyžádal.
drift_changed() {
  [ "${CT_EF_DRIFT:-0}" = 0 ] || subphase drift "EF model vs. migrace" ef_drift || return 1
  [ "${CT_OPENAPI_DRIFT:-0}" = 0 ] || subphase drift "OpenAPI kontrakt a NSwag klient bez driftu" openapi_drift
}

# Čeká, až skončí (jakkoli) větve ze seznamu: čtyři Chromia plus unit a integrační testy by si vzaly víc CPU, než host má, a testy s prodlevou
# (60 s na test, 15 s na očekávání) by padaly na vyhladovění procesoru, ne na chybě (D-137). Celkový čas to nezhoršuje: e2e samo využije všechna jádra.
# Větev, která zmizela bez zápisu stavu (zabitá zvenčí), se nečeká.
wait_for_branches() {
  local name i
  for name in "$@"; do
    until [ -f "$LOGS/$name.status" ]; do
      for i in "${!BRANCH_NAMES[@]}"; do
        [ "${BRANCH_NAMES[$i]}" = "$name" ] && ! kill -0 "${BRANCH_PIDS[$i]}" 2>/dev/null && break 2
      done
      sleep 2
    done
  done
}

# Testy skriptů serveru bez Dockeru (sekundy, bez zámku CPU): v changed vybrané podle změn, ve full všechny (tools/changed-tests.mjs).
script_tests() {
  local t
  for t in "$@"; do
    printf '\n== %s ==\n' "$t"
    bash "$t" || return 1
  done
}

ensure_e2e_deps() { [ -d tests/e2e/node_modules ] || (cd tests/e2e && npm ci --no-audit --no-fund); }

e2e() {
  ensure_e2e_deps || return 1
  touch "$LOGS/e2e-stack-up"
  subphase e2e "e2e image a stack up" bash tools/e2e-stack.sh up || return 1
  # Na velkém stroji (TABORMAT_BIG_HOST=1) Playwright na unit a integrační testy nečeká.
  if [ "${TABORMAT_BIG_HOST:-0}" != 1 ]; then
    subphase e2e "čekání na unit a integrační testy (CPU)" wait_for_branches unit-backend unit-frontend integration || return 1
  fi
  subphase e2e "Playwright (kontejner)" limited e2e 75 bash tools/e2e-stack.sh test
}

# changed: stack se postaví (nebo se nechá běžet, e2e-stack.sh up je idempotentní) a vybrané běhy Playwrightu jdou jeden po druhém; první selhání skončí.
# Argumenty běhů jsou z changed-tests.mjs už uvozené pro shell.
e2e_changed() {
  local i args
  ensure_e2e_deps || return 1
  bash tools/e2e-stack.sh up || return 1
  for i in $(seq 1 "$CT_E2E_RUNS"); do
    eval "args=\$CT_E2E_RUN_$i"
    printf '\n== e2e běh %s/%s: %s ==\n' "$i" "$CT_E2E_RUNS" "$args"
    eval "limited e2e 75 bash tools/e2e-stack.sh test $args" || return 1
  done
  echo "stack běží, \`bash tools/e2e-stack.sh down\` ho zastaví"
}

if [ "$mode" = "changed" ]; then
  # Výběr testů se vypíše hned na začátku (báze, změněné soubory, vybrané třídy a specy s důvody), ještě před buildem.
  section "výběr testů podle změn"
  sel_args=()
  [ -z "$BASE" ] || sel_args+=(--base "$BASE")
  [ -z "$IT_EXTRA" ] || sel_args+=(--it "$IT_EXTRA")
  [ -z "$E2E_EXTRA" ] || sel_args+=(--e2e "$E2E_EXTRA")
  selection="$(node tools/changed-tests.mjs --shell "${sel_args[@]}")" || { echo "GATE changed: výběr testů selhal" >&2; exit 1; }
  eval "$selection"
  IT_FILTER=""
  [ "$CT_IT_MODE" != filter ] || IT_FILTER="$CT_IT_FILTER"
fi

phase "tools + npm" prepare
phase "secrety v trackovaných souborech" secrets
phase "brána proti úniku (leak-check)" leak_check
phase "návod odpovídá aplikaci" manual_check
phase "$BUILD_LABEL" build

if [ "$mode" = "step" ]; then
  section "unit testy (backend ‖ frontend)"
  branch unit-backend unit_backend
  branch unit-frontend unit_frontend
  join_branches || { print_table; echo "GATE step: SELHALO" >&2; exit 1; }
  grep -hE 'Passed!|Failed!' "$LOGS/unit-backend.log" "$LOGS/unit-frontend.log" || true
  print_table
  write_marker
  echo; echo "GATE step: OK"; exit 0
fi

if [ "$mode" = "changed" ]; then
  section "souběžné větve: unit ‖ integrační (výběr) ‖ drift (výběr)"
  branch unit-backend unit_backend
  branch unit-frontend unit_frontend
  [ "$CT_IT_MODE" = none ] || branch integration integration
  if [ "$CT_EF_DRIFT" = 1 ] || [ "$CT_OPENAPI_DRIFT" = 1 ]; then branch drift drift_changed; fi
  join_branches || { print_table; echo "GATE changed: SELHALO" >&2; exit 1; }
  for log in unit-backend unit-frontend integration; do
    [ ! -f "$LOGS/$log.log" ] || grep -hE 'Passed!|Failed!|Integrační testy celkem' "$LOGS/$log.log" || true
  done
  if [ -n "${CT_SCRIPTS:-}" ]; then
    # shellcheck disable=SC2086 # a list of paths without spaces (changed-tests.mjs)
    phase "testy skriptů serveru (výběr)" script_tests $CT_SCRIPTS
  else
    echo "testy skriptů serveru: výběr nic nevyžaduje"
  fi
  if [ "$CT_E2E_RUNS" != 0 ]; then
    phase "e2e (výběr, $CT_E2E_RUNS běhů)" e2e_changed
  else
    echo "e2e: výběr nic nevyžaduje"
  fi
  print_table
  [ -n "$BASE" ] || write_marker
  echo; echo "GATE changed: OK"; exit 0
fi

section "souběžné větve: unit ‖ integrační (shardy) ‖ e2e (Playwright až po nich, na velkém stroji hned) ‖ drift"
branch unit-backend unit_backend
branch unit-frontend unit_frontend
branch integration integration
branch e2e e2e
branch drift drift
join_branches || { print_table; echo "GATE full: SELHALO" >&2; exit 1; }
mapfile -t all_script_tests < <(node tools/changed-tests.mjs --script-tests)
phase "testy skriptů serveru" script_tests "${all_script_tests[@]}"

for log in unit-backend unit-frontend integration; do
  grep -hE 'Passed!|Failed!|Integrační testy celkem' "$LOGS/$log.log" || true
done
grep -hE '^\s+[0-9]+ (passed|failed|skipped|flaky)' "$LOGS/e2e.log" || true
print_table
write_marker
echo; echo "GATE full: OK"
