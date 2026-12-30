# ADC

The model `RP2040ADC` (`emulation/peripherals/adc/rp2040_adc.cs`) is `sysbus.adc`, only on RP2040.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Address | `0x4004c000` | ❌ |
| Inputs | 0-3 on GPIO26-29, 4 is the temperature sensor | ❌ |
| DMA request | 36 | ❌ |
| Interrupt | ❌, see below | ❌ |

## Setting the voltage

The ADC does not read the pins. Set the voltage of an input in the console or in a script:

```
sysbus.adc SetDefaultVoltageOnChannel 0 1.65
sysbus.adc SetOnboardTemperature 30
```

| Command | Use |
| :--- | :--- |
| `SetDefaultVoltageOnChannel channel volts` | constant voltage |
| `FeedVoltageSampleToChannel channel volts repeat` | the voltage for the next `repeat` conversions |
| `FeedVoltageSampleToChannel channel start step repeat count` | steps of voltage |
| `FeedVoltageSampleToChannel channel "file"` | samples from a text file |
| `FeedSamplesFromRESD "file" channel` | samples from a RESD file, not verified |

When the samples end, the default voltage is used.

## What works

- Single and free-running conversions of 96 cycles of `clk_adc`, the clock divider
- Round robin
- The FIFO with the 8-bit shift, underflow and overflow flags
- Transfers by the DMA
- The reference is the pad voltage, 3.3 V or 1.8 V after `VOLTAGE_SELECT`

## Limitations

**Do not work**

- FIFO interrupt. **Do not enable it: when the FIFO reaches the threshold, the whole Renode stops with an exception.** Poll or use the DMA
- Conversion errors (`ERR`) never happen

**Differ from the hardware**

- `INTS` ignores `INTE`, and with a threshold of 0 `INTR` is always set
- Noise and nonlinearity are not simulated
- The FIFO and the samples given by the user are kept over a reset, the temperature returns to 25.5 °C
- The pad and function of the pin are not checked

## Tests

- `tests/testcases/adc`
