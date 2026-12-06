#!/bin/sh
# Builds this mod. Identical in every mod: the name comes from mod/<Name>.mod, version and dependencies from mod/meitou.json.
#
#   ./build.sh [dev]      Build and install into the game's mods folder, enabled in data/mods.cfg (dependencies too).
#   ./build.sh release    Build, run the tests and write a distributable zip into dist/. Failing tests stop it.
#   ./build.sh build      Build only.
#   ./build.sh test       Build and run the tests (tests/<Name>.Tests, when the mod has them).
#
# Environment:
#   KENSHI_PATH     Kenshi install (default: $HOME/Games/Kenshi)
#   MEITOU_REPO     MeitouClient checkout (default: ../MeitouClient)
#   MEITOU_GAME_DIR folder holding the game's Release assemblies (default: $MEITOU_REPO/src/Meitou.Game/bin/Release/net11.0)
#
# Dependencies are looked up by id among the sibling folders and built first.
set -eu

ROOT=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
MODE=${1:-dev}
case "$MODE" in
    dev|release|build|test) ;;
    *) echo "usage: $0 [dev|release|build|test]" >&2; exit 2 ;;
esac

set -- "$ROOT"/mod/*.mod
[ $# -eq 1 ] && [ -f "$1" ] || { echo "error: expected exactly one .mod file in $ROOT/mod" >&2; exit 1; }
MOD_NAME=$(basename "$1" .mod)

# meitou.json without its comment lines, on one line.
manifest() { sed 's|^[[:space:]]*//.*||' "$1" | tr '\n' ' '; }
# A top-level text field: the lists are left out (a dependency's object has an id and a version of its own).
field() { manifest "$1" | sed 's/\[[^]]*\]//g' | sed -n "s/.*\"$2\"[[:space:]]*:[[:space:]]*\"\([^\"]*\)\".*/\1/p"; }

MOD_VERSION=$(field "$ROOT/mod/meitou.json" version)
MOD_VERSION=${MOD_VERSION:-0.0.0}
# A dependency is an id, or an object naming one ({ "id": "...", "version": "..." }).
DEPENDENCIES=$(manifest "$ROOT/mod/meitou.json" | sed -n 's/.*"dependencies"[[:space:]]*:[[:space:]]*\[\([^]]*\)\].*/\1/p' \
    | sed 's/{[^}]*"id"[[:space:]]*:[[:space:]]*"\([^"]*\)"[^}]*}/"\1"/g' | tr -d '"' | tr ',' ' ')

KENSHI_PATH=${KENSHI_PATH:-$HOME/Games/Kenshi}
MEITOU_REPO=${MEITOU_REPO:-$ROOT/../MeitouClient}
MEITOU_GAME_DIR=${MEITOU_GAME_DIR:-$MEITOU_REPO/src/Meitou.Game/bin/Release/net11.0}
export KENSHI_PATH MEITOU_REPO MEITOU_GAME_DIR

# The SDK the game builds with (installed by dotnet-install).
DOTNET_ROOT=${DOTNET_ROOT:-$HOME/.dotnet}
if [ -x "$DOTNET_ROOT/dotnet" ]; then
    PATH="$DOTNET_ROOT:$PATH"
    export DOTNET_ROOT PATH
fi

if [ ! -f "$MEITOU_GAME_DIR/MeitouClient.dll" ]; then
    echo "error: game assemblies not found in $MEITOU_GAME_DIR" >&2
    echo "       run 'meitou' once to build the game, or set MEITOU_GAME_DIR." >&2
    exit 1
fi

CFG="$KENSHI_PATH/data/mods.cfg"
for id in $DEPENDENCIES; do
    dep=
    for json in "$ROOT"/../*/mod/meitou.json; do
        if [ "$(field "$json" id)" = "$id" ]; then dep=$(dirname "$(dirname "$json")"); break; fi
    done
    [ -n "$dep" ] || { echo "error: dependency '$id' not found next to $ROOT" >&2; exit 1; }
    if [ "$MODE" = dev ]; then "$dep/build.sh" dev; else "$dep/build.sh" build; fi
done

echo "==> building $MOD_NAME $MOD_VERSION"
# From the mod's folder, where global.json selects the SDK.
(cd "$ROOT" && dotnet build "src/$MOD_NAME/$MOD_NAME.csproj" -c Release --nologo -v q -p:Version="$MOD_VERSION")

OUT="$ROOT/src/$MOD_NAME/bin/Release/net11.0"
if [ ! -f "$OUT/$MOD_NAME.dll" ]; then
    echo "error: build did not produce $OUT/$MOD_NAME.dll" >&2
    exit 1
fi

# Runs the mod's tests, when it has them. A failing test fails the script.
run_tests() {
    tests="tests/$MOD_NAME.Tests/$MOD_NAME.Tests.csproj"
    if [ ! -f "$ROOT/$tests" ]; then
        echo "==> no tests ($tests)"
        return 0
    fi
    echo "==> testing $MOD_NAME"
    (cd "$ROOT" && dotnet test "$tests" -c Release --nologo -v q)
}

# Copies the mod's data files and the built assembly into <dest>.
stage() {
    dest=$1
    mkdir -p "$dest"
    rsync -a --delete --exclude=.DS_Store "$ROOT/mod/" "$dest/"
    cp "$OUT/$MOD_NAME.dll" "$dest/"
    if [ "$MODE" = dev ] && [ -f "$OUT/$MOD_NAME.pdb" ]; then
        cp "$OUT/$MOD_NAME.pdb" "$dest/"
    fi
}

case "$MODE" in
dev)
    DEST="$KENSHI_PATH/mods/$MOD_NAME"
    echo "==> installing to $DEST"
    stage "$DEST"

    mkdir -p "$KENSHI_PATH/data"
    touch "$CFG"
    if grep -qxF "$MOD_NAME.mod" "$CFG"; then
        echo "    already enabled in $CFG"
    else
        # A last line without a newline would otherwise swallow the new entry.
        if [ -s "$CFG" ] && [ "$(tail -c 1 "$CFG" | wc -l)" -eq 0 ]; then
            printf '\n' >> "$CFG"
        fi
        printf '%s.mod\n' "$MOD_NAME" >> "$CFG"
        echo "    enabled in $CFG"
    fi
    echo "==> done"
    ;;
test)
    run_tests
    ;;
release)
    run_tests
    DIST="$ROOT/dist"
    ARTIFACT="$DIST/$MOD_NAME-$MOD_VERSION.zip"
    mkdir -p "$DIST"
    STAGE=$(mktemp -d "${TMPDIR:-/tmp}/$MOD_NAME.XXXXXX")
    trap 'rm -rf "$STAGE"' EXIT INT TERM
    echo "==> packaging"
    stage "$STAGE/$MOD_NAME"
    rm -f "$ARTIFACT"
    ( cd "$STAGE" && zip -rq "$ARTIFACT" "$MOD_NAME" )
    echo "==> $ARTIFACT"
    ;;
esac
