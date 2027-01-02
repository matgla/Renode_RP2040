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

## Always-on timer

The 64-bit millisecond counter with its alarm works, `pico_aon_timer` and the timer functions of `hardware_powman` can be used. The alarm raises interrupt 45 (`POWMAN_IRQ_TIMER`) on both cores.

| Source | Frequency in the model |
| :--- | :--- |
| LPOSC, selected by the first start | 32768 Hz, `sysbus.powman LposcFrequency` changes it |
| XOSC | `clk_ref`, with its divider, see [Clocks](clocks.md) |
| GPIO, 1 kHz tick (`USE_GPIO_1KHZ`) | `sysbus.powman ExternalTickFrequency`, 0 by default. The pin is not sampled |
| GPIO instead of LPOSC (`DRIVE_LPCK`) | `sysbus.powman ExternalTickFrequency` |

Measured with `tests/hardware/aon_questions`:

- `RUN` loads `SET_TIME` only when the timer was stopped. The divider of the tick is not restarted, so the first tick comes up to 1 ms early
- `INTR.TIMER` is the flag `TIMER.ALARM`. While the alarm is enabled and its time has passed, the flag can not be cleared: clear `ALARM_ENAB` first
- The timer and its alarm survive every reboot by the watchdog, except with `RESET_POWMAN` or `RESET_POWMAN_ASYNC`. `machine Reset` stops and clears it

## Limitations

**Do not work**

- Power states, wake-up (`PWRUP_ON_ALARM` is only stored) and their interrupt 44, voltage regulator and brownout detector. Their registers are only stored
- Rescue, double tap, brownout and glitch as sources of a reset

**Differ from the hardware**

- LPOSC has exactly 32768 Hz. The two measured boards have about 28 kHz without calibration
- A new source of the timer works at once, on the chip after about 1 ms
- `USE_GPIO_1HZ` only sets `USING_GPIO_1HZ`, the time is not synchronised
- The SRAM is kept by every reset. On the chip `RESET_POWMAN` and `RESET_POWMAN_ASYNC` lose it

## Tests

- `tests/unit/boot`
- `tests/unit/powman`, `tests/testcases/rp2350/timer/hello_aon_timer`
