# uart_questions

Measures UART behaviour that the datasheets do not settle, questions Q1-Q18 of `plans/generalization/PLAN_uart.txt`:
times, trigger levels, the receive timeout, errors, loopback, pins, flow control and DMA requests.

RP2350 was measured on two Pico Plus 2 boards (`CPUID` 0x411fd210), each time after a rescue reset. Flags, levels and
counts were the same. The measured times differed by about 0.1 bit or less. RP2040 is not measured.

Times are in bits. "Trigger" is the level selected in `IFLS`.

| Question | RP2350 |
|---|---|
| After a reset | `FR` 0x197: CTS, DSR, DCD and RI are 1, because inputs without a pin are low. `RIS` 0, `IBRD` 0, `DR` reads 0 |
| `UARTEN` = 1 when no pin has the RX function | RX is low: one break is received (`DR` 0x500, FE and BE set) |
| Q1 `BUSY` | from the write to the end of the last stop bit. With `UARTEN` = 0 or `TXE` = 0 it stays 1 while a character waits |
| Q1 `TXFE` | 1 at once when the character goes to the shift register, 0 when it has to wait |
| Q2 Places | TX 32 + 1 in the shift register, without the FIFO 1 + 1 |
| Q3 Time of a character | start + data + parity + stop bits, no gaps, up to 1/16 bit to start |
| Q3 Received character | in the FIFO 9.75 after the start of 8N1, in the middle of the last stop bit (10.8 with 8N2) |
| Q4 `TXRIS` | 0 after a reset and after `UARTEN`. Set when the level falls to the trigger: 4, 8, 16, 24, 28. Levels 5-7: never. Without the FIFO: when the waiting place gets empty, also after a single character |
| Q4 `TXRIS`, cleared | by `ICR`, or by a write above the trigger. After `ICR` it comes again only after the trigger is crossed again |
| Q5 `RXRIS` | set at 4, 8, 16, 24, 28 characters, cleared below. Levels 5-7: never. After `ICR` above the trigger the next character does not set it, going from 15 to 16 does |
| Q4, Q5 Write of `IFLS` | works as a change of the level: 10 characters in TX and a new trigger 16 set `TXRIS`, 5 in RX and a new trigger 4 set `RXRIS`, back to 16 clears it |
| Q6 `RTRIS` | only with `RTIM` = 1 in `IMSC`: the mask enables the timeout, `RIS` is 0 without it. Also without the FIFO |
| Q6 Timeout | 32 after the last character is stored, or after `RTIM` is set. A new character restarts it. A read that leaves characters and an `ICR` before it do not |
| Q6 After it | `ICR` clears it and it comes again after 32. The read of the last character clears it, other reads do not. `UARTEN` = 0 stops it |
| Q7 Overrun | the 33rd character is lost when it is complete. `OERIS` and `RSR` show it at once. `OE` in `DR` is only in the next stored character, also after a write of `RSR` |
| Q7 `RSR.OE` | stays until `RSR` is written. Reads of `DR` do not clear it. The write leaves `OERIS` in `RIS` |
| Q8 Aliases of `DR` | take one character and send one, calculated from the received one. A read at an alias and an 8-bit read of `DR` + 1 take one too |
| Q8 Aliases of `ICR` | XOR and SET clear the named bit, CLEAR does nothing |
| Q8 Aliases of `RSR` | all clear it |
| Q9 `IBRD` | works after a write of `LCR_H`, reads back at once |
| Q9 `FBRD` | works at once, not as in the datasheet |
| Q9 Both changed in a character | the data bits keep the old rate, the stop bit and the next characters have the new one |
| Q9 `IBRD` = 0 | nothing is sent, also with `FBRD` > 0. The character waits and is sent later |
| Q10 `UARTEN` or `TXE` cleared | the character is completed, the others wait |
| Q10 `FEN` 1 -> 0 | both FIFOs are emptied |
| Q11 `UARTEN` or `RXE` = 0 | a character that starts then is lost. One that has started is received. Setting the bit in 0xff receives nothing |
| Q12 Errors | FE `DR` 0x1a5, PE 0x2a5, with the bits in `RIS` at once |
| Q12 Break | one character 0x500 (BE and FE), with odd parity 0x700, for any length of at least 10.3. Then RX waits for high |
| Q12 8N2 with a low second stop bit | no error |
| Q13 FE, PE, BE in `RSR` | belong to the character that was read last, they come with its read |
| Word length | the upper bits are received as 0 |
| Q14 Loopback | the TX pin still changes, the RX pin is ignored. DTR -> DSR, RTS -> CTS, OUT1 -> DCD, OUT2 -> RI |
| Q15 TX pin | high, also in the reset and with `UARTEN` = 0, output always enabled |
| Q15 `BRK` | TX low at once on an idle line, else after the present character. `BUSY` = 1. Waiting characters start 1 bit after its end. No effect with `UARTEN` = 0 or `TXE` = 0 |
| Q15 RTS pin | high, low with `CR.RTS` = 1, also with `UARTEN` = 0 |
| Q16 `RTSEN` | RTS is high from the trigger on and low below it, `CR.RTS` has no effect. Without the FIFO the level is 1, with levels 5-7 always low |
| Q16 `CTSEN` | CTS high: the present character is completed, the next one waits with `BUSY` = 1. It starts at once when CTS goes low. Every change of CTS sets `CTSRIS` |
| Q17 DMA, TX | nothing with `UARTEN` = 0 or `TXE` = 0, even with an empty FIFO. 100 characters have no gaps |
| Q17 DMA, RX | every stored character, also below the trigger and when it came before the channel. Nothing with `UARTEN` = 0 |
| Q17 `DMAONERR` | no RX requests while an error bit is set in `RIS`, `IMSC` does not matter. A waiting channel still gets the character with the error. `ICR` starts them again |
| Q17 TX request without a write to `DR` | 4 transfers, then none |
| Q18 Write to a full FIFO | ignored |

Not measured: RP2040, IrDA, wrong baud rates of a partner, UART1.

UART0 is on GPIO16-19. The outputs of the pads are disabled (`OD`), so nothing outside of the chip is driven and no wires
are needed. Levels are read from `GPIOx_STATUS`, inputs are set with `INOVER`. Most cases use the loopback, frames with
errors are made by software on RX. Edges are found by polling, their time is known to about 0.1 bit.

A request of the UART that is sent before a reset of the DMA is lost, so the program resets the DMA first.

## On a board without a debugger

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/uart_questions -DPICO_BOARD=pico    # or pico2
cmake --build /tmp/uart_questions                      # uart_questions.uf2
```

## From SRAM with a debugger

It does not touch the flash. One file runs on both chips.

```bash
RIG_HOST=address tests/hardware/run_on_rig.sh uart_questions    # builds, runs on both boards, decodes
```
