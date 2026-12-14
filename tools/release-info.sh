#!/usr/bin/env bash
# Údaje vydání pro workflow release.yml (a pro ruční kontrolu před vydáním).
#   bash tools/release-info.sh tags <tag>          — z tagu v1.2.3 nebo v1.2.3-rc.4 vypíše řádky klíč=hodnota pro $GITHUB_OUTPUT:
#                                                     version, prerelease (true/false), latest (true/false) a image_tags (oddělené mezerou)
#   bash tools/release-info.sh notes <verze> [soubor] — sekce verze z CHANGELOG.md (formát Keep a Changelog: „## [1.2.3] - 2026-12-20“);
#                                                     předběžná verze bez vlastní sekce vezme „## [Unreleased]“
#
# Značky image: stabilní verze dostane x.y.z vždy, x.y jen jako nejvyšší stabilní ve své řadě x.y, x jen jako nejvyšší stabilní ve své hlavní
# verzi a latest jen jako nejvyšší stabilní vůbec (opravné vydání starší řady tak značky novější řady neposune zpět). Předběžná verze
# (-rc.N) dostane jen svou značku x.y.z-rc.N a nikdy latest. Stabilní tagy se čtou z `git tag` (workflow potřebuje fetch-depth: 0).
set -euo pipefail

fail() { printf 'release-info: %s\n' "$*" >&2; exit 1; }
usage() { printf 'Použití: bash tools/release-info.sh tags <tag> | notes <verze> [CHANGELOG.md]\n' >&2; exit 2; }

readonly STABLE='^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$'
readonly RC='^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)-rc\.(0|[1-9][0-9]*)$'

# Highest stable version (without v) among the tags of the repository whose version starts with the prefix ("" = all, "1." = major 1, "1.2." = series 1.2).
highest_stable() {
    git tag --list 'v*' | { grep -E "$STABLE" || true; } | sed 's/^v//' | awk -v p="$1" 'p == "" || index($0, p) == 1' | sort -V | tail -n 1
}

tags() {
    local tag=$1 version major minor
    [[ $tag =~ $STABLE || $tag =~ $RC ]] || fail "tag $tag není ve tvaru vX.Y.Z ani vX.Y.Z-rc.N"
    git rev-parse --verify --quiet "refs/tags/$tag" >/dev/null || fail "tag $tag v repozitáři není (workflow potřebuje fetch-depth: 0)"
    if [[ $tag =~ $RC ]]; then
        version=${tag#v}
        printf 'version=%s\nprerelease=true\nlatest=false\nimage_tags=%s\n' "$version" "$version"
        return
    fi
    [[ $tag =~ $STABLE ]]
    version=${tag#v}
    major=${BASH_REMATCH[1]}
    minor=${BASH_REMATCH[2]}

    local image_tags=$version latest=false
    [[ $(highest_stable "$major.$minor.") == "$version" ]] && image_tags+=" $major.$minor"
    [[ $(highest_stable "$major.") == "$version" ]] && image_tags+=" $major"
    if [[ $(highest_stable "") == "$version" ]]; then
        image_tags+=" latest"
        latest=true
    fi
    printf 'version=%s\nprerelease=false\nlatest=%s\nimage_tags=%s\n' "$version" "$latest" "$image_tags"
}

# Lines after the heading of the section up to the next "## " heading, without the leading and trailing blank lines.
section() {
    local heading=$1 file=$2
    awk -v h="$heading" '
        index($0, "## ") == 1 { if (inside) exit; if (index($0, h) == 1) { inside = 1; next } }
        inside { print }
    ' "$file" | sed -e '/./,$!d' | tac | sed -e '/./,$!d' | tac
}

notes() {
    local version=$1 file=${2:-CHANGELOG.md} text
    [[ -f $file ]] || fail "chybí $file"
    [[ "v$version" =~ $STABLE || "v$version" =~ $RC ]] || fail "verze $version není X.Y.Z ani X.Y.Z-rc.N"
    text=$(section "## [$version]" "$file")
    if [[ -z $text && "v$version" =~ $RC ]]; then
        text=$(section "## [Unreleased]" "$file")
    fi
    [[ -n $text ]] || fail "$file nemá neprázdnou sekci ## [$version]"
    printf '%s\n' "$text"
}

[[ $# -ge 2 ]] || usage
case $1 in
    tags) [[ $# -eq 2 ]] || usage; tags "$2" ;;
    notes) [[ $# -le 3 ]] || usage; notes "$2" "${3:-CHANGELOG.md}" ;;
    *) usage ;;
esac
