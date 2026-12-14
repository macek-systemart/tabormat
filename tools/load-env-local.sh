#!/usr/bin/env bash
# Načte KEY=VALUE řádky z .env.local (gitignored) do aktuálního shellu. Nikdy nevypisuje hodnoty.
# Použití:  source tools/load-env-local.sh   (source, ne spuštění; ve STEJNÉM volání jako příkaz, který proměnné potřebuje)
# Je-li .NET SDK jen v ~/.dotnet (bez dotnet v PATH), doplní ho do PATH.
_envfile="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/.env.local"
if [ ! -f "$_envfile" ]; then
  echo "⚠ .env.local nenalezen ($_envfile) — volitelné proměnné nástrojů se nenačtou." >&2
else
  _count=0; _keys=""
  while IFS= read -r _line || [ -n "$_line" ]; do
    _line="${_line%$'\r'}"
    case "$_line" in ''|'#'*) continue ;; esac
    case "$_line" in *=*) ;; *) continue ;; esac
    _key="${_line%%=*}"; _val="${_line#*=}"
    _key="$(echo "$_key" | xargs)"; _val="$(echo "$_val" | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')"
    export "$_key=$_val"; _count=$((_count + 1)); _keys="$_keys $_key"
  done < "$_envfile"
  echo "Načteno $_count proměnných z .env.local:$_keys"
  unset _line _key _val _count _keys
fi
unset _envfile
if [ -d "$HOME/.dotnet" ] && ! command -v dotnet >/dev/null 2>&1; then
  export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$PATH:$HOME/.dotnet:$HOME/.dotnet/tools"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 TZ="${TZ:-Europe/Prague}" PYTHONIOENCODING=utf-8
