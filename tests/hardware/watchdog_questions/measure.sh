#!/bin/bash
# Usage: measure.sh ram.elf
# RP2350 with a CMSIS-DAP probe. The program is in SRAM, the flash is not changed.
# Q2 is deliberately the last case. Q5 halts each core separately and reads CTRL directly.
ELF=${1:?usage: measure.sh ram.elf}

rescue() { timeout 15 openocd -f interface/cmsis-dap.cfg -f target/rp2350-rescue.cfg -c 'adapter speed 5000' -c init -c exit >/dev/null 2>&1; sleep 0.3; }
ocd() {
  timeout 60 openocd -c 'set USE_CORE 0' -c 'gdb_port disabled' -c 'tcl_port disabled' -c 'telnet_port disabled' \
      -f interface/cmsis-dap.cfg -f target/rp2350.cfg -c 'adapter speed 5000' "$@" 2>&1
}
ocd_dual() {
  timeout 60 openocd -c 'set USE_CORE both' -c 'gdb_port disabled' -c 'tcl_port disabled' -c 'telnet_port disabled' \
      -f interface/cmsis-dap.cfg -f target/rp2350.cfg -c 'adapter speed 5000' "$@" 2>&1
}
restore() { rescue; ocd -c init -c 'reset run' -c exit >/dev/null; echo "restore rc=$?"; }
trap restore EXIT

run_case() {
  label=$1
  id=$2
  delay=$3
  echo "== $label"
  rescue
  ocd -c init -c halt -c "load_image $ELF" \
      -c 'mww 0x20020000 0 18' -c "mww 0x20020100 $id" \
      -c 'mww 0xe000ed94 0' -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' \
      -c 'reg pc 0x20010000' -c resume -c "sleep $delay" -c halt -c 'reg pc' \
      -c 'mdw 0x20020000 18' -c exit | grep -E 'pc:|^0x[0-9a-f]+:|rror|ailed'
}

run_case 'Q1,Q3 struct watchdog_results' 0 1000

# A core executing an alias write to the write-only LOAD register faults on
# this board. Use the debugger for each alias write independently, then read
# both LOAD and CTRL. Each alias starts with the same plain LOAD value.
alias_case() {
  label=$1
  address=$2
  echo "== Q1 alias $label"
  rescue
  ocd -c init -c halt -c "load_image $ELF" \
      -c 'mww 0x20020000 0 18' -c 'mww 0x20020100 0' \
      -c 'mww 0xe000ed94 0' -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' \
      -c 'reg pc 0x20010000' -c resume -c 'sleep 200' -c halt \
      -c 'mww 0x400d8000 0' -c 'mww 0x40108030 0' -c 'mww 0x40108034 0' \
      -c 'mww 0x40018008 0' -c 'mww 0x40020004 0' -c 'mww 0x40100030 0x5afe0000' \
      -c 'mww 0x400d8004 0x123456' -c "mww $address 0x000f000" \
      -c 'mdw 0x400d8004 1' -c 'mdw 0x400d8000 1' \
      -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'
}
alias_case SET 0x400da004
alias_case XOR 0x400d9004
alias_case CLEAR 0x400db004

run_case 'Q4 trigger, PSM/RESETS WDSEL=0' 4 2000
run_case 'Q4 timeout, PSM/RESETS WDSEL=0' 5 2000

run_case 'Q4b TRIGGER and ENABLE, PSM/RESETS WDSEL=0' 7 2000
run_case 'Q4c TRIGGER without the tick, PSM/RESETS WDSEL=0' 8 2000

# Core 0 is halted and PAUSE_DBG0 stops TIME, then the debugger writes TRIGGER.
# Words: CTRL twice and REASON before it, CTRL, LOAD and REASON after it.
# The struct read by a new session tells if the vector ran (word 9, rebooted).
echo '== Q5b TRIGGER while TIME is paused by PAUSE_DBG0'
rescue
ocd -c init -c halt -c "load_image $ELF" \
    -c 'mww 0x20020000 0 18' -c 'mww 0x20020100 9' \
    -c 'mww 0xe000ed94 0' -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' \
    -c 'reg pc 0x20010000' -c resume -c 'sleep 200' -c halt \
    -c 'mdw 0x400d8000 1' -c 'sleep 100' -c 'mdw 0x400d8000 1' -c 'mdw 0x400d8008 1' \
    -c 'mww 0x400d8000 0x82000000' -c 'sleep 200' -c 'mdw 0x400d8000 3' \
    -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'
ocd -c init -c halt -c 'mdw 0x20020000 18' -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'

# Set up the watchdog on core 0 in a single-core session. Then attach both
# cores. The control has both cores running; each paused case halts only the
# core named by PAUSE_DBGn and leaves the other core running.
echo 'Q5 setup in a single-core session'
rescue
ocd -c init -c halt -c "load_image $ELF" \
    -c 'mww 0x20020000 0 18' -c 'mww 0x20020100 6' \
    -c 'mww 0xe000ed94 0' -c 'reg msplim_s 0' -c 'reg xpsr 0x01000000' \
    -c 'reg pc 0x20010000' -c resume -c 'sleep 200' -c halt -c exit | grep -E 'rror|ailed'

# PAUSE_JTAG is zero in all three samples. Each pair is two reads of CTRL with
# 100 ms between them. The first pair must change; the other two must not.
echo '== Q5 one core halted at a time, PAUSE_JTAG=0; samples: control, DBG0, DBG1'
ocd_dual -c init \
    -c 'targets rp2350.dap.core0' -c halt -c resume \
    -c 'targets rp2350.dap.core1' -c halt -c resume \
    -c 'mww 0x400d8000 0x40000000' \
    -c 'mdw 0x400d8000 1' -c 'sleep 100' -c 'mdw 0x400d8000 1' \
    -c 'targets rp2350.dap.core0' -c halt \
    -c 'targets rp2350.dap.core1' -c halt -c resume \
    -c 'mww 0x400d8000 0x42000000' \
    -c 'mdw 0x400d8000 1' -c 'sleep 100' -c 'mdw 0x400d8000 1' \
    -c 'targets rp2350.dap.core0' -c halt -c resume \
    -c 'targets rp2350.dap.core1' -c halt \
    -c 'mww 0x400d8000 0x44000000' \
    -c 'mdw 0x400d8000 1' -c 'sleep 100' -c 'mdw 0x400d8000 1' \
    -c exit | grep -E '^0x[0-9a-f]+:|rror|ailed'

# Q2 is last: no LOAD write is made in this case after the rescue reset.
run_case 'Q2 ENABLE with LOAD never written' 2 2000
