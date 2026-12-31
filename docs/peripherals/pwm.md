# PWM

The model `RpPwmBase` (`emulation/peripherals/pwm/rp_pwm_base.cs`) is common,
`RP2040PWM` and `RP2350PWM` have the differences. The block is named `sysbus.pwm`.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.pwm` | `0x40050000`, 8 slices | `0x400a8000`, 12 slices |
| Interrupts | 4, both cores | 8 (`IRQ0`) and 9 (`IRQ1`), both cores |
| DMA requests, one pulse per wrap | 24-31 | 32-43 |
| Pins of slices 8-11 | not in the chip | ❌, GPIO32-47 are not modelled |

Slice `k` registers are at `k * 0x14`: `CSR`, `DIV`, `CTR`, `CC`, `TOP`. The
global registers are 8 bits wide on RP2040 (`EN` at `0xa0`, `INTR`, `INTE`,
`INTF`, `INTS`) and 12 bits wide on RP2350 (`EN` at `0xf0`, `INTR`,
`IRQ0_INTE`/`IRQ0_INTF`/`IRQ0_INTS`, `IRQ1_INTE`/`IRQ1_INTF`/`IRQ1_INTS`).
`EN` and `CHk_CSR.EN` write the same bits.

## What works

- 16-bit counter with the fractional (sigma-delta) divider, phase-correct
  mode, `A_INV`/`B_INV`, `PH_ADV` and `PH_RET`, and `EN = 0` halting the
  counter while the outputs keep their level
- `TOP` and `CC` are double-buffered: a write takes effect at the next wrap.
  On a start from `EN = 0`, `TOP` is latched at once and `CC` only when `CTR`
  is 0, as measured on RP2350
- Outputs on every pin selected for the slice, following `clk_sys`
  (`clk_sys = 0` stops the slices). A pin that watches the output, or a slice
  that reads it as a B input, sees every edge with its system-clock cycle
  through the event `Driven` (pin, level, cycle); other pins only get the
  final level, with the edges latched for GPIO interrupts
- `DIVMODE` 1-3: the divider follows the B pin (level, rise, fall), ORed
  over the pins selected for the channel, and `CC_B` is ignored. Edges are
  divided too. A slice can measure another slice, as in `pwm/measure_duty_cycle`
- `TOP` and `CC` written by a DMA channel at every wrap are used period by
  period, also when a quantum has many periods
- Wrap interrupts: `INTR` is set on wrap, `INTS = (INTR & INTE) | INTF`
  (measured on RP2350), writing 1 to `INTR` clears the flag. A slice with
  its `INTE` bit set gets a timer to the next wrap, so wraps closer than a
  quantum still raise the interrupt one by one
- XOR, SET and CLEAR aliases at `+0x1000`, `+0x2000` and `+0x3000`; 8- and
  16-bit writes are replicated over the whole register

## Limitations

**Do not work**

- RP2350 slices 8-11 have no pins: their registers and interrupts work, the
  output does not exist, because GPIO32-47 are not modelled
- `INOVER` of a B pin: the [GPIO](gpio.md) only stores it, the slice reads the level of the pin

**Differ from the hardware**

- `PH_ADV` inserts the count at once and always reads 0, instead of in the
  next gap of the clock enable. `PH_RET` reads 1 until the next count, as on
  hardware
- The wrap interrupt of a slice with a B input driven by another slice may be
  late by up to a quantum. The one of a free-running slice, or with B driven
  from outside, is on time
- The start rules and the phase of the divider are measured on RP2350 only; RP2040 uses the same
  rules

## Tests

- `tests/unit/pwm`
- `tests/testcases/pwm`, `tests/testcases/rp2350/pwm`
- `tests/hardware/pwm_questions`, a program that measures the real RP2350
