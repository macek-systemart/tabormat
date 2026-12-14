#!/usr/bin/env bash
# Test tools/release-info.sh v dočasném repozitáři: které značky image vydání dostane (opravné vydání starší řady, nová hlavní verze,
# předběžné vydání, řada 1.10 proti 1.1), odmítnuté tagy a poznámky z CHANGELOG.md.
#   bash tools/test-release-info.sh
set -euo pipefail

script="$(cd "$(dirname "$0")" && pwd)/release-info.sh"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
cd "$work"
git init -q
git -c user.name=test -c user.email=test@example.test commit -q --allow-empty -m init

failures=0
check() {
    local name=$1 expected=$2 actual=$3
    if [[ $actual == "$expected" ]]; then
        printf 'OK   %s\n' "$name"
    else
        printf 'CHYBA %s\n  čekáno: %s\n  dostáno: %s\n' "$name" "$expected" "$actual"
        failures=$((failures + 1))
    fi
}
# Image tags and the latest flag of a tag, on one line.
tags_of() {
    local out
    out="$(bash "$script" tags "$1")"
    printf '%s latest=%s prerelease=%s' \
        "$(sed -n 's/^image_tags=//p' <<<"$out")" "$(sed -n 's/^latest=//p' <<<"$out")" "$(sed -n 's/^prerelease=//p' <<<"$out")"
}
fails() { if bash "$script" "$@" >/dev/null 2>&1; then echo "prošlo"; else echo "selhalo"; fi; }

git tag v1.0.0
check "první vydání" "1.0.0 1.0 1 latest latest=true prerelease=false" "$(tags_of v1.0.0)"
git tag v1.0.1
git tag v1.1.0
check "nejvyšší verze" "1.1.0 1.1 1 latest latest=true prerelease=false" "$(tags_of v1.1.0)"
check "starší opravné vydání po novější řadě" "1.0.1 1.0 latest=false prerelease=false" "$(tags_of v1.0.1)"
git tag v2.0.0-rc.1
check "předběžné vydání jen vlastní značku" "2.0.0-rc.1 latest=false prerelease=true" "$(tags_of v2.0.0-rc.1)"
check "předběžné vydání nehýbe latest" "1.1.0 1.1 1 latest latest=true prerelease=false" "$(tags_of v1.1.0)"
git tag v2.0.0
check "nová hlavní verze" "2.0.0 2.0 2 latest latest=true prerelease=false" "$(tags_of v2.0.0)"
git tag v1.1.1
check "oprava 1.x po 2.0" "1.1.1 1.1 1 latest=false prerelease=false" "$(tags_of v1.1.1)"
git tag v1.10.0
check "řada 1.10 je novější než 1.1" "1.10.0 1.10 1 latest=false prerelease=false" "$(tags_of v1.10.0)"
check "1.1.1 už není nejvyšší v 1" "1.1.1 1.1 latest=false prerelease=false" "$(tags_of v1.1.1)"

for bad in v1.2 1.2.3 v1.0.0-beta.1 v01.0.0 v1.0.0-rc.01 "v1.0.0 ; x"; do
    check "odmítnutý tag '$bad'" "selhalo" "$(fails tags "$bad")"
done
check "tag, který v repozitáři není" "selhalo" "$(fails tags v9.9.9)"

cat > CHANGELOG.md <<'MD'
# Changelog

## [Unreleased]

- Rozpracováno.

## [1.1.0] - 2026-12-20

### Přidáno

- Funkce A.

## [1.0.0] - 2026-12-01

- První vydání.
MD
check "poznámky stabilní verze" $'### Přidáno\n\n- Funkce A.' "$(bash "$script" notes 1.1.0)"
check "poznámky poslední sekce" "- První vydání." "$(bash "$script" notes 1.0.0)"
check "předběžná verze bez sekce bere Unreleased" "- Rozpracováno." "$(bash "$script" notes 2.0.0-rc.1)"
check "stabilní verze bez sekce" "selhalo" "$(fails notes 1.2.0)"
check "chybějící CHANGELOG" "selhalo" "$(fails notes 1.0.0 neni.md)"

if ((failures > 0)); then
    printf '%d kontrol selhalo\n' "$failures"
    exit 1
fi
echo "release-info.sh: vše v pořádku"
