# Watchdog and resets

The common implementation is `RpWatchdogBase`
(`emulation/peripherals/watchdog/rp_watchdog_base.cs`). `RP2040Watchdog` uses its own
`TICK` register and `RP2350Watchdog` uses the `RP2350Ticks` generator; both are
`sysbus.watchdog` on their respective chips.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Watchdog | `0x40058000` | `0x400d8000` |
| Tick | own `TICK` register | generator of `sysbus.ticks` |
| Counts per tick | 2 (erratum RP2040-E1) | 1 |
| Scratch registers | 8 | 8 |
| `RESETS` | only `RESET_DONE`, always ready | only `RESET_DONE`, always ready |
| `PSM` | `sysbus.psm` at `0x40010000` | `sysbus.psm` at `0x40018000` |

## What works

- Timeout and forced reboot (`TRIGGER`) when a reset is selected
- `REASON` and the scratch registers are kept over the reboot, so `watchdog_caused_reboot` and `watchdog_reboot` work
- A reboot goes through the bootrom, so a vector in the scratch registers is started, see [Boot](boot.md)
- The SRAM is kept by a reboot and by `machine Reset`. `machine Reset` is the RUN pin, it clears `REASON` and the scratch registers
- RP2350: the reason of a reset is in [POWMAN](powman.md)
- The PSM (common part in `emulation/peripherals/psm/rp_psm_base.cs`): `FRCE_OFF` of a processor stops the core, clearing it resets the core into the bootrom. `multicore_reset_core1` works
- `PAUSE_DBG0` and `PAUSE_DBG1`: the shared counter stops while the corresponding core is stopped by GDB, and counts the rest when the core runs on. By default Renode stops the time of the whole machine then. With `emulation SingleStepBlocking false` the other core runs, and the watchdog checks every 100 us if the stopped core runs again
- `TRIGGER` reboots at once, also while the counter is stopped by a debugger (Q5b)
- `LOAD` is write-only and loads `CTRL.TIME`, also while the watchdog is disabled. On RP2350, `ENABLE` without a previous `LOAD` does not start a countdown (Q2)
- With PSM `WDSEL=0` and no POWMAN reset level, `TRIGGER` and timeout set `REASON` without resetting the machine (Q4). `TIME` is 0 then, `ENABLE` stays as written and no timeout follows a `TRIGGER` (Q4b). Without the tick `TIME` does not change (Q4c)

## Limitations

**Do not work**

- Reset of a single peripheral by `RESETS`. A write has no effect and `RESET_DONE` is always set. The registers of the peripheral keep their values
- Other stages of the PSM are only stored
- Full selection of what is reset. `RESETS.WDSEL` is not modelled; only the zero/nonzero selection of PSM and POWMAN is used

**Differ from the hardware**

- A debugger pauses the counter only when its core is halted by the debugger. `PAUSE_JTAG` is only stored
- `TICK.COUNT` reads 0
- The `PAUSE` bits of `CTRL` are 1 after every reset. On RP2350 they kept their value over a reboot by the watchdog (seen in Q5b)
- On RP2350 `TRIGGER` without the tick, when a reset is selected, halts both cores and logs a warning. The hardware stays in the selected reset stages; `machine Reset` resumes the cores in the model

## Hardware accuracy

Q1-Q5 were measured on RP2350B with `tests/hardware/watchdog_questions`, twice on each of two boards. RP2040 was not measured; its unmeasured behavior, including Q2, remains an assumption. In particular, RP2350 `LOAD` reads 0 and XOR loads the written value; SET/CLEAR faulted for the measured previous value `0x123456` (other values were not swept). RP2040 keeps the documented SET/XOR/CLEAR behavior. See the [measurement results](../../tests/hardware/watchdog_questions/README.md).

## Tests

- `tests/unit/watchdog` on both chips
- `tests/unit/boot`
- `tests/testcases/watchdog`, `tests/testcases/rp2350/watchdog`
- `tests/hardware/watchdog_questions`
