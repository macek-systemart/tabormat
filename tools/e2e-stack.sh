#!/usr/bin/env bash
# E2E stack (deploy/e2e/compose.yml): tabormat (API i frontend v jednom image z kořenového Dockerfile), tabormat-demo (tentýž image jako veřejné
# demo, port 15082), postgres, mailpit, greenmail, fake-google (falešný Google pro přihlášení rodičů, port 18090).
#   bash tools/e2e-stack.sh up             — build image z kořenového Dockerfile + start, čeká na zdravou aplikaci; idempotentní (viz níže)
#   bash tools/e2e-stack.sh status         — běží stack? odpovídá otisk nasazeného stacku vstupům v tomto worktree? (exit 0 jen když ano)
#   bash tools/e2e-stack.sh test [args]    — Playwright v kontejneru proti stacku z tohoto worktree (args = argumenty `playwright test`), pod výhradním
#                                            zámkem CPU (D-148); nasazený cizí otisk pod stejným zámkem nejdřív přestaví. `up` a `down` berou týž zámek.
#   bash tools/e2e-stack.sh down           — zastaví a smaže stack (data jsou v tmpfs, žádné volumes nevznikají)
#   bash tools/e2e-stack.sh logs [služba]  — posledních 200 řádků logů aplikace (služba tabormat-demo: logy dema)
# Proměnné: E2E_WORKERS přebije počet workerů Playwrightu (s E2E_GLOBAL_TIMEOUT_MIN a TABORMAT_TIMEOUT_FACTOR je kontejner Playwrightu přebírá
# z prostředí, viz tests/e2e/support/timeouts.ts).
# Image se staví stejným Dockerfile jako produkční (Tailwind, `dotnet publish` frontendu do wwwroot API, bez e2e varianty), takže e2e testuje
# to, co se nasazuje, včetně CSP s hashem importmapy z publikovaného index.html. Vrstvy z Docker cache drží restore a build.
# Proč Playwright v kontejneru: docs/TESTING.md §7, D-136.
#
# `up` je idempotentní. Otisk vstupů (hash obsahu souborů včetně necommitnutých a nových, bez ignorovaných: src/, Directory.*.props, global.json,
# .editorconfig, Dockerfile, .dockerignore, deploy/e2e) je štítek `tabormat.e2e.fingerprint` kontejneru tabormat. Stack je jeden na stroj,
# ale worktree je víc, takže pravdu o tom, co běží, říká kontejner (docker inspect). Běží-li stack zdravý a otisk se rovná aktuálnímu, `up`
# skončí za pár vteřin beze změny; jinak `docker compose up -d --build --wait` přestaví jen image a kontejnery, které se změnily.
set -euo pipefail
cd "$(dirname "$0")/.."
compose=(docker compose -f deploy/e2e/compose.yml)

# Verze obrazu s Playwrightem = verze @playwright/test z tests/e2e/package.json (pevná, bez ^ a ~).
export PLAYWRIGHT_VERSION
PLAYWRIGHT_VERSION="$(node -p "require('./tests/e2e/package.json').devDependencies['@playwright/test'].replace(/^[^0-9]+/, '')")"

# Otisk vstupů (16 znaků): vše, z čeho se skládá běžící stack. Počítá se z obsahu souborů
# `git ls-files -co` (sledované i nové, ne ignorované), takže vidí i necommitnuté změny a nové soubory; smazaný sledovaný soubor se přeskočí.
fingerprint() {
  node --input-type=module - <<'JS'
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
const specs = ['src', 'Directory.*.props', 'global.json', '.editorconfig', 'Dockerfile', '.dockerignore', 'deploy/e2e'];
const files = execFileSync('git', ['ls-files', '-z', '-c', '-o', '--exclude-standard', '--', ...specs], { encoding: 'utf8', maxBuffer: 1 << 28 });
const hash = createHash('sha256');
for (const file of [...new Set(files.split('\0').filter(Boolean))].sort()) {
  if (!existsSync(file)) continue;
  hash.update(`${file}\0${createHash('sha256').update(readFileSync(file)).digest('hex')}\n`);
}
process.stdout.write(hash.digest('hex').slice(0, 16));
JS
}

# Obě instance aplikace (hlavní a demo; frontend i API na jednom originu) odpovídají.
apps_respond() {
  local base
  for base in http://localhost:15081 http://localhost:15082; do
    curl -fsS --max-time 3 "$base/" >/dev/null 2>&1 && curl -fsS --max-time 3 "$base/health" >/dev/null 2>&1 || return 1
  done
}

# Obě instance aplikace odpovídají a všechny služby stacku (bez profilu runner) běží.
stack_healthy() {
  apps_respond || return 1
  [ "$("${compose[@]}" ps --services --status running 2>/dev/null | sort | tr '\n' ' ')" = "$("${compose[@]}" config --services 2>/dev/null | sort | tr '\n' ' ')" ]
}

