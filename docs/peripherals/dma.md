# DMA

The model is `sysbus.dma` on both chips. `RpDma` (`emulation/peripherals/dma/rp_dma.cs`) is the DMA itself, `RpStreamingDma` (`rp_dma_streams.cs`) connects it with the clocks and lets the [PIO](pio.md) move many words at once.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Address | `0x50000000` | `0x50000000` |
| Channels | 12 | 16 |
| Interrupts | 11, 12 | 10-13 |

Transfer requests (DREQ):

| Request | RP2040 | RP2350 |
| :--- | :--- | :--- |
| PIO | ✅ 0-15 | ✅ 0-23 |
| UART | ✅ 20-23 | ✅ 28-31 |
| ADC | ✅ 36 | ✅ 48 |
| SSI | ✅ 38, 39 | — |
| Timers of the DMA (`0x3b`-`0x3e`) | ✅ | ✅ |
| Permanent (`0x3f`) | ✅ | ✅ |
| PWM wrap | ✅ 24-31 | ✅ 32-43 |
| SPI | ✅ 16-19 | ✅ 24-27 |
| I2C | ✅ 32-35 | ✅ 44-47 |
| XIP stream and others | ❌, the transfer never ends | ❌, the transfer never ends |

## What works

- 8, 16 and 32-bit transfers, address increment, rings, byte swap. RP2350: also decrement, `TRIGGER_SELF` and `ENDLESS`
- All register aliases of the channels, and the XOR, SET and CLEAR aliases. An alias reads the register and writes it back, also `INTR`, `INTS` and the error flags: SET clears every interrupt flag that is set. Measured on RP2350 only
- Chaining, control blocks, `MULTI_CHAN_TRIGGER`, null triggers with `IRQ_QUIET`
- `TRANS_COUNT` is live, `DBG_TCR` has the programmed value, `DBG_CTDREQ` the counted requests
- `INTR`, `INTE`, `INTF` and `INTS`, interrupts of both cores
- Abort of a channel. The interrupt flag is set on RP2040 and not on RP2350, `CHAIN_TO` starts the next channel only after at least one transfer
- Checksums (`SNIFF`) of the selected channel: CRC-32, CRC-16, sum and parity, with all options
- Bus errors at addresses without memory or peripherals, at the SIO and above it. The registers show where it failed as on the chip: after a write error RP2040 is one transfer further than RP2350. A channel started with an error flag waits until the flag is cleared
- `HIGH_PRIORITY`, in the measured order. RP2040 follows the datasheet. On RP2350 the channels without it wait longer: nothing of them moves while the last channel with `HIGH_PRIORITY` is channel 0 or directly follows another one, for example channels 1 and 2

## Limitations

**Do not work**

- The security and MPU registers of RP2350 are stored, but have no effect
- `FIFO_LEVELS` reads 0

**Differ from the hardware**

- When transfers don't lower the level of the FIFO that requests them, 1024 of them are done at once and the next ones wait for that time
- A transfer takes one clock, on the APB 3 for a read, 4 for a write and 7 for both. There is no bus contention, also not between reads and writes of the same bank of the SRAM. Transfers without a request are done up to 1024 clocks ahead, so addresses and `TRANS_COUNT` may be ahead of the chip. The end comes at the right time, or at once if it is at most 128 clocks away
- An abort takes effect at once: `BUSY` and `CHAN_ABORT` read 0 right after it
- Peripherals that have no model are accessed with a warning instead of a bus error. POWMAN of RP2350 can be read, the chip reports a bus error

## Requests of a new peripheral

Connect a `GPIO` of the peripheral to `dma@number` and pulse it with `Blink()`, a rising edge is one request. A request is lost when no running channel waits for it.
If the peripheral has a FIFO, implement `IDataRequestSource` (`pio_interfaces.cs`) as well. The DMA then asks for the number of words that can be moved, also when a channel is started, so words that already wait are not left behind.

## Tests

- `tests/unit/dma`, `tests/unit/uart`, `tests/unit/pio/pio_dma_streams.robot`, `tests/unit/pio/pio_dma_time.robot`
- `emulation/tests/peripherals/dma`, order, bus errors and clocks
- `tests/hardware/dma_questions` and `tests/hardware/dma_bus_questions`, programs that measure the real chip
- `tests/testcases/dma`, `tests/testcases/rp2350/dma`
