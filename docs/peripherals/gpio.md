# GPIO and pads

`RpGpioBase` (`emulation/peripherals/gpio/rp_gpio_base.cs`) is common, and the chip-specific GPIO classes have the differences. `RpPadsBase` keeps the pad tables; `RP2040Pads`, `RP2350Pads` and `RP2040QspiPads` define the registers and their reset values. IE and ISO are stored, but have no effect yet.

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
- Pad reset values, including SWCLK/SWD and the RP2040 QSPI pads, also after `machine Reset`
- Storage of `SLEWFAST`, `SCHMITT`, `IE` and `ISO`; only the last two affect the pin in later steps
- `OUTOVER` and `OEOVER`
- A pin driven by its output or by a connected device is not changed by pulls. When the output is turned off, the pin follows its pull

## Limitations

**Do not work**

- Input override (`INOVER`), interrupt override (`IRQOVER`), wake from dormant
- Input enable (`IE`): the level can always be read
- `UART` and `I2C` do not drive their pins. Only SIO, PIO, SPI, PWM and the clock outputs do

**Differ from the hardware**

- A pin once driven by a device stays driven, its pulls have no effect until the reset
- When both pulls are enabled the pin is high
- Drive strength, slew rate and Schmitt trigger have no effect
- `STATUS` shows the level and output enable of the pad also in the fields before the overrides
- A write to `INTR` through the SET alias clears all pending edges of the pins in that register

## Tests

- `tests/unit/gpio`, `tests/unit/pio/pio_pin_controls.robot`
- `tests/testcases/gpio`, `tests/testcases/button`, `tests/testcases/rp2350/gpio`
