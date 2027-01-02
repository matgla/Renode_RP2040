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

rescue
ocd -c init -c halt -c 'mww 0x20020000 0 128' -c "load_image $ELF" -c 'mww 0xe000ed94 0' \
    -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' -c 'reg pc 0x20010000' -c resume -c 'sleep 8000' \
    -c halt -c 'mdw 0x20020000 90' -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'

# Q7: which resets the timer survives. It is started from LPOSC at 0x12340000, with an alarm in the far future
start_timer() {
  echo "== $1"
  rescue
  ocd -c init -c halt -c 'mww 0x40100088 0x5afe0000' -c 'mww 0x40100064 0x5afe0000' -c 'mww 0x40100068 0x5afe1234' \
      -c 'mww 0x4010006c 0x5afe0000' -c 'mww 0x4010007c 0x5afe0001' -c 'mww 0x401000e4 2' -c 'mww 0x40100088 0x5afe0112' \
      -c 'sleep 100' "${@:2}" -c exit | grep -E 'rror|ailed'
  sleep 1
}
show() {
  # SET_TIME_31TO16, READ_TIME_UPPER, READ_TIME_LOWER, ALARM_TIME_47TO32, TIMER, INTE, CHIP_RESET
  ocd -c init -c halt -c 'mdw 0x40100068' -c 'mdw 0x40100070 2' -c 'mdw 0x4010007c' -c 'mdw 0x40100088' \
      -c 'mdw 0x401000e4' -c 'mdw 0x4010002c' -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'
}
# The watchdog starts the program in flash. PSM WDSEL, then POWMAN WDSEL
watchdog() {
  start_timer "$1" -c "mww 0x40100030 [expr {0x5afe0000 | $3}]" -c "mww 0x40018008 $2" -c 'mww 0x40108034 12' \
      -c 'mww 0x40108030 1' -c 'mww 0x400d8004 200000' -c 'mww 0x400d8000 0x40000000' -c resume
  show
}
start_timer 'no reset'
show
start_timer 'rescue'
rescue
show
watchdog 'watchdog, no level' 0x01fffff3 0
watchdog 'watchdog, RESET_PSM' 0x01ffffff 0x1000
watchdog 'watchdog, RESET_SWCORE' 0x01ffffff 0x0100
watchdog 'watchdog, RESET_POWMAN' 0x01ffffff 0x0010
watchdog 'watchdog, RESET_POWMAN_ASYNC' 0x01ffffff 0x0001
