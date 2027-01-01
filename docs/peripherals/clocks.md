# Clocks, oscillators and PLL

The clock tree is `RpClocksBase` (`emulation/peripherals/clocks/rp_clocks_base.cs`) with the tables of sources in `RP2040Clocks` and `RP2350Clocks`. Frequencies are calculated from the registers, so a wrong configuration gives a wrong frequency as on the chip.

XOSC uses `RpXoscBase` with `RP2040XOSC` and `RP2350XOSC`; PLL uses `RpPllBase`
with `RP2040PLL` and `RP2350PLL`. Their chip-specific register layouts are supplied
by the concrete classes, not by `.repl` parameters.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.clocks` | `0x40008000`, interrupt 17 | `0x40010000`, interrupt 30 |
| `sysbus.xosc` | `0x40024000`, 12 MHz | `0x40048000`, 12 MHz |
| `sysbus.rosc` | `0x40060000`, about 6 MHz | `0x400e8000`, 11 MHz |
| `sysbus.pll` | `0x40028000` | `0x40050000`, interrupt 42 |
| `sysbus.pll_usb` | `0x4002c000` | `0x40058000`, interrupt 43 |
| Clocks | ref, sys, peri, usb, adc, rtc, gpout0-3 | ref, sys, peri, hstx, usb, adc, gpout0-3 |
| LPOSC | not in the chip | 32768 Hz, only as a source |
| Lost lock of the PLL (`LOCK_N`) | not in the chip | ✅ |

## What works

- All sources and dividers, `SELECTED`, frequency counter FC0
- Switch of `clk_sys` to `clk_ref` when its source stops (resus), with the interrupt
- Clock outputs: a pin with the `CLOCK_GPOUTn` function changes with the right frequency
- SysTick, timers, watchdog, PIO, ADC and SPI follow their clocks
- `BADWRITE` of the oscillators, measured on RP2350
- Random bits of the ROSC

The frequencies can be read in the console:

```
sysbus.clocks SystemClockFrequency
sysbus.clocks PeripheralClockFrequency
```

A clock input needs its frequency. It counts while a pin has the `CLOCK_GPIN0` or `CLOCK_GPIN1` function:

```
sysbus.clocks Gpin0Frequency 10000000
```

## Limitations

**Do not work**

- Sleep: `WAKE_EN` and `SLEEP_EN` are stored and stop no clock
- Dormant mode: the write logs a warning and the chip works on
- Resus after `TIMEOUT`: it starts only when the source is stopped, not when it is too slow

**Differ from the hardware**

- The speed of the cores does not depend on `clk_sys`
- Oscillators and PLLs are stable at once, FC0 measures at once
- Duty cycle, phase and `NUDGE` have no effect
- The ROSC follows its registers, but the frequency itself is only a model. On a real chip it is different in every piece
- The baud rate of the [UART](uart.md) does not depend on `clk_peri`

## Tests

- `tests/unit/clocks`
- `tests/testcases/clocks`, `tests/testcases/rp2350/clocks`
- `tests/hardware/clocks_questions`, a program that measures the real chip
