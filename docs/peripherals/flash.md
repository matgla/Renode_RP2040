# Flash and XIP

Firmware is executed directly from `sysbus.flash0`, a mapped memory. The bootrom and the flash functions of the SDK use a controller, `RP2040XIPSSI` (`emulation/peripherals/spi/rp2040_xip_ssi.cs`) or `RP2350QMI` (`emulation/peripherals/spi/rp2350_qmi.cs`), with the flash model `W25QXX` (`emulation/externals/w25q16.cs`), which changes the same memory.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Execution from flash | ✅ | ✅ |
| Controller | `sysbus.xip_ssi` at `0x18000000` | `sysbus.qmi` at `0x400d0000`, direct mode |
| Erase and program | ✅ | ✅ |
| DMA requests | 38 and 39 | ❌ |
| XIP cache, counters, streaming | ❌ | ❌ |
| Cache as SRAM | ❌ | plain memory at `0x13ffc000` |
| Second chip select, PSRAM | not in the chip | ❌ |

## What works

- `flash_range_erase` and `flash_range_program`
- Erase of 4, 32 and 64 kB and of the whole chip
- JEDEC ID and status register 1
- RP2040: standard, dual and quad reads, also in the continuous mode used by the second stage
- RP2040: reads by the DMA through the SSI, as in the example `flash/ssi_dma`

## Limitations

**Do not work**

- RP2350: address translation, timing and formats of `M0` and `M1` (only stored), `AUTO_CS0N`
- Unique ID and SFDP read 0, so `flash_get_unique_id` gives zeros, and `pico_get_unique_board_id` on RP2040. On RP2350 the board ID comes from the [OTP](otp.md)
- Status registers 2 and 3 of the flash
- XIP control registers, cache as SRAM at `0x15000000`, streaming
- Transmit-only and EEPROM modes of the SSI, its interrupts, error flags and thresholds

**Differ from the hardware**

- There is no cache: every read has the same speed, and data are never old
- Programming replaces bytes. A real flash can only change bits from 1 to 0, so a missing erase is not noticed
- Erase and program take no time
- Firmware can write to the flash addresses directly, this changes the flash
- Reads of the flash while it is being programmed work. On a real chip they crash

## Tests

- `tests/unit/ssi`, `tests/unit/boot`
- `tests/testcases/flash`, `tests/testcases/rp2350/flash`
