# ADC

The common implementation is `RpAdcBase`
(`emulation/peripherals/adc/rp_adc_base.cs`), with `RP2040ADC` and `RP2350ADC`.
Both are `sysbus.adc` on their respective chips; the concrete classes supply their
input and round-robin masks.

## Compatibility

| | RP2040 | RP2350A |
| :--- | :--- | :--- |
| Address | `0x4004c000` | `0x400a0000` |
| Inputs | 0-3 on GPIO26-29, 4 is the temperature sensor | the same |
| `AINSEL` / `RROBIN` | 3 / 5 bits | 4 / 9 bits |
| DMA request | 36 | 48 |
| Interrupt | 22, both cores | 35, both cores |

The RP2350B has nine inputs (0-7 on GPIO40-47) and the temperature sensor on input 8. That package is not modelled; the RP2350A layout above is taken from the datasheet.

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

When the samples end, the default voltage is used. `ReferenceVoltage` is `ADC_AVDD`, is independent of the pad voltage and is 3.3 V by default. It has to be higher than 0 V. Codes are rounded to 0-4095 and values outside the range are clamped.

## What works

- Single and free-running conversions of 96 cycles of `clk_adc`, including the integral and fractional clock divider and a stopped `clk_adc`
- Round robin after every conversion, also after `START_ONCE`; `START_ONCE` always reads 0
- The 8-entry FIFO with `SHIFT`, underflow and overflow flags. XOR/SET/CLEAR alias reads do not remove a sample, and the XOR/CLEAR aliases clear only the flags they name
- Level and forced FIFO interrupts on both cores, with `INTS` respecting `INTE` and `INTF`
- Transfers by the DMA through `IDataRequestSource`: samples already waiting in the FIFO are transferred when a channel starts, and `THRESH` does not delay the DMA request
- `ReferenceVoltage`, independent of the pad voltage

## Hardware accuracy

Questions Q1-Q10 in `tests/hardware/adc_questions` were measured on RP2350B (Pico Plus 2), several times on two boards. RP2040 was not measured and is assumed to follow the same rules. Register addresses, fields and the basic conversion behaviour come from the datasheets and the Pico SDK; the RP2350A input mapping comes from its datasheet.

## Limitations

**Do not work**

- Conversion errors (`ERR`, `ERR_STICKY` and FIFO bit 15) never happen
- Noise, INL and DNL are not simulated
- Voltages are not read from the pins or pads; they are set by the commands above
- The nine inputs of the RP2350B are not modelled
- RESD files are not verified
- Registers cannot be read or written from the monitor while the simulation runs and the DMA takes samples from the FIFO: Renode can hang, because the locks of the bus and of the clock source are taken in both orders. Use `pause` first. Firmware and the commands that set voltages are not affected

**Differ from the hardware**

- With `THRESH = 0` and an empty FIFO, the model does not request the DMA continuously. It requests only samples already stored in the FIFO and logs a warning once; hardware also reads old samples and sets `UNDER`
- Unconnected inputs and the temperature input with `TS_EN = 0` return 0 instead of a floating value
- A conversion uses the `AINSEL` captured at its start, but reads the externally supplied voltage at its end
- Reset clears the FIFO and conversion state. Voltages, fed samples, `ReferenceVoltage` and the onboard temperature are kept
- Narrow writes use the common base-class behaviour instead of replicating the value to all byte lanes

## Tests

- `tests/unit/adc`
- `tests/testcases/adc` on RP2040 and `tests/testcases/rp2350/adc` on RP2350 (six examples; `dma_capture` needs PIO)
- `tests/hardware/adc_questions`, the program used for the hardware measurements
