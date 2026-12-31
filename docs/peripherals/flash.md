# Flash and XIP

Firmware is executed directly from `sysbus.flash0`, a mapped memory. On RP2040 the bootrom and the flash functions of the SDK use the controller `RP2040XIPSSI` (`emulation/peripherals/spi/rp2040_xip_ssi.cs`) with the flash model `W25QXX` (`emulation/externals/w25q16.cs`), which changes the same memory.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Execution from flash | ✅ | ✅ |
| Controller | `sysbus.xip_ssi` at `0x18000000` | ❌ (QMI) |
| Erase and program | ✅ | ❌ |
| DMA requests | 38 and 39 | ❌ |
| XIP cache, counters, streaming | ❌ | ❌ |
| Cache as SRAM | ❌ | ❌ |
| Second chip select, PSRAM | not in the chip | ❌ |

## What works on RP2040

- `flash_range_erase` and `flash_range_program`
- Standard, dual and quad reads, also in the continuous mode used by the second stage
- Reads by the DMA through the SSI, as in the example `flash/ssi_dma`
- Erase of 4, 32 and 64 kB

## Limitations

**Do not work**

- Flash programming on RP2350
- Flash identification: JEDEC ID, unique ID and SFDP read 0, so `flash_get_unique_id` and `pico_get_unique_board_id` give zeros
- Status registers of the flash
- XIP control registers, cache as SRAM at `0x15000000`, streaming
- Transmit-only and EEPROM modes of the SSI, its interrupts, error flags and thresholds

**Differ from the hardware**

- There is no cache: every read has the same speed, and data are never old
- Programming replaces bytes. A real flash can only change bits from 1 to 0, so a missing erase is not noticed
- Erase of the whole chip fills the memory with 0 and not `0xff`
- Erase and program take no time
- Firmware can write to the flash addresses directly, this changes the flash
- Reads of the flash while it is being programmed work. On a real chip they crash

## Tests

- `tests/unit/ssi`
- `tests/testcases/flash`
