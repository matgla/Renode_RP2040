# watchdog_questions

Bare-metal register measurements for RP2350 watchdog Q1-Q5 of
`plans/generalization/PLAN_names_watchdog_spi.txt`. The program runs from SRAM
at `0x20010000`, with results at `0x20020000`; it does not write flash or drive
pins. Q2 and Q4 install a vector in watchdog scratch registers. Q1 aliases and
Q5 are sampled with OpenOCD because executing the alias write in the core faults
on this board.

## Results

Measured on 2027-01-01 on two Pimoroni Pico Plus 2 boards (RP2350B,
`CPUID` 0x411fd210). Complete runs are saved in `output/hardware/watchdog_questions/`;
the final `run1_a`, `run2_b`, `run3_a` and `run4_b` are identical, and each run ends
with `restore rc=0`. Earlier `initial_b`, `second_b`, `final_b`, `first_a`,
`second_a` and `final_a` runs are also retained. The raw files contain the individual
TIME samples. RP2040 is not measured.

The first attempt on board `a` did not measure anything: after 600 seconds the
rig reported `no free board`, because `a` was busy with `yasos.zig CI
run_selfhost_packaged run 53170524216` (pid 248510). That attempt is preserved
as `unavailable_a.raw`. Later runs on `a` were available and complete.

| Question | Measured RP2350B answer [HW] |
|---|---|
| Q1 LOAD | After plain `LOAD = 0x123456`, `LOAD` reads `0` and `CTRL.TIME` is `0x123456`. With the same previous value, `SET 0x000f000` fails with a bus-fault write error at `0x400da004`; `XOR 0x000f000` succeeds, reads `0`, and makes `CTRL.TIME = 0x000f000`; `CLEAR 0x000f000` fails with a bus-fault write error at `0x400db004`. Thus the plan's generic SET/CLEAR default is not what this board does. The alias tests use this one previous value; other initial values were not swept. |
| Q2 ENABLE without a LOAD write | After the rescue reset the program makes no `LOAD` write. Initial `CTRL` is `0x07000000`, `TIME = 0`; the tick is started (`TICKS.WATCHDOG.CTRL = 0x3`) and `CTRL = ENABLE` (`0x40000000`) is written with PSM `WDSEL = 0x01fffff3`, RESETS and POWMAN `WDSEL = 0`. The program runs on: no reboot, `REASON = 0`, `TIME = 0`, and final `CTRL = 0x40000000`. The scratch vector was installed but was not used. The default "reboot with the next tick" is therefore not observed in this setup. |
| Q3 LOAD while disabled | With `ENABLE = 0` and the tick stopped, `LOAD = 0x654321` makes `CTRL.TIME = 0x654321`; `LOAD` itself reads `0`. So TIME does show the loaded value while disabled. |
| Q4 TRIGGER and timeout with WDSEL = 0 | Both PSM and RESETS `WDSEL` are zero (POWMAN is zero too), and the tick is running. For `TRIGGER`, the program runs on, `REASON = 0x2` (FORCE), `TIME = 0`, and final `CTRL = 0`. For a timeout with `LOAD = 1000`, it also runs on, `REASON = 0x1` (TIMER), `TIME = 0`, and final `CTRL = 0x40000000`. In both cases the initial LOAD/TIME was `0x3e8`; no reboot vector ran. |
| Q4b TRIGGER and ENABLE in one write, WDSEL = 0 | With `LOAD = 0xfffff0` and a running tick the program runs on, `REASON = 0x2`, `TIME = 0` and `CTRL = 0x40000000`. ENABLE stays set, but no timeout follows. |
| Q4c TRIGGER without the tick, WDSEL = 0 | The program runs on, `REASON = 0x2`, and `TIME` keeps `0xfffff0`. |
| Q5b TRIGGER while TIME is paused | Core 0 is halted with `PAUSE_DBG0 = 1`, two reads of `CTRL` 100 ms apart are equal. `CTRL = 0x82000000` written by the debugger reboots at once: the session loses the chip, the scratch vector runs (`rebooted = 1`) and `REASON = 0x2`. `CTRL` reads `0x02000000` afterwards, so the PAUSE bits survive a reboot by the watchdog. |
| Q5 halted core and PAUSE_DBGn | With `PAUSE_JTAG = 0`, the control case with both cores running lets TIME change. With only core 0 halted by the debugger and `PAUSE_DBG0 = 1`, TIME stops while core 1 runs; with only core 1 halted and `PAUSE_DBG1 = 1`, TIME also stops while core 0 runs. Thus either halted core's bit pauses the shared watchdog counter. |

The Q5 decoder checks that the control TIME changes and that both paused pairs
are equal; the raw `CTRL` pairs are retained for inspection. Q2/Q4 normal
completion and the PC in the SRAM loop distinguish "runs on" from a reboot; a
reboot would run `rebooted_main` and set `rebooted = 1`.

## Defaults and unmeasured cases

RP2040 has no board on this rig. Its plan defaults remain assumptions, not
measurements: Q1 reads 0 and SET/XOR load while CLEAR loads 0; Q2 reboots on the
next tick; Q3 TIME shows LOAD while disabled; Q4 runs on with REASON set; Q5
stops when the bit of any halted core is set. The plan gives no separate Q4 TIME
default. These defaults must not be substituted for the measured RP2350B
answers above, which differ for Q1 SET/CLEAR and Q2.

Q4b, Q4c and Q5b were added later on the same day and measured twice on each board with the
same results, except for the value of the running counter in Q5 and Q5b. The failed write at
`0x00000000` in Q5b is the lost session.

Not measured: RP2040, other RP2350 steppings, alias writes with other previous
LOAD values, and debugger warm-reset clearing of REASON (outside Q1-Q5).

## Files and running

`watchdog_questions.h` defines the 18-word `watchdog_results` struct (including
`cpuid` and the completion magic), plus the six alias result names.
`watchdog_questions.c` contains the register-only Q1 plain/Q3, Q2 and Q4
measurements. `main_ram.c` and `ram.ld` provide the SRAM entry. `measure.sh`
runs the cases, reads the whole struct, samples aliases and Q5, and restores the
board's firmware. `decode.py` prints named results and accepts an explicit alias
write-fault result; missing output or other errors are `NOT COMPLETE`.
`main_pico.c` and `CMakeLists.txt` provide the SDK USB/UART entry for the
non-reboot plain/Q3 part; the alias, reboot and halt cases need the debugger
harness.

From SRAM with a CMSIS-DAP probe and a free board:

```bash
arm-none-eabi-gcc -Wall -Wextra -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding -nostdlib \
    -T ram.ld main_ram.c watchdog_questions.c -lgcc -o ram.elf
./measure.sh "$PWD/ram.elf" > result.txt
python3 decode.py result.txt
```

The standard rig runner builds and repeats the measurement without changing
flash:

```bash
export RIG_HOST=<rig-address>
tests/hardware/run_on_rig.sh watchdog_questions a b a b
```

For a board without a debugger, build the SDK variant with `PICO_BOARD=pico2`;
it prints the plain/Q3 part every 3 seconds on USB and UART0.
