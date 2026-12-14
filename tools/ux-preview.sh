#!/usr/bin/env bash
# Náhled frontendu z aktuálního checkoutu (i worktree) proti aplikaci běžícího e2e stacku — pro UX review a ruční ověření,
# když stack (bash tools/e2e-stack.sh up) běží z jiného checkoutu nebo ho sdílí víc agentů.
#   bash tools/ux-preview.sh <port>    — publish frontendu (bez trimmingu) a server na http://localhost:<port>
# Data a přihlášení jsou ze sdíleného e2e stacku (aplikace http://localhost:15081, Mailpit http://localhost:18025); server náhledu
# přeposílá /api a /health na ni, takže frontend volá API na vlastním originu.
# Výstup publish je v artifacts/ux-preview/<port> (gitignored). Server běží v popředí (Ctrl+C / kill ukončí) a skončí
# se skriptem: na Windows Git Bash `exec node` nenahradí bash (zůstane jeho zástupce a po jeho zabití node držel port),
# proto node běží jako potomek, kterého past při ukončení skriptu zabije; zabití skriptu bez pasti (SIGKILL) pohlídá
# sám server (UX_PREVIEW_WATCH_PID: skončí, když zmizí tento skript nebo kterýkoli shell nad ním — zastavení úlohy
# agenta zabije jen vnější `bash -c "… && bash tools/ux-preview.sh"`, skript i node by jinak běžely dál).
set -euo pipefail
cd "$(dirname "$0")/.."

port="${1:?usage: bash tools/ux-preview.sh <port>}"
curl -fsS http://localhost:15081/health >/dev/null || { echo "e2e stack neběží (bash tools/e2e-stack.sh up)" >&2; exit 1; }
out="artifacts/ux-preview/$port"
[ -d src/Tabormat.Frontend/node_modules ] || (cd src/Tabormat.Frontend && npm ci --no-audit --no-fund)
rm -rf "$out"
dotnet publish src/Tabormat.Frontend -c Release -o "$out" -p:PublishTrimmed=false -nologo -v q
# PID skriptu a všech shellů nad ním (agent zabije jen ten nejvnější), na Git Bash jejich Windowsová PID.
ancestry() {
  local pid=$$ pids=""
  while [ -n "$pid" ] && [ "$pid" -gt 1 ] 2>/dev/null; do
    pids="$pids,$(cat "/proc/$pid/winpid" 2>/dev/null || echo "$pid")"
    pid="$(cat "/proc/$pid/ppid" 2>/dev/null || sed 's/.*) //' "/proc/$pid/stat" 2>/dev/null | cut -d' ' -f2 || true)"
  done
  echo "${pids#,}"
}
UX_PREVIEW_WATCH_PID="$(ancestry)" node tools/ux-preview-server.mjs "$out/wwwroot" "$port" &
server=$!
trap 'kill "$server" 2>/dev/null || true' EXIT
trap 'exit 130' INT
trap 'exit 143' TERM HUP
wait "$server"
