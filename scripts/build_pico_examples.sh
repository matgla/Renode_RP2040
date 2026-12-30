#!/bin/bash
set -euo pipefail

START="$(pwd)"
SCRIPT_DIR="$(cd -- "$( dirname -- "${BASH_SOURCE[0]}" )" &> /dev/null && pwd)"
REPO_DIR="$(cd -- "$SCRIPT_DIR/.." && pwd)"
TESTS_DIR="$REPO_DIR/tests"

# Only one script may use this checkout at a time, see repo_lock.py
if ! [ "${RENODE_RP2040_LOCK_HELD:-}" -ef "$REPO_DIR" ]; then
    exec python3 "$SCRIPT_DIR/repo_lock.py" -- "$BASH" "$SCRIPT_DIR/$(basename "${BASH_SOURCE[0]}")" "$@"
fi

PICO_EXAMPLES_DIR="$TESTS_DIR/pico-examples"
# Usage: build_pico_examples.sh [board], board defaults to pico (RP2040).
# pico builds into pico-examples/build, other boards into pico-examples/build_<board>.
BOARD="${1:-pico}"
if [ "$BOARD" = "pico" ]; then
    BUILD_DIR="$PICO_EXAMPLES_DIR/build"
else
    BUILD_DIR="$PICO_EXAMPLES_DIR/build_$BOARD"
fi
PATCHES_DIR="$TESTS_DIR/pico_examples_patches"
REVISION_FILE="$TESTS_DIR/pico_examples_revision"
PATCHES_MARKER="$PICO_EXAMPLES_DIR/.git/renode-patches"
CACHE_ROOT="${PICO_EXAMPLES_CACHE_DIR:-$REPO_DIR/tmp/pico-examples-cache}"
FORCE_REBUILD="${PICO_EXAMPLES_FORCE_REBUILD:-0}"

cleanup() {
    cd "$START"
}

recover_interrupted_git_am() {
    if [ ! -d .git/rebase-apply ] && [ ! -d .git/rebase-merge ]; then
        return 0
    fi

    echo "Found interrupted git am state; recovering before applying patches..."
    git am --abort 2>/dev/null || true

    if [ -d .git/rebase-apply ] || [ -d .git/rebase-merge ]; then
        echo "Removing stale git am metadata from pico-examples checkout"
        rm -rf .git/rebase-apply .git/rebase-merge
    fi
}

