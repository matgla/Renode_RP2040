# GPIO and pads

`RpGpioBase` (`emulation/peripherals/gpio/rp_gpio_base.cs`) is common, `RP2040GPIO` and `RP2350GPIO` have the differences. The pads are `RP2040Pads` on both chips.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.gpio` | `0x40014000`, 30 pins | `0x40028000`, 30 pins (RP2350A) |
| `sysbus.pads` | `0x4001c000` | `0x40038000` |
| Interrupt | 13 | 21 |
| QSPI pins | `sysbus.gpio_qspi`, `sysbus.qspi_pads` | ❌ |
| GPIO30-47 of RP2350B | not in the chip | ❌ |
| Isolation of pads (`ISO`) | not in the chip | stored, no effect |
| `IRQSUMMARY` | not in the chip | ❌ |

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

## What works

- Function select with the tables of both chips
- Level and edge interrupts of every pin for both cores, also forced ones
- Pull-ups, pull-downs, output disable (`OD`) of the pad
- `OUTOVER` and `OEOVER`
- A pin driven by a connected device is not changed by pulls

## Limitations

**Do not work**

- Input override (`INOVER`), interrupt override (`IRQOVER`), wake from dormant
- Input enable (`IE`): the level can always be read
- `UART` and `I2C` do not drive their pins. Only SIO, PIO, SPI, PWM and the clock outputs do

**Differ from the hardware**

- When SIO turns its output off (`gpio_set_dir(pin, GPIO_IN)`), the pin keeps its last level and does not go to its pull
- A pin once driven by a device stays driven, its pulls have no effect until the reset
- Changing the pulls of a pin that is driven as an output changes its level until the next write
- When both pulls are enabled the pin is high
- Drive strength, slew rate and Schmitt trigger have no effect
- `STATUS` shows the level and output enable of the pad also in the fields before the overrides
- A write to `INTR` through the SET alias clears all pending edges of the pins in that register

## Tests

- `tests/unit/gpio`, `tests/unit/pio/pio_pin_controls.robot`
- `tests/testcases/gpio`, `tests/testcases/button`, `tests/testcases/rp2350/gpio`
