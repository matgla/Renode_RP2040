# SPI

The model `PL022` (`emulation/peripherals/spi/rp2040_spi.cs`) is a master that changes the pins bit by bit, so it can work with a [PIO](pio.md). The controllers are `sysbus.spi0` and `sysbus.spi1`, only on RP2040.

The controller of the flash is another one, see [Flash and XIP](flash.md).

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.spi0` | `0x4003c000`, interrupt 18 | ❌ |
| `sysbus.spi1` | `0x40040000`, interrupt 19 | ❌ |
| DMA requests | ❌ | ❌ |

## Connecting a device

A device has to work on the pins SCK, TX, RX and CS, for example as a model with `IGPIOReceiver` connected in the `.repl` file. Pins can also be connected with each other, see [redirected SPI pins](../../tests/testcases/pio/clocked_input/raspberry_pico_with_redirected_spi.repl).

SPI models of Renode (`ISPIPeripheral`) can be registered at `spi0`, but the controller never sends them anything.

## What works

- Transfers of 4 to 16 bits, 8-word FIFOs, loopback
- Interrupts: receive, transmit, timeout and overrun
- Frequency from `clk_peri` and both dividers

## Limitations

**Do not work**

- DMA: `SSPDMACR` does not exist and the requests are not connected, a transfer paced by SPI never ends
- Slave mode
- Models with the interface `ISPIPeripheral`
- 8 and 16-bit accesses to the registers

**Differ from the hardware**

- `CPOL`, `CPHA` and the frame format are stored, but every transfer is done in mode 0 of the Motorola format
- The CS pin is not driven by the controller. Firmware that sets CS with SIO, as the examples of the SDK do, works
- A bit takes two periods of the configured frequency, so transfers are 2 times slower
- Data are sent also when the controller is disabled (`SSE` = 0)
- A pin that changes its function from SPI directly to another one, without `GPIO_FUNC_NULL` between them, is still changed by SPI transfers

## Tests

- `tests/unit/spi`, `emulation/tests/peripherals/spi`
- `tests/testcases/pio/clocked_input`
