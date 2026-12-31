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
| `PSM` | `sysbus.psm` at `0x40010000` | `sysbus.psm` at `0x40018000` |

## What works

- Timeout and forced reboot (`TRIGGER`)
- `REASON` and the scratch registers are kept over the reboot, so `watchdog_caused_reboot` and `watchdog_reboot` work
- A reboot goes through the bootrom, so a vector in the scratch registers is started, see [Boot](boot.md)
- The SRAM is kept by a reboot and by `machine Reset`. `machine Reset` is the RUN pin, it clears `REASON` and the scratch registers
- RP2350: the reason of a reset is in [POWMAN](powman.md)
- The PSM (common part in `emulation/peripherals/psm/rp_psm_base.cs`): `FRCE_OFF` of a processor stops the core, clearing it resets the core into the bootrom. `multicore_reset_core1` works
- `PAUSE_DBG0` and `PAUSE_DBG1`: no reboot while a debugger is connected to the core

## Limitations

**Do not work**

- Reset of a single peripheral by `RESETS`. A write has no effect and `RESET_DONE` is always set. The registers of the peripheral keep their values
- Other stages of the PSM are only stored
- Selection of what is reset (`WDSEL` of the PSM): the watchdog always resets the whole machine

**Differ from the hardware**

- A connected debugger prevents the reboot but does not stop the counter. `PAUSE_JTAG` is only stored
- `TICK.COUNT` reads 0
- On RP2350 `TRIGGER` works without the tick. The chip stays in reset then, measured with `tests/hardware/reset_questions`

## Tests

- `tests/unit/boot`
- `tests/testcases/watchdog`, `tests/testcases/rp2350/watchdog`
