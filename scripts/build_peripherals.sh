#!/bin/bash

# Build emulation/bin/Release/Peripherals.dll
# Usage: ./scripts/build_peripherals.sh

set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"

# Only one script may use this checkout at a time, see repo_lock.py
if ! [ "${RENODE_RP2040_LOCK_HELD:-}" -ef "$REPO_DIR" ]; then
    exec python3 "$SCRIPT_DIR/repo_lock.py" -- "$BASH" "$SCRIPT_DIR/$(basename "${BASH_SOURCE[0]}")" "$@"
fi
cd "$REPO_DIR"

echo "Building RP2040 peripherals DLL"
# Derive RenodePath from the renode on PATH unless set explicitly.
# Portable packages keep assemblies next to the launcher, others in bin/.
if [ -z "${RenodePath:-}" ] && command -v renode &> /dev/null; then
    RENODE_DIR="$(dirname "$(readlink -f "$(command -v renode)")")"
    if [ -f "$RENODE_DIR/bin/Infrastructure.dll" ]; then
        export RenodePath="$RENODE_DIR/bin"
    else
        export RenodePath="$RENODE_DIR"
    fi
    echo "Using RenodePath=$RenodePath"
fi
dotnet build ./emulation/Peripherals.csproj -c Release
