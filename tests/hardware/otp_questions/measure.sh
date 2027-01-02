#!/bin/bash
# Usage: measure.sh ram.elf
# RP2350 with a CMSIS-DAP probe. The program is in SRAM, the flash and the OTP are not changed. The soft locks end with
# the rescue reset at the end, then the program in flash is started again.
ELF=${1:?usage: measure.sh ram.elf}

rescue() { openocd -f interface/cmsis-dap.cfg -f target/rp2350-rescue.cfg -c 'adapter speed 5000' -c init -c exit >/dev/null 2>&1; sleep 0.3; }
ocd() {
  timeout 40 openocd -c 'set USE_CORE 0' -c 'gdb_port disabled' -c 'tcl_port disabled' -c 'telnet_port disabled' \
      -f interface/cmsis-dap.cfg -f target/rp2350.cfg -c 'adapter speed 5000' "$@" 2>&1
}
restore() { rescue; ocd -c init -c 'reset run' -c exit >/dev/null; echo "restore rc=$?"; }
trap restore EXIT

rescue
ocd -c init -c halt -c 'mww 0x20020000 0 600' -c "load_image $ELF" -c 'mww 0xe000ed94 0' \
    -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' -c 'reg pc 0x20010000' -c resume -c 'sleep 2500' \
    -c halt -c 'mdw 0x20020000 480' -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'
