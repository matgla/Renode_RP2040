# UART

The common implementation is `RpUartBase`
(`emulation/peripherals/uart/rp_uart_base.cs`), with `RP2040Uart` and `RP2350Uart`.
It is a PL011 made for both chips and works with the analyzers and connections of Renode.
Behaviour follows measurements on RP2350 (`tests/hardware/uart_questions`),
RP2040 is assumed to be the same.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.uart0` | `0x40034000`, interrupt 20 | `0x40070000`, interrupt 33 |
| `sysbus.uart1` | `0x40038000`, interrupt 21 | `0x40078000`, interrupt 34 |
| DMA requests | 20 and 21, 22 and 23 | 28 and 29, 30 and 31 |

Interrupts reach both cores.

## Using it

```
showAnalyzer sysbus.uart0
sysbus.uart0 WriteChar 0x41
```

`WriteChar` sends a character to the firmware. It waits in a line queue
and arrives one per character time, the first on an idle line at once.
Errors from outside, without pins:

```
sysbus.uart0 WriteFrame 0x41 true false
sysbus.uart0 SendBreakToReceiver
```

## What works

- `stdio` of the SDK, blocking reads and writes
- Character time from `clk_peri` and the divisors: IBRD works after a
  write of `LCR_H`, FBRD at once. `BUSY`, `TXFE` and `TXFF` follow the
  shift register and the 32-place TX FIFO
- RX FIFO of 32 places (1 without `FEN`), `RXFF`, overrun: the new
  character is lost, `OE` is set at once in `RIS` and `RSR` and in `DR`
  of the next stored character
- Receive, transmit and receive-timeout interrupts follow transitions of
  the level at the trigger, `ICR` clears them only. `TXRIS`/`RXRIS`
  follow `IFLS` changes as level changes
- Transfers by the DMA: RX requests are the stored characters, TX
  requests are the free places, without the enable bit or `UARTEN`,
  TX also without `TXE`. `DMAONERR` stops RX requests while an error
  is set in `RIS`
- Loopback, word lengths 5-8 bits, framing, parity, break and overrun
  errors in `DR` and `RSR`
- Pins: TX is driven high on an idle line, RTS follows `CR.RTS`

## Limitations

**Do not work**

- RX is not decoded from the pins, and TX does not emit bit edges, so
  two UARTs wired by pins do not talk to each other, and `pio/uart_rx`
  and `pio/uart_tx` do not work yet. `CTS`/`RTS` flow control and break
  on the line are not modelled: without a CTS pin the line is high
- IrDA and modem lines other than CTS and RTS

**Differ from the hardware**

- No break is received when the UART is enabled before a pin has the
  RX function. On RP2350 the RX input is low then, so the firmware gets
  one character `0x500` (break and framing error), measured with
  `tests/hardware/uart_questions`. This is left out on purpose:
  `WriteChar` and the terminals of Renode work without configured pins,
  and the break would put an extra character in front of their input
- Reset by RESETS. `uart_init` resets the block, the model keeps its
  state (`docs/todo.md`)

## Tests

- `tests/unit/uart`: receiving, DMA requests, reset, UART1, on both
  chips. Tests with the tag `robot:skip-on-failure` show the
  differences from the hardware
- `tests/hardware/uart_questions`: the behaviour measured on RP2350
- `tests/testcases/hello_world/serial`, `tests/testcases/rp2350/hello_world/serial`
- Most of the other tests read the output of the UART
