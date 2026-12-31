#!/bin/bash
# Usage: measure.sh
# RP2350 with a CMSIS-DAP probe. The program is in SRAM, the flash is not changed. The program in
# flash is started again at the end.
set -euo pipefail
D=$(cd "$(dirname "$0")" && pwd)
T=$(mktemp -d)

rescue() { timeout 10 openocd -f interface/cmsis-dap.cfg -f target/rp2350-rescue.cfg -c 'adapter speed 5000' -c init -c exit >/dev/null 2>&1; sleep 0.3; }
ocd() {
  timeout 20 openocd -c 'set USE_CORE 0' -c 'gdb_port disabled' -c 'tcl_port disabled' -c 'telnet_port disabled' \
      -f interface/cmsis-dap.cfg -f target/rp2350.cfg -c 'adapter speed 5000' "$@" 2>&1
}
restore() { rm -rf "$T"; rescue && ocd -c init -c 'reset run' -c exit >/dev/null || echo 'The board was not restarted'; }

arm-none-eabi-gcc -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding -nostdlib -T "$D/ram.ld" \
    "$D/main_ram.c" "$D/dma_questions.c" -o "$T/ram.elf"
rescue || { rm -rf "$T"; echo 'No RP2350 found by OpenOCD'; exit 1; }
trap restore EXIT
R=0x$(arm-none-eabi-nm "$T/ram.elf" | awk '$3 == "ram_results" {print $1}')
ocd -c init -c halt -c "mww $R 0" -c "load_image $T/ram.elf" -c 'mww 0xe000ed94 0' -c 'reg msplim_s 0' \
    -c 'reg xpsr 0x01000000' -c 'reg pc 0x20010000' -c resume -c 'sleep 500' -c halt -c "mdw $R 82" -c exit > "$T/log"
python3 -I - "$T/log" <<'P'
import re, sys
log = open(sys.argv[1]).read()
words = [int(w, 16) for line in re.findall(r"^0x[0-9a-f]+: (.*)$", log, re.M) for w in line.split()]
if len(words) != 82 or words[0] != 0x600dd00d:
    sys.exit("The program has not finished:\n" + log)
print(f"CPUID 0x{words[1]:08x}")
flags = [("INTR", 1), ("INTS0", 1), ("READ_ERROR", 1 << 30), ("WRITE_ERROR", 1 << 29)]
writes = ["write 0", "write flag", "XOR flag", "SET flag", "CLEAR flag", "XOR other", "SET other", "CLEAR other", "write bit 31", "write rest"]
for f, (name, bit) in enumerate(flags):
    for w, write in enumerate(writes):
        before, after = words[2 + 2 * (10 * f + w):][:2]
        result = "NOT SET BEFORE" if not before & bit else "kept" if after & bit else "cleared"
        print(f"{name:12} {write:12} 0x{before:08x} -> 0x{after:08x}  {result}")
P
