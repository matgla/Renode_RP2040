# ADC

The model `RP2040ADC` (`emulation/peripherals/adc/rp2040_adc.cs`) is `sysbus.adc`, only on RP2040.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Address | `0x4004c000` | ❌ |
| Inputs | 0-3 on GPIO26-29, 4 is the temperature sensor | ❌ |
| DMA request | 36 | ❌ |
| Interrupt | 22, both cores | ❌ |

## Setting the voltage

The ADC does not read the pins. Set the voltage of an input in the console or in a script:

```
sysbus.adc SetDefaultVoltageOnChannel 0 1.65
sysbus.adc SetOnboardTemperature 30
sysbus.adc ReferenceVoltage 1.8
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
- The level and forced FIFO interrupts
- Transfers by the DMA
- The reference is `ReferenceVoltage`, 3.3 V by default, independent of the pad voltage

## Limitations

**Do not work**

- Conversion errors (`ERR`) never happen

**Differ from the hardware**

- With a threshold of 0 `INTR` is always set
- Noise and nonlinearity are not simulated
- Reset clears the FIFO. Voltages, fed samples, `ReferenceVoltage` and the onboard temperature are kept
- The pad and function of the pin are not checked

## Tests

- `tests/testcases/adc`
