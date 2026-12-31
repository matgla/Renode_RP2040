# DMA

The model `RPDMA` (`emulation/peripherals/dma/rpdma.cs`) is `sysbus.dma`, only on RP2040. RP2350 has no DMA in the simulation: writes are lost and `dma_channel_wait_for_finish_blocking` returns at once without any data moved.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Address | `0x50000000` | ❌ |
| Channels | 12 | ❌ (16 in the chip) |
| Interrupts | ❌ | ❌ |

Transfer requests (DREQ) of RP2040:

| Request | State |
| :--- | :--- |
| PIO0, PIO1 (0-15) | ✅ |
| UART0 (20, 21), UART1 (22, 23) | ✅ |
| ADC (36) | ✅ |
| SSI (38, 39) | ✅ |
| Permanent (`0x3f`) | ✅ |
| PWM wrap (24-31) | ✅ |
| SPI, I2C, XIP stream | ❌, the transfer never ends |
| Timers of the DMA (`0x3b`-`0x3e`) | ❌, the transfer never ends |

## What works

- 8, 16 and 32-bit transfers, address increment, rings
- Chaining and control blocks, `MULTI_CHAN_TRIGGER`, null triggers
- Abort of a channel
- Checksums: CRC-32, CRC-16, sum and parity
- `INTR`, so software can poll for the end of a transfer

## Limitations

**Do not work**

- Interrupts: `INTE` and `INTF` do not exist, `INTS` reads 0, and DMA_IRQ_0 and DMA_IRQ_1 are not connected to the cores
- XOR, SET and CLEAR aliases of the channel registers: writes are lost with a warning. The aliases of the common registers work
- Byte swap (`BSWAP` in `CTRL`), data are copied without it
- `TIMER0`-`TIMER3`, `FIFO_LEVELS`, `N_CHANNELS` and the debug registers

**Differ from the hardware**

- A transfer without a DREQ is done at once. A paced one moves a unit per request
- `TRANS_COUNT` reads the programmed value and not the remaining one
- The channel selected in `SNIFF_CTRL.DMACH` is ignored, every channel with `SNIFF_EN` is counted
- Priority has no effect, bus errors are never reported
- An access to an address without memory does not stop the channel

## Tests

- `tests/unit/dma`, `tests/unit/pio/pio_dma_streams.robot`, `tests/unit/pio/pio_dma_time.robot`
- `tests/testcases/dma`
