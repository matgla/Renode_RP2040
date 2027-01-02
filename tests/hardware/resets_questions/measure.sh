#!/bin/bash
# Usage: measure.sh ram.elf
# RP2350 with a CMSIS-DAP probe. The program is in SRAM, the flash is not changed. Every case starts after a rescue reset,
# the program in flash is started again at the end.
ELF=${1:?usage: measure.sh ram.elf}

rescue() { timeout 15 openocd -f interface/cmsis-dap.cfg -f target/rp2350-rescue.cfg -c 'adapter speed 5000' -c init -c exit >/dev/null 2>&1; sleep 0.3; }
ocd() {
  timeout 4 openocd -c 'set USE_CORE 0' -c 'gdb_port disabled' -c 'tcl_port disabled' -c 'telnet_port disabled' \
      -f interface/cmsis-dap.cfg -f target/rp2350.cfg -c 'adapter speed 5000' "$@" 2>&1
}
restore() { rescue; ocd -c init -c 'reset run' -c exit >/dev/null; echo "restore rc=$?"; }
trap restore EXIT

run_case() {
  echo "== case $1"
  rescue
  ocd -c init -c halt -c "load_image $ELF" \
      -c 'mww 0x20020000 0xdeadbeef 271' -c "mww 0x20028000 $1" \
      -c 'mww 0xe000ed94 0' -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' \
      -c 'reg pc 0x20010000' -c resume -c "sleep $2" -c halt -c 'reg pc' \
      -c 'mdw 0x20020000 271' -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'
}

for case in 0 1 2 3 4 6 7 8 9 10 12 13 14 15 16; do
  run_case $case 800
done

# Q3: an access to a block in reset can stop the bus, then the debugger does not get the results either
for case in {20..30} {40..50}; do
  run_case $case 50
done

# The reboot ends the debugger session, a new one reads the results
echo '== case 5'
rescue
ocd -c init -c halt -c "load_image $ELF" \
    -c 'mww 0x20020000 0xdeadbeef 271' -c 'mww 0x20028000 5' \
    -c 'mww 0xe000ed94 0' -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' \
    -c 'reg pc 0x20010000' -c resume -c exit >/dev/null
sleep 0.5
ocd -c init -c halt -c 'mdw 0x20020000 271' -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'