# Otisk, se kterým byl nasazen běžící kontejner tabormat (`none`, když stack neběží nebo ho nasadil někdo bez otisku).
deployed_fingerprint() {
  local id
  id="$("${compose[@]}" ps -q tabormat 2>/dev/null | head -n 1)"
  { [ -n "$id" ] && docker inspect --format '{{ index .Config.Labels "tabormat.e2e.fingerprint" }}' "$id" 2>/dev/null; } || echo none
}

case "${1:-}" in
  up)
    # Stack je jeden na stroj, worktree je víc: přestavba pod výhradním zámkem CPU nikdy neproběhne uprostřed cizího Playwrightu.
    if [ -z "${TABORMAT_CPU_LOCKED:-}" ]; then exec bash tools/cpu-lock.sh exclusive e2e-stack-up -- bash tools/e2e-stack.sh up; fi
    stack_fp="$(fingerprint)"
    if stack_healthy && [ "$(deployed_fingerprint)" = "$stack_fp" ]; then
      echo "e2e stack běží, beze změny (otisk $stack_fp): aplikace http://localhost:15081 · demo http://localhost:15082 · Mailpit http://localhost:18025"
      exit 0
    fi
    export E2E_FINGERPRINT="$stack_fp"
    # Nenaběhne-li služba, hned se vypíše stav a konec logů všech (po `down` už by je nebylo kde číst).
    "${compose[@]}" up -d --build --remove-orphans --wait --wait-timeout 300 \
      || { "${compose[@]}" ps -a >&2; "${compose[@]}" logs --no-color --tail 60 >&2; echo "e2e stack nenaběhl" >&2; exit 1; }
    for i in $(seq 1 60); do
      if apps_respond; then
        echo "e2e stack: aplikace http://localhost:15081 · demo http://localhost:15082 · Mailpit http://localhost:18025"
        exit 0
      fi
      sleep 2
    done
    "${compose[@]}" logs --tail 100 tabormat tabormat-demo >&2
    echo "e2e stack nenaběhl" >&2; exit 1 ;;
  status)
    stack_fp="$(fingerprint)"
    if ! stack_healthy; then echo "e2e stack neběží (nebo není zdravý): bash tools/e2e-stack.sh up"; exit 1; fi
    deployed="$(deployed_fingerprint)"
    if [ "$deployed" = "$stack_fp" ]; then echo "e2e stack běží, otisk aktuální ($stack_fp)"; exit 0; fi
    echo "e2e stack běží, ale otisk je zastaralý (nasazený $deployed, aktuální $stack_fp): bash tools/e2e-stack.sh up ho přestaví" >&2; exit 1 ;;
  test)
    shift
    [ -d tests/e2e/node_modules ] || (cd tests/e2e && npm ci --no-audit --no-fund)
    # Soubory, které Playwright zapíše do repa (test-results, artifacts), mají patřit uživateli hostu, ne rootovi kontejneru.
    if [ "$(uname -s)" = "Linux" ]; then export E2E_UID E2E_GID; E2E_UID="$(id -u)"; E2E_GID="$(id -g)"; fi
    # Kontejner Playwrightu má jméno a při TERM, INT i běžném konci se zruší: brána ho při vypršení limitu ukončí TERMem skriptu a samotný
    # kontejner by jinak běžel dál (stack zůstává běžet). Příkaz běží na pozadí a skript čeká přes `wait`, protože bash spustí obsluhu
    # signálu až po skončení příkazu na popředí, tedy po skončení testů.
    pw_name="tabormat-e2e-pw-$$"
    runner=""
    stop_runner() {
      [ -z "$runner" ] || kill "$runner" 2>/dev/null || true
      docker rm -f "$pw_name" >/dev/null 2>&1 || true
    }
    trap stop_runner EXIT
    trap 'stop_runner; exit 143' TERM
    trap 'stop_runner; exit 130' INT
    # Čtyři Chromia vyčerpají všechna jádra: výhradní zámek CPU (D-148), aby vedle nich neběžely cizí testy ani buildy (viz tools/cpu-lock.sh).
    # Pod stejným zámkem se nejdřív ověří, že běží stack z tohoto worktree (`up` ho jinak přestaví): mezi `up` a `test` ho mohl přestavět
    # jiný worktree a testy by běžely proti cizímu kódu. Jiné `up` ani `down` mezitím neproběhne, protože obojí bere výhradní zámek.
    bash tools/cpu-lock.sh exclusive playwright -- bash -c 'bash tools/e2e-stack.sh up && exec "$@"' e2e-stack-test \
      "${compose[@]}" run --rm --no-deps -T --name "$pw_name" playwright node node_modules/@playwright/test/cli.js test "$@" &
    runner=$!
    status=0
    wait "$runner" || status=$?
    runner=""
    exit "$status" ;;
  down)
    if [ -z "${TABORMAT_CPU_LOCKED:-}" ]; then exec bash tools/cpu-lock.sh exclusive e2e-stack-down -- bash tools/e2e-stack.sh down; fi
    "${compose[@]}" down --remove-orphans ;;
  logs)
    "${compose[@]}" logs --tail 200 "${2:-tabormat}" ;;
  *)
    echo "usage: bash tools/e2e-stack.sh up|status|test [playwright args]|down|logs" >&2; exit 2 ;;
esac