compute_cache_key() {
    {
        printf 'revision=%s\n' "$revision"
        printf 'board=%s\n' "$BOARD"
        if compgen -G "$PATCHES_DIR/*.patch" > /dev/null; then
            for patch in "$PATCHES_DIR"/*.patch; do
                printf 'patch=%s %s\n' "$(basename "$patch")" "$(sha256sum "$patch" | awk '{print $1}')"
            done
        fi
    } | sha256sum | awk '{print $1}'
}

compute_patches_key() {
    {
        printf 'revision=%s\n' "$revision"
        if compgen -G "$PATCHES_DIR/*.patch" > /dev/null; then
            cat "$PATCHES_DIR"/*.patch
        fi
    } | sha256sum | awk '{print $1}'
}

# PATCHES_MARKER holds the key of applied patches and the commit they ended at
patches_applied() {
    local key commit

    [ -f "$PATCHES_MARKER" ] || return 1
    read -r key commit < "$PATCHES_MARKER" || return 1
    [ "$key" = "$(compute_patches_key)" ] && git merge-base --is-ancestor "$commit" HEAD 2>/dev/null
}

# Reset the clone to $revision and apply all patches, without losing local work
apply_patches() {
    local key commit="" backup="" patch

    if ! git diff --quiet HEAD --; then
        echo "ERROR: patches have to be applied again, but $PICO_EXAMPLES_DIR has uncommitted changes:"
        git status --short --untracked-files=no
        echo "Commit, stash or discard them and run this script again."
        exit 1
    fi

    git fetch origin 2>/dev/null || true

    # Keep commits that this script did not create
    if [ -f "$PATCHES_MARKER" ]; then
        read -r key commit < "$PATCHES_MARKER" || true
    fi
    if [ "$(git rev-parse HEAD)" != "$commit" ] && ! git merge-base --is-ancestor HEAD "$revision" 2>/dev/null; then
        backup="renode-backup-$(git rev-parse --short HEAD)"
        git branch -f "$backup" HEAD
    fi

    echo "Resetting pico-examples to revision $revision and applying patches..."
    rm -f "$PATCHES_MARKER"
    git reset --hard "$revision"

    for patch in "$PATCHES_DIR"/*.patch; do
        if [ -f "$patch" ]; then
            echo "Applying patch: $patch"
            git am --ignore-space-change --ignore-whitespace < "$patch"
        fi
    done

    printf '%s %s\n' "$(compute_patches_key)" "$(git rev-parse HEAD)" > "$PATCHES_MARKER"

    if [ -n "$backup" ]; then
        if git diff --quiet "$backup" HEAD --; then
            # The same content, nothing to keep
            git branch -q -D "$backup"
        else
            echo "Previous commits of pico-examples are kept in branch $backup"
        fi
    fi

    # Force reconfigure after patches change source.
    rm -f "$PICO_EXAMPLES_DIR"/build*/build.ninja
}

build_outputs_present() {
    find "$BUILD_DIR" -type f \( -name '*.elf' -o -name '*.uf2' -o -name '*.bin' \) -print -quit | grep -q .
}

build_marker_matches() {
    [ -f "$BUILD_DIR/.renode-cache-key" ] && [ "$(cat "$BUILD_DIR/.renode-cache-key")" = "$CACHE_KEY" ]
}

write_build_marker() {
    printf '%s\n' "$CACHE_KEY" > "$BUILD_DIR/.renode-cache-key"
}

restore_cached_build() {
    if [ ! -d "$CACHE_DIR" ]; then
        return 1
    fi

    echo "Restoring pico-examples build from cache: $CACHE_DIR"
    rm -rf "$BUILD_DIR"
    mkdir -p "$BUILD_DIR"
    cp -a "$CACHE_DIR/." "$BUILD_DIR/"
}

save_cached_build() {
    local temp_dir

    mkdir -p "$CACHE_ROOT"
    temp_dir="$(mktemp -d "$CACHE_ROOT/.tmp.XXXXXX")"
    cp -a "$BUILD_DIR/." "$temp_dir/"
    rm -rf "$CACHE_DIR"
    mv "$temp_dir" "$CACHE_DIR"
}

trap cleanup EXIT

echo "Using script directory: $SCRIPT_DIR"

revision="$(cat "$REVISION_FILE")"
CACHE_KEY="$(compute_cache_key)"
CACHE_DIR="$CACHE_ROOT/$CACHE_KEY"

echo "Using Pico Examples revision: $revision, board: $BOARD"
echo "Using pico-examples cache key: $CACHE_KEY"

cd "$TESTS_DIR"

# Clone pico-examples if not present
if [ ! -d "$PICO_EXAMPLES_DIR" ]; then
    echo "Cloning pico-examples repository..."
    git clone https://github.com/raspberrypi/pico-examples.git "$PICO_EXAMPLES_DIR"
fi

cd "$PICO_EXAMPLES_DIR"

recover_interrupted_git_am

# Ensure we're at the correct revision with patches applied. Local commits on top are kept.
if [ -d .git ]; then
    if patches_applied; then
        echo "Patches already applied"
    else
        apply_patches
    fi
fi

if [ "$FORCE_REBUILD" != "1" ]; then
    if build_marker_matches && build_outputs_present; then
        echo "Existing pico-examples build matches cache key; skipping rebuild"
        echo "Build completed successfully"
        exit 0
    fi

    if restore_cached_build && build_marker_matches && build_outputs_present; then
        echo "Restored pico-examples build from cache"
        echo "Build completed successfully"
        exit 0
    fi

    echo "No reusable pico-examples build found for cache key $CACHE_KEY"
else
    echo "Forcing pico-examples rebuild (PICO_EXAMPLES_FORCE_REBUILD=1)"
fi

mkdir -p "$BUILD_DIR"
cd "$BUILD_DIR"

if [ ! -f build.ninja ]; then
    echo "Configuring pico-examples build..."
    EXTRA_CMAKE_ARGS=()
    if [ "$BOARD" != "pico" ]; then
        # pico-examples imports pico-sdk master, whose pico_encrypt_binary no longer
        # matches bootloaders/encrypted from the pinned examples revision (RP2350 only).
        # Without Mbed TLS that example is skipped.
        EXTRA_CMAKE_ARGS+=(-DPICO_MBEDTLS_PATH="$BUILD_DIR/no-mbedtls")
    fi
    PICO_SDK_FETCH_FROM_GIT=1 cmake .. -GNinja -DCMAKE_BUILD_TYPE=Release -DPICO_BOARD="$BOARD" "${EXTRA_CMAKE_ARGS[@]}"
fi

echo "Building pico-examples (incremental)..."
cmake --build . --parallel

write_build_marker
save_cached_build

echo "Saved pico-examples build to cache: $CACHE_DIR"
echo "Build completed successfully"
