# Timers and ticks

The common implementation is `RpTimerBase`
(`emulation/peripherals/timer/rp_timer_base.cs`). `RP2040Timer` uses the
watchdog `TICK` generator and interrupt registers at `0x34`; `RP2350Timer`
uses its own `RP2350Ticks` generator and interrupt registers at `0x3c`.
RP2350 has `sysbus.timer0` and `sysbus.timer1`, with independent tick generators.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Timers | `sysbus.timer` at `0x40054000` | `sysbus.timer0` at `0x400b0000`, `sysbus.timer1` at `0x400b8000` |
| Interrupts, only core 0 | 0-3 | 0-3 and 4-7 |
| Tick source | `TICK` register of the [watchdog](watchdog.md) | `sysbus.ticks` at `0x40108000` |
| `LOCKED`, `SOURCE` | not in the chip | ✅ |

## What works

- The 64-bit counter through `TIMERAWH` and `TIMERAWL`, used by `time_us_64` and `sleep_ms` of the SDK
- The latched read: `TIMELR` keeps the high half for `TIMEHR`. There is one latch per timer, a read by the other core replaces it
- Writing `TIMEHW` after the `TIMELW` latch sets both counter halves
- 4 alarms per timer with target readback, independent arming, cancellation and re-arming
- Alarm matching on the low 32 bits, including a target in the past and a target across the 2^32 µs wrap
- Raw `INTR`, `INTE`, `INTF` and computed `INTS = (INTR & INTE) | INTF`, with the corresponding IRQ outputs
- The counter follows the tick: it stops when the tick is off and changes its speed with `clk_ref`
- All six tick generators of RP2350
- `PAUSE` stops the counter, armed alarms keep their remaining time
- `DBGPAUSE`: the counter stops while a core with its bit set is stopped by GDB, as the [watchdog](watchdog.md). By default Renode stops the time of the whole machine then, with `emulation SingleStepBlocking false` the other core runs on. The timer notices within 100 us that the core runs again
- RP2350: `SOURCE` counts `clk_sys` instead of the tick, `LOCKED` protects the time until the timer is reset

## Limitations

**Do not work**

- Alarm interrupts on core 1, see [Interrupts](interrupts.md)

## Measured on hardware

The register and alarm rules were measured on RP2350 timer0 with
`tests/hardware/timer_questions` (results in its README). RP2040 and RP2350
timer1 are not measured and use the same rules.

- `ARMED`: a plain write and all three aliases disarm the named alarms, also
  `SET`; writing 0 changes nothing
- `INTR`: a plain write, `XOR` and `CLEAR` clear the named bits, `SET` clears
  nothing. `INTE` and `INTF` are ordinary registers, `INTS` ignores writes
- A target equal to the counter fires at the write, a target in the past waits
  for the next match after the 2^32 µs wrap
- Without the tick the counter stops and armed alarms keep their remaining time

The latch, the pauses, `LOCKED` and `SOURCE` were measured with
`tests/hardware/id_questions`, also only on RP2350 timer0. RP2040 is assumed to
have the same latch, `PAUSE` and `DBGPAUSE`.

- `TIMEHR` returns 0 until `TIMELR` is read, not the live value. A write of the
  counter does not change the latch, a reset of the timer clears it
- `TIMELR` and `TIMERAWL` both stop in a pause. An alarm can be armed in it, and
  fires at once when the target is written to the paused counter
- `DBGPAUSE` is `0x7` after reset. `DBG0` is bit 1 and `DBG1` bit 2, bit 0 is
  stored without a function. `DBG1` with a halted core 1 was not measured
- `LOCKED` ignores only writes of the time. Alarms, interrupts, `PAUSE`,
  `DBGPAUSE` and `SOURCE` can still be written, although the datasheet says that
  it disables write access to the timer
- `SOURCE` needs no tick. A switch does not change the counter, an armed alarm
  follows the new speed

## Tests

- `tests/unit/timer`
- `tests/testcases/timer`, `tests/testcases/rp2350/timer`
