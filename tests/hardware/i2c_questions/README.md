# i2c_questions

Measures what the datasheets leave open about the I2C controllers: flags, FIFOs and the bus after errors, slave mode, requests to the DMA,
and the time of SCL. I2C0 is the master on GPIO4 and 5, I2C1 the slave on GPIO6 and 7. No wires are needed: the processor connects both pairs
by forcing the input of a pin low (`INOVER`) while the pad of its partner is low. Nothing should be connected to GPIO4-7.

Measured on a Pico H and a Pico 2 H by OyasanBa2, from SRAM, `clk_sys` and `clk_peri` 12 MHz. 262 of the 278 rows are equal on both chips. The
others are `IC_COMP_VERSION` (RP2040 `0x3230312a`, RP2350 `0x3230332a`), 14 times that differ by less than 2 % and `START_DET`
right after the first command (`write_at_once_flags`), probably because the slower processor of RP2040 reads it later.

| Question | Measured |
|---|---|
| Registers that can be written while enabled (`writable_while_enabled`) | `IC_INTR_MASK`, `IC_RX_TL`, `IC_TX_TL`, `IC_SLV_DATA_NACK_ONLY`, `IC_DMA_CR`, `IC_DMA_TDLR`, `IC_DMA_RDLR`, `IC_ACK_GENERAL_CALL` |
| Smallest values (`zeros_*`) | `*_HCNT` 6, `*_LCNT` 8, `IC_FS_SPKLEN` 1. Speed 0 in `IC_CON` becomes 2 |
| `IC_DMA_TDLR` and `IC_DMA_RDLR` (`dma_tdlr_values`, `dma_rdlr_values`) | A write is ignored if its lowest byte is above 15 |
| When is the DMA requested? (`dma_tx_level_*`, `dma_rx_level_*`) | While there is room in the TX FIFO or data in the RX FIFO, whatever these levels are. Not while disabled |
| DMA after an abort (`dma_tx_abort`) | Goes on, also before `TX_ABRT` is cleared. The words are lost |
| `TX_ABRT` | Holds the TX FIFO empty until it is cleared. The number of flushed commands in `IC_TX_ABRT_SOURCE` stays after that |
| A slave writes before the master has asked (`early_word_*`) | `TX_ABRT` with `ABRT_MASTER_DIS`, the word is lost |
| The master takes less than the slave has written (`extra_*`) | `TX_ABRT` with `ABRT_SLVFLUSH_TXFIFO` |
| RX FIFO is full (`full_*`, `master_full_*`) | `RX_FIFO_FULL_HLD_CTRL` = 0: new bytes are lost, with an acknowledge. 1: SCL is held, a master does not begin the next read |
| `IC_DATA_CMD` of an empty FIFO | The next entry of the memory, data read long ago |
| Change of the direction with RESTART disabled (`turn_no_restart_*`) | STOP and START, no abort |
| 10-bit read with RESTART disabled (`ten_bit_no_restart_*`) | Both address bytes are sent, then `ABRT_10B_RD_NORSTRT` |
| `TX_EMPTY` with `TX_EMPTY_CTRL` (`tx_empty_control`) | Set after the byte of the last command taken from the FIFO, then it stays |
| ABORT while SCL is held (`abort_hold_*`) | STOP, `ABRT_USER_ABRT` |
| The master is disabled without STOP (`disable_hold_*`) | `IC_ENABLE_STATUS` stays 1 and SCL low, new commands are ignored |
| The master is disabled in the last byte (`disable_busy_*`) | The transfer ends with STOP, then all flags are cleared |
| The slave is disabled between two bytes (`disable_slave_*`) | It does not acknowledge the next one, `IC_ENABLE_STATUS` is 6 in the end |
| Period of SCL (`time_*`) | `HCNT + LCNT + SPKLEN + 8`, and 2-4 cycles more with the internal pull-ups |

With I2C1 wired to I2C0 (`WiredTo`) the model gives the same values, apart from the limitations listed in
[I2C](../../../docs/peripherals/i2c.md) and the counter of the DMA (`DBG_CTDREQ`).

Rows named `dma_tx_level_*_flags` are read while the connection is stopped and tell nothing.

## On a board

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/i2c_questions -DPICO_BOARD=pico2
cmake --build /tmp/i2c_questions
```
