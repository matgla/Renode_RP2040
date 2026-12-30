# Timers and ticks

The model `RP2040Timer` (`emulation/peripherals/timer/rp2040_timer.cs`) is used on both chips. The time base of RP2350 is `RP2350Ticks`.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Timers | `sysbus.timer` at `0x40054000` | `sysbus.timer0` at `0x400b0000`, `sysbus.timer1` at `0x400b8000` |
| Interrupts, only core 0 | 0-3 | 0-3 and 4-7 |
| Tick source | `TICK` register of the [watchdog](watchdog.md) | `sysbus.ticks` at `0x40108000` |
| `LOCKED`, `SOURCE` | not in the chip | ❌ |

## What works

- The 64-bit counter through `TIMERAWH` and `TIMERAWL`, used by `time_us_64` and `sleep_ms` of the SDK
- 4 alarms per timer with interrupts
- The counter follows the tick: it stops when the tick is off and changes its speed with `clk_ref`
- All six tick generators of RP2350

## Limitations

**Do not work**

- `TIMEHR`, `TIMELR` (latched read), `TIMEHW`, `TIMELW` (setting the time), `PAUSE` and `DBGPAUSE`
- `ARMED` always reads 0
- Alarm interrupts on core 1, see [Interrupts](interrupts.md)

**Differ from the hardware**

- Cancelling an alarm through `ARMED` arms all the others. Those with an old target fire at once, if interrupts are enabled
- Any write to `INTE` enables the interrupts of all 4 alarms, they can't be disabled
- `INTS` shows the enabled interrupts and not the active ones, `INTR` reads 0
- `ALARMn` reads the current time and not the target
- An alarm set in the past fires at once. The hardware compares only the low 32 bits and would wait for the next match
- The target is compared with the whole counter, so after 2^32 µs (71 minutes of virtual time) every alarm fires at once

## Tests

- `tests/testcases/timer`, `tests/testcases/rp2350/timer`
