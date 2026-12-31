#!/bin/bash
# Usage: measure.sh ram.elf
# RP2350 with a CMSIS-DAP probe. The program is in SRAM, the flash is not changed. The program in
# flash is started again at the end.
ELF=${1:?usage: measure.sh ram.elf}
D=$(cd "$(dirname "$0")" && pwd)

rescue() { openocd -f interface/cmsis-dap.cfg -f target/rp2350-rescue.cfg -c 'adapter speed 5000' -c init -c exit >/dev/null 2>&1; sleep 0.3; }
ocd() {
  timeout 20 openocd -c 'set USE_CORE 0' -c 'gdb_port disabled' -c 'tcl_port disabled' -c 'telnet_port disabled' \
      -f interface/cmsis-dap.cfg -f target/rp2350.cfg -c 'adapter speed 5000' "$@" 2>&1
}
restore() { rescue; ocd -c init -c 'reset run' -c exit >/dev/null; echo "restore rc=$?"; }
trap restore EXIT

# The memory access port works also when the core is held in reset
read_registers() {
  timeout 10 openocd -c 'set AP 0x2000' -f interface/cmsis-dap.cfg -f "$D/memap.cfg" -c 'adapter speed 5000' -c init \
      "$@" -c exit 2>&1 | grep -E '^0x[0-9a-f]+:|rror'
}

one() {
  echo "== $1 (PSM WDSEL $2, POWMAN WDSEL $3, start $4)"
  rescue
  ocd -c init -c halt -c 'mww 0x20020000 0 16' -c "load_image $ELF" \
      -c "mww 0x20020040 $2" -c "mww 0x20020044 $3" -c "mww 0x20020048 $4" -c 'mww 0xe000ed94 0' \
      -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' -c 'reg pc 0x20010000' -c resume -c exit | grep -E 'rror|ailed'
  sleep 1.2
  echo ' struct results'
  read_registers -c 'mdw 0x20020000 12'
  echo ' POWMAN CHIP_RESET, WDSEL; SCRATCH0-7, BOOT0-3; PSM; WATCHDOG'
  read_registers -c 'mdw 0x4010002c 2' -c 'mdw 0x401000b0 12' -c 'mdw 0x40018000 4' -c 'mdw 0x400d8000 11'
}

one 'as the SDK'                 0x01fffff3 0      2
one 'as the SDK, TRIGGER'        0x01fffff3 0      1
one 'only processors, no ticks'  0x01800000 0      0
one 'RESET_POWMAN, PSM below CLOCKS' 0x01ffffc0 0x0010 2
one 'RESET_PSM'                  0x01ffffff 0x1000 2
one 'RESET_SWCORE'               0x01ffffff 0x0100 2
one 'RESET_POWMAN'               0x01ffffff 0x0010 2
one 'RESET_POWMAN_ASYNC'         0x01ffffff 0x0001 2
