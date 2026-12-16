#!/usr/bin/env bash
# Screenshots of the user manual: web/src/assets/screenshots/*.webp from the scenarios tests/e2e/specs/manual.
#   bash tools/manual-screenshots.sh                  all of them, on a fresh e2e stack (the demo data as the seeder makes them)
#   bash tools/manual-screenshots.sh -g "pošta"       only the scenarios that match, on the running stack (arguments of `playwright test`)
# Look at every changed picture before the commit: made-up people only, no birth number, no health data.
set -euo pipefail
cd "$(dirname "$0")/.."
export E2E_MANUAL=1
# Tests change the demo data and the stack keeps them until it is taken down.
[ $# -gt 0 ] || bash tools/e2e-stack.sh down
bash tools/e2e-stack.sh test --workers=1 "$@"
node tools/manual.mjs --check
