# Watchdog and resets

`RP2040Watchdog` (`emulation/peripherals/watchdog/rp2040_watchdog.cs`) is `sysbus.watchdog` on both chips.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Watchdog | `0x40058000` | `0x400d8000` |
| Tick | own `TICK` register | generator of `sysbus.ticks` |
| Counts per tick | 2 (erratum RP2040-E1) | 1 |
| Scratch registers | 8 | 8 |
| `RESETS` | only `RESET_DONE`, always ready | only `RESET_DONE`, always ready |
| `PSM` | `sysbus.psm` at `0x40010000`, a stub | ❌ |

## What works

- Timeout and forced reboot (`TRIGGER`)
- `REASON` and the scratch registers are kept over the reboot, so `watchdog_caused_reboot` and `watchdog_reboot` work
- `PAUSE_DBG0` and `PAUSE_DBG1`: no reboot while a debugger is connected to the core

## Limitations

**Do not work**

- Reset of a single peripheral by `RESETS`. A write has no effect and `RESET_DONE` is always set. The registers of the peripheral keep their values
- Reset of a core by the PSM, so `multicore_reset_core1` of the SDK waits forever
- Selection of what is reset (`WDSEL`): the watchdog always resets the whole machine

**Differ from the hardware**

- The SRAM is cleared by a reboot
- A connected debugger prevents the reboot but does not stop the counter. `PAUSE_JTAG` is only stored
- `TICK.COUNT` reads 0
- `PSM.DONE` shows `FRCE_ON` without `FRCE_OFF`, so it reads 0 after the start

## Tests

- `tests/testcases/watchdog`, `tests/testcases/rp2350/watchdog`
