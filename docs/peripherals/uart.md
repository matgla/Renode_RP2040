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
- Receive and transmit interrupts follow transitions of the level at the
  trigger, also when a write of `IFLS` moves it. Without the FIFO `TXRIS`
  is set when the waiting place gets empty. `ICR` clears them only
- The receive timeout comes 32 bits after the last character, only with
  `RTIM` in `IMSC`. `ICR` before it does not restart it
- `FEN` 1 -> 0 empties both FIFOs
- Transfers by the DMA: RX requests are the stored characters, TX
  requests are the free places. There are none without the enable bit or
  with `UARTEN` = 0, for TX also with `TXE` = 0. `DMAONERR` stops RX
  requests while an error is set in `RIS`, `ICR` starts them again
- Word lengths 5-8 bits. Framing, parity, break and overrun errors in
  `DR`, `RSR` and `RIS`. A write of `RSR` does not clear `RIS`
- Loopback, with RTS, DTR, OUT1 and OUT2 connected to CTS, DSR, DCD and RI
- TX pin: every bit of a character with its own time, high on an idle line
  and low in a break (`BRK`)
- RX pin: every bit is sampled once in its middle, the character is in the
  FIFO in the middle of the last stop bit. Framing and parity errors and
  breaks come from the line
- Two UARTs wired by pins talk to each other, and a UART and a PIO in both
  directions, see [Connecting pins](#connecting-pins)
- RTS: follows `CR.RTS`. With `RTSEN` it is high from the level of `RXIFLSEL`
  on and `CR.RTS` has no effect
- CTS: the level of the pin is in `FR`, a change sets `CTSRIS`, and with
  `CTSEN` a high level stops the next character. Without a CTS pin the
  line is low

## Limitations

**Do not work**

- IrDA and modem lines other than CTS and RTS

**Differ from the hardware**

- A character from the RX pin and its interrupt may come up to one quantum
  late, the same as the change of RTS that it makes. With flow control a
  quantum has to be shorter than the time of the free places in the FIFO
- A core that polls pins or a PIO may be ahead of the other one within a
  quantum. A character that the other core sends then starts a little later
- An edge made by a PWM belongs to the moment in which the PWM is simulated,
  not to its own cycle
- Software that reads the level of the TX pin sees it as it was at the last
  access to the UART or at the end of the last quantum
- No break is received when the UART is enabled before a pin has the
  RX function. On RP2350 the RX input is low then, so the firmware gets
  one character `0x500` (break and framing error), measured with
  `tests/hardware/uart_questions`. This is left out on purpose:
  `WriteChar` and the terminals of Renode work without configured pins,
  and the break would put an extra character in front of their input
- A change of CTS starts a waiting character at the end of the quantum
- A character received in loopback or from Renode is in the FIFO at the end
  of its stop bit, on RP2350 0.25 bit earlier
- Characters sent in loopback do not reach the terminals of Renode
- `DMAONERR`: a channel that already waits does not get the character with
  the error, on RP2350 it does

## Connecting pins

A wire is a connection of GPIO pins in the board file. TX of UART0 on GPIO0 to
RX of UART1 on GPIO5 and back, with the flow control of one direction:

```
gpio:
    0 -> gpio@5
    4 -> gpio@1
    7 -> gpio@2
```

The firmware has to select the UART function for these pins. Characters from
`WriteChar` are accepted also then, whatever the pin does. When both come at
the same time, both are received and the log has a warning.

## Tests

- `tests/unit/uart`: receiving, DMA requests, reset, UART1, on both
  chips, times, trigger levels, errors, loopback, CTS and break.
  `*_pins_unit_tests.robot`: every format between two UARTs, 256 characters in
  both directions, flow control with a slow reader, formats and changes in a transfer
- `tests/testcases/uart`, `tests/testcases/rp2350/uart`: `hello_uart`, `uart_advanced`
- `tests/testcases/pio/uart_rx`, `uart_tx` and the same of RP2350: a UART and a PIO
- `tests/hardware/uart_questions`: the behaviour measured on RP2350
- `tests/testcases/hello_world/serial`, `tests/testcases/rp2350/hello_world/serial`
- Most of the other tests read the output of the UART
