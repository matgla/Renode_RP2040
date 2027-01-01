# UART

The common implementation is `RpUartBase`
(`emulation/peripherals/uart/rp_uart_base.cs`), with `RP2040Uart` and `RP2350Uart`.
It is a PL011 made for both chips and works with the analyzers and connections of Renode.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.uart0` | `0x40034000`, interrupt 20 | `0x40070000`, interrupt 33 |
| `sysbus.uart1` | `0x40038000`, interrupt 21 | `0x40078000`, interrupt 34 |
| DMA requests | 20 and 21, 22 and 23 | 28 and 29, 30 and 31 |

## Using it

```
showAnalyzer sysbus.uart0
sysbus.uart0 WriteChar 0x41
```

`WriteChar` sends a character to the firmware.

## What works

- `stdio` of the SDK, blocking reads and writes
- Receive and transmit interrupts
- Transfers by the DMA, transmission paced by the baud rate
- Parity and stop bits are reported to the connected device

## Limitations

**Do not work**

- Signals on the pins: characters go directly to the connected device, so a [PIO](pio.md) or an LED on the TX pin sees nothing. The function of the pins is not checked either
- Loopback: characters are lost
- Flow control with RTS and CTS, break, IrDA
- Receive timeout interrupt, framing, parity, break and overrun errors

**Differ from the hardware**

- A character is sent at once, `BUSY` and `TXFF` are never set
- The receive FIFO has 1 place for `RXFF` and the interrupt level instead of 32. No character is lost when it is full
- The baud rate is calculated from 24 MHz and not from `clk_peri`, and without the fractional divider. It matters only for the speed of DMA transfers and for `BaudRate` in the console
- Words of 5 and 6 bits are sent as 8 bits with a warning

## Tests

- `tests/unit/uart`: receiving, DMA requests, reset, UART1
- `tests/testcases/hello_world/serial`, `tests/testcases/rp2350/hello_world/serial`
- Most of the other tests read the output of the UART
