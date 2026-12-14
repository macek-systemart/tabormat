#!/usr/bin/env bash
set -euo pipefail

if (( $# != 0 )); then
  printf '%s\n' 'Usage: bash tools/push-main.sh' >&2
  exit 2
fi

branch="$(git branch --show-current)"
if [[ "$branch" != "main" ]]; then
  printf '%s\n' "Refusing to push branch '$branch'; expected main." >&2
  exit 2
fi

if [[ -n "$(git status --porcelain)" ]]; then
  printf '%s\n' 'Refusing to push with a dirty worktree.' >&2
  exit 2
fi

# Brána proti úniku nad stromem i historií (zprávy commitů), dřív než cokoli odejde; denylist je gitignored .leak-denylist.
if [[ ! -f .leak-denylist ]]; then
  printf '%s\n' 'Refusing to push without .leak-denylist (the leak check needs it).' >&2
  exit 2
fi
bash tools/leak-check.sh --git . --history

git push origin main
