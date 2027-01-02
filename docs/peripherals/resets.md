# Resets

The common implementation is `RpResetsBase` (`emulation/peripherals/resets/rp_resets_base.cs`). `RP2040Resets` and `RP2350Resets` have the table of blocks, both are `sysbus.resets`.

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Address | `0x4000c000` | `0x40020000` |
| Blocks | 25 | 29 |
| Blocks with a model | ADC, BUSCTRL, DMA, I2C0/1, IO_BANK0, IO_QSPI, PADS_BANK0, PADS_QSPI, PIO0/1, PLL_SYS, PLL_USB, PWM, RTC, SPI0/1, SYSCFG, TIMER, UART0/1 | ADC, BUSCTRL, DMA, I2C0/1, IO_BANK0, IO_QSPI, PADS_BANK0, PADS_QSPI, PIO0-2, PLL_SYS, PLL_USB, PWM, SPI0/1, SYSCFG, TIMER0/1, UART0/1 |

## Peripherals without firmware

After loading and after `machine Reset` all blocks are in reset, as on hardware. The bootrom and the SDK release what they use. A script that uses peripherals without firmware has to release them itself, otherwise Renode logs `Tried to write ... to locked peripheral`:

```
sysbus.resets ReleaseAll
```

## What works

- `RESET`, `WDSEL` and `RESET_DONE` with the XOR, SET and CLEAR aliases. Narrow writes are replicated
- A block is reset when its bit goes from 0 to 1, also in the middle of work: interrupts and DMA requests go low, transfers stop
- A block in reset can not be reached: reads give 0 and writes are lost. The pads are an exception: they read their reset values, and on RP2350 `ISO` can be written. The bootrom does that. [BUSCTRL and SYSCFG](system.md) read their reset values, SYSINFO and TBMAN can always be read
- `RESET_DONE` of UART and SPI waits for `clk_peri`, and the one of the ADC for `clk_adc`
- A DMA channel paced by a block in reset gets no requests and stays busy
- A PIO in reset ignores its neighbours: `NEXT_PIO_MASK`, `PREV_PIO_MASK` and IRQ flags
- `RESET_DONE` is set after the registers of the block can be reached, also for the other core
- An I2C device gets the bytes that were written before the reset, and the next START begins a new transfer for it
- What belongs to other blocks stays: pads and `OUT`/`OE` of SIO when IO_BANK0 is reset, functions of the pins when the pads are reset, `ISO` of RP2350, levels from devices, voltages of the ADC
- The watchdog resets the blocks selected in `WDSEL` when `WDSEL` of the PSM is 0 (and, on RP2350, POWMAN selects no level). The program runs on, `RESET` stays 0 and `WDSEL` keeps its value. Without the tick of the watchdog the blocks stay in reset until the tick runs

## Limitations

**Do not work**

- Blocks without a model: their bits only work in `RESET` and `RESET_DONE`. SYSINFO and TBMAN have only constants, nothing is reset in them
- The stage RESETS in `FRCE_OFF` of the [PSM](watchdog.md)

**Differ from the hardware**

- The registers of PWM and IO_BANK0 read their reset values on hardware while the block is in reset, here they read 0
- An access to the DMA in reset stops the bus of RP2350 and the whole chip with it, and the ADC gives a bus fault without `clk_adc`. Here both are ignored with a warning or work normally
- A DMA channel that feeds a PIO stays stuck after the reset of the PIO on RP2350, also when its state machine runs again. Here it goes on after the first write to the PIO. Abort the channel and start it again, as on hardware
- `RESET_DONE` is set in the next read. The chip needs a few cycles for the ADC and the HSTX

## Hardware accuracy

Measured on RP2350B with [`tests/hardware/resets_questions`](../../tests/hardware/resets_questions/README.md) on two boards. RP2040 was not measured, it is assumed to follow the same rules, also in `RESET_DONE` of TBMAN, which is always 1.

## Tests

- `tests/unit/resets` on both chips. I2C only on RP2040. The reset of the PIO in the middle of work is tested on RP2040 only
- `tests/unit/boot`, and every firmware of the integration tests, which releases its blocks itself
- `tests/hardware/resets_questions`
