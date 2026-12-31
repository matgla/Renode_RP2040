# POWMAN of RP2350

`RP2350Powman` (`emulation/peripherals/power/rp2350_powman.cs`) is `sysbus.powman` at `0x40100000`. It has what the bootrom and firmware need after a reset. RP2040 has no such block.

## What works

- The password `0x5afe` of protected writes, and `BADPASSWD`
- `SCRATCH0-7`, and `BOOT0-3`, which the [bootrom](boot.md) uses as a vector
- `BOOTDIS`: the vector is ignored after the next chip-level reset
- `CHIP_RESET` with the reason of the last reset:

| Reset | `CHIP_RESET` | `SCRATCH`, `BOOT` | Watchdog scratch and `REASON` |
| :--- | :--- | :--- | :--- |
| Start of the simulation | `HAD_POR` | 0 | 0 |
| `machine Reset` | `HAD_RUN_LOW` | cleared | cleared |
| Watchdog, no level in `WDSEL` | not changed | kept | kept |
| Watchdog, `RESET_PSM` or `RESET_SWCORE` | its `HAD_WATCHDOG_RESET_*` | kept | cleared |
| Watchdog, `RESET_POWMAN` or `RESET_POWMAN_ASYNC` | its `HAD_WATCHDOG_RESET_*` | cleared | cleared |

The rows of the watchdog were measured on two chips with `tests/hardware/reset_questions`. The last one differs from the datasheet, which says that `SCRATCH` and `BOOT` are kept. A level works only when `WDSEL` of the PSM selects CLOCKS or an earlier stage.

## Limitations

**Do not work**

- Power states, the timer with its alarms, wake-up, voltage regulator and brownout detector. Their registers are only stored
- Rescue, double tap, brownout and glitch as sources of a reset

**Differ from the hardware**

- The SRAM is kept by every reset. On the chip `RESET_POWMAN` and `RESET_POWMAN_ASYNC` lose it

## Tests

- `tests/unit/boot`
