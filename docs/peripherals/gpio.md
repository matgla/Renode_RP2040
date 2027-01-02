# GPIO and pads

`RpGpioBase` (`emulation/peripherals/gpio/rp_gpio_base.cs`) is common, and the chip-specific GPIO classes have the differences. Pin state is kept in masks and `Update(mask)` applies the output, pad, input and interrupt paths. `RpPadsBase` keeps the pad tables; `RP2040Pads`, `RP2350Pads`, `RP2040QspiPads` and `RP2350QspiPads` define the registers and their reset values. IE, INOVER, IRQOVER and ISO work.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.gpio` | `0x40014000`, 30 pins | `0x40028000`, 30 pins (RP2350A) |
| `sysbus.pads` | `0x4001c000` | `0x40038000` |
| Interrupt | 13 | 21 |
| QSPI pins | `sysbus.gpio_qspi`, `sysbus.qspi_pads` | `sysbus.gpio_qspi`, `sysbus.qspi_pads` (8 pins, DP/DM have no pad) |
| GPIO30-47 of RP2350B | not in the chip | ❌ |
| Isolation of pads (`ISO`) | not in the chip | latches output and output enable after `OUTOVER`/`OEOVER`, holds pulls and `IE` |
| `IRQSUMMARY` | not in the chip | secure halves only, non-secure read 0 |

## Connecting a device

Outputs of the port are its pin numbers, and a device drives a pin through the same number:

```
using "boards/raspberry_pico.repl"

led1: Miscellaneous.LED @ gpio 0
button: Miscellaneous.Button @ gpio 2
    -> gpio@2

gpio:
    0 -> led1@0
```

`SegmentDisplay` (7-segment display) and `ResistorDAC` (resistor ladder connected to the [ADC](adc.md)) are in `emulation/externals/`. Set `commonAnode: true` for a display whose segments are lit by the low level. The level of a pin can be set and read in the console:

```
sysbus.gpio OnGPIO 2 True
sysbus.gpio GetGpioState 2
```

`sysbus.gpio ReleasePin 2` releases the level supplied by `OnGPIO`. The selected peripheral can still drive the pin; otherwise its pulls and bus keeper determine the level. `OnGPIO` drives it again.

## What works

- Function select with the tables of both chips
- Level and edge interrupts of every pin for both cores, also forced ones
- Plain, XOR and CLEAR writes to `INTR` clear only the named edge events; SET clears nothing. Interrupt register updates are serialized with pin updates
- Pull-ups and pull-downs, including bus keeper mode when both are enabled. A pad write applies both pulls and OD atomically; IE/ISO-only writes retain the level
- Reset pad values do not create `INTR` edges. OD pins are watched by PIO, and raw edges stopped by OD or an output override are not latched. Edges of pins that PIO or PWM skipped are latched also when `INTE` was enabled during the batch
- A pin with the NULL function has no output enable, after reset as after a write of `FUNCSEL = 0x1f`: `OUTOVER` alone does not drive it (Q10)
- Pad reset values, including SWCLK/SWD and the QSPI pads, also after `machine Reset`
- Reset of IO_BANK0, IO_QSPI and the pads by [RESETS](resets.md): CTRL, `INTE`/`INTF` and the edges are cleared, the pads get their reset values with `ISO` kept (Q8, Q9 of `tests/hardware/resets_questions`). The QSPI blocks of RP2350 are assumed to behave the same
- Storage of `SLEWFAST`, `SCHMITT`, `IE` and `ISO`; `IE` gates the input and interrupt paths, `INOVER` reaches functions (GPIO_IN, PWM B) and `IRQOVER` reaches `INTR`/`INTS`, both after `IE` (Q3-Q6). Edges follow the interrupt level: a change of `IE` or `IRQOVER` latches one, a change of `INOVER` does not. `ISO` latches the output and its enable after `OUTOVER` and `OEOVER` (before OD), and holds the pulls and `IE`, until it is cleared; the input from the pad is not held (Q11). `STATUS` shows the output before `ISO` (Q10). A function that drives another level than the latched one logs one warning per pin
- `DORMANT_WAKE` `INTE`/`INTF`/`INTS` work as the cores, and RP2350 `IRQSUMMARY` (secure halves only, non-secure read 0)
- `OUTOVER` and `OEOVER`, and `STATUS` fields for the peripheral and pad sides of the output and input paths
- `sysbus.sio BootselPressed true` (RP2350) pulls the pad of SS low like the button of the board: stronger than the pulls of the pad, weaker than an output, not held by `ISO` and kept over a reset
- USB DP and DM in `gpio_qspi` of RP2350 have no pad: `IE` stays 0, so they read 0 (assumption, the USB PHY is not modelled)
- An output that starts to drive takes the pin over from a connected device, whether `CTRL`, the output enable, `OD = 0` or `ISO = 0` enables it. The device drives it again with its next `OnGPIO`. On hardware both would drive the pin
- A pin driven by its output or by a connected device is not changed by pulls. When the output is turned off, the pin follows its pull or the retained external level

## Limitations

**Do not work**

- Waking from dormant itself is not modelled; only its interrupt registers work
- `UART` and `I2C` do not drive their pins. Only SIO, PIO, SPI, PWM and the clock outputs do

**Differ from the hardware**

- Erratum E9 of RP2350 is not modelled: a pull-down after a pull-up can behave differently while IE is enabled
- Drive strength, slew rate and Schmitt trigger have no effect

The RP2350 pull, interrupt-alias and STATUS behavior follows the measurements in `tests/hardware/gpio_questions` (Q7-Q10). RP2040 is not measured on the rig and follows the datasheet and SDK; `ReleasePin` is a Renode monitor API, not a chip register.

## Tests

- `tests/unit/gpio`, `tests/unit/pio/pio_pin_controls.robot`
- `tests/unit/gpio/gpio_paths.py` compares all combinations of the overrides, `IE`, `OD`, `ISO` and the pulls with the path of a pin written down a second time
- `tests/testcases/gpio`, `tests/testcases/button`, `tests/testcases/rp2350/gpio`
