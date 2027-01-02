#!/bin/bash
# Usage: measure.sh ram.elf
# RP2350 with a CMSIS-DAP probe. The program is in SRAM, the flash is not changed. The program in
# flash is started again at the end.
ELF=${1:?usage: measure.sh ram.elf}

rescue() { openocd -f interface/cmsis-dap.cfg -f target/rp2350-rescue.cfg -c 'adapter speed 5000' -c init -c exit >/dev/null 2>&1; sleep 0.3; }
ocd() {
  timeout 60 openocd -c 'set USE_CORE 0' -c 'gdb_port disabled' -c 'tcl_port disabled' -c 'telnet_port disabled' \
      -f interface/cmsis-dap.cfg -f target/rp2350.cfg -c 'adapter speed 5000' "$@" 2>&1
}
restore() { rescue; ocd -c init -c 'reset run' -c exit >/dev/null; echo "restore rc=$?"; }
trap restore EXIT

# Q7: the counter of TIMER0 with core 0 halted, then running, see DEBUGGER_RESULTS
twice=(-c 'mdw 0x400b0028' -c 'sleep 100' -c 'mdw 0x400b0028')
debug=()
for pause in 0x7 0x6 0x5 0x2 0x4 0x1 0x0; do debug+=(-c "mww 0x400b002c $pause" "${twice[@]}"); done
debug+=(-c 'mww 0x400b002c 0x7' -c resume "${twice[@]}")

rescue
ocd -c init -c halt -c 'mww 0x20020000 0 256' -c "load_image $ELF" -c 'mww 0xe000ed94 0' \
    -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' -c 'reg pc 0x20010000' -c resume -c 'sleep 2000' \
    -c halt -c 'mdw 0x20020000 150' "${debug[@]}" \
    -c 'reset run' -c 'sleep 500' -c halt -c 'mdw 0x400e03f8 2' -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'
