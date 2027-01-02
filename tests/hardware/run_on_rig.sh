#!/bin/bash
# Usage: RIG_HOST=address tests/hardware/run_on_rig.sh <name>_questions [board ...]
# Builds a measurement, runs it from SRAM on boards of the rig (default: a b) and decodes the results.
# See .claude/skills/hardware-measurements/SKILL.md. The flash of the boards is not changed.
set -euo pipefail

NAME=${1:?usage: run_on_rig.sh <name>_questions [board ...]}
shift
BOARDS=("$@")
[ ${#BOARDS[@]} -gt 0 ] || BOARDS=(a b)
: "${RIG_HOST:?set RIG_HOST to the address of the rig}"

ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
SOURCE="$ROOT/tests/hardware/$NAME"
OUT="$ROOT/output/hardware/$NAME"
SSH=(-o BatchMode=yes -o ConnectTimeout=6)
mkdir -p "$OUT"

cd "$SOURCE"
arm-none-eabi-gcc -Wall -Wextra -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding -nostdlib -T ram.ld \
    main_ram.c "$NAME.c" -lgcc -o "$OUT/ram.elf"

words=$((16#$(arm-none-eabi-nm -S "$OUT/ram.elf" | awk '$4 == "ram_results" { print $2 }') / 4))
if ! grep -q "mdw 0x20020000 $words'" measure.sh; then
    echo "measure.sh has to read $words words (mdw 0x20020000 $words)" >&2
    exit 1
fi

# The directory stays on the rig, /tmp is cleaned there by a reboot
remote=$(ssh "${SSH[@]}" "$RIG_HOST" "mktemp -d /tmp/$NAME.XXXXXX")
scp -q "${SSH[@]}" measure.sh "$OUT/ram.elf" "$RIG_HOST:$remote/"

first=
index=0
for board in "${BOARDS[@]}"; do
    index=$((index + 1))
    result="$OUT/run${index}_$board"
    ssh "${SSH[@]}" "$RIG_HOST" "~/.local/bin/yasos-board run --board $board --wait 600 --keeps-state \
        --what 'Renode $NAME, SRAM only' -- timeout 240 $remote/measure.sh $remote/ram.elf" > "$result.raw" 2>&1 || true
    python3 decode.py "$result.raw" > "$result.txt"
    echo "board $board: $(tail -1 "$result.txt"), $(grep restore "$result.raw" || echo 'NOT RESTORED'), $result.txt"
    if [ -z "$first" ]; then
        first="$result.txt"
    else
        echo "differences from run 1:"
        if cmp -s "$first" "$result.txt"; then
            echo "  none"
        else
            diff "$first" "$result.txt" | grep '^>' || true
        fi
    fi
done
