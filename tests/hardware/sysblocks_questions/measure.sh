#!/bin/bash
# Usage: measure.sh ram.elf
# RP2350 with a CMSIS-DAP probe. The program is in SRAM, the flash is not changed. Every case starts after a rescue reset,
# the program in flash is started again at the end.
ELF=${1:?usage: measure.sh ram.elf}

rescue() { timeout 15 openocd -f interface/cmsis-dap.cfg -f target/rp2350-rescue.cfg -c 'adapter speed 5000' -c init -c exit >/dev/null 2>&1; sleep 0.3; }
ocd_core() {
  local core=$1
  shift
  timeout 20 openocd -c "set USE_CORE $core" -c 'gdb_port disabled' -c 'tcl_port disabled' -c 'telnet_port disabled' \
      -f interface/cmsis-dap.cfg -f target/rp2350.cfg -c 'adapter speed 5000' "$@" 2>&1
}
ocd() { ocd_core 0 "$@"; }
restore() { rescue; ocd -c init -c 'reset run' -c exit >/dev/null; echo "restore rc=$?"; }
trap restore EXIT

run_case() {
  echo "== case $1"
  rescue
  ocd -c init -c halt -c "load_image $ELF" \
      -c 'mww 0x20020000 0xdeadbeef 1395' -c "mww 0x20028000 $1" \
      -c 'mww 0xe000ed94 0' -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' \
      -c 'reg pc 0x20010000' -c resume -c "sleep $2" -c halt \
      -c 'mdw 0x20020000 1395' -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'
}

for case in 0 1 3 4 5 6; do
  run_case $case 800
done
run_case 2 4000

# Q3: PROC_CONFIG while the debugger halts one core. SYSCFG is released from reset by the program of case 5
run_case 5 200 >/dev/null
echo '== debugger halts core 0'
ocd -c init -c halt -c 'mdw 0x40008000' -c resume -c exit | grep -E '^0x[0-9a-f]+:'
echo '== debugger halts no core'
ocd -c init -c 'mdw 0x40008000' -c exit | grep -E '^0x[0-9a-f]+:'
echo '== debugger halts both cores'
ocd_core SMP -c init -c halt -c 'mdw 0x40008000' -c resume -c exit | grep -E '^0x[0-9a-f]+:'
