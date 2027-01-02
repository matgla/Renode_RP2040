# pio_rp2350_questions

Measures what the datasheet of RP2350 leaves open about the new functions of its PIO: the exact cycles between the blocks, the RX FIFO
used as registers in cases that the datasheet calls undefined, and what the processor sees right after a write to `SMx_INSTR`.
The blocks measure each other, no wires are needed. GPIO2-5 and GPIO18-21 are driven, nothing should be connected to them.

Measured on a Pico 2 H by OyasanBa2, from SRAM, `clk_sys` and `clk_peri` 12 MHz. The model gives the same values for all rows, apart from
entries of the RX FIFO that were never written (not defined after power-up).

| Question | Measured |
|---|---|
| When is a flag of a neighbour visible? | In the next cycle, like an own one (`seen_*` 0xf8: set in cycle 16, read in 14-21) |
| A flag is set and cleared in the same cycle | It is set, also if another block clears it (`conflict_*`) |
| `WAIT JMPPIN` | As fast as `WAIT GPIO`: one cycle faster than `WAIT PIN`, the same with the synchronizer bypassed |
| Start with `NEXT_PIO_MASK` and `PREV_PIO_MASK` | All blocks in the same cycle (`start_edges`) |
| `FSTAT` with `FJOIN_RX_PUT` or `FJOIN_RX_GET` | RX empty, not full |
| `PUSH` with `FJOIN_RX_PUT` or `FJOIN_RX_GET` | Never stalls. Writes one entry with `FJOIN_RX_PUT`, otherwise the word is lost |
| Entries after a reset or a change of `FJOIN` | Not cleared. A change of `FJOIN` does not restart the position of the next word |
| Entries used by joined FIFOs | Words 0-3 of 8 with `FJOIN_RX`, 4-7 of 8 with `FJOIN_TX` |
| Processor reads `RXFx_PUTGETy` with `FJOIN_RX_GET` | The entry selected by Y of the state machine |
| `MOV OSR, RXFIFO[]` and `MOV RXFIFO[], ISR` | OSR is full afterwards, the shift count of the ISR stays |
| `INLINE_OUT_EN` | Applies to `OUT PINDIRS` and `MOV PINDIRS` as well |
| Write to `SMx_INSTR`, then a read | The next instruction of the core already sees the result (RP2040: the old state) |
| When does autopull refill the OSR after `OUT`? (`refill_*`, `late_*`) | At once if the threshold is met exactly, also if the state machine is stopped. After more bits in the next cycle of the clock divider that has no `OUT` |
| A word arrives while the OSR is empty (`slow_refill_of_empty_osr`) | It is taken in the next cycle of the clock divider |
| `OUT` with an empty OSR in a program (`out_cycles*`) | Pulls and takes one cycle more, unless a delay or another instruction is in between |
| Autopush (`autopush_*`) | At once, also after more bits than the threshold |
| An instruction written to `SMx_INSTR` stalls (`slow_*_completes`) | It completes without waiting for the clock divider |
| `SMx_ADDR` during `IRQ WAIT` | The next address already. Instructions written to `SMx_INSTR` do not change it, apart from jumps (`irq_wait_address*`, `resume*`) |
| `OUT NULL, 32` in a loop until the TX FIFO is empty (`drain*`, `resume*`) | With a threshold of 32 the last word stays in the OSR, with 16 it does not |

## On a board

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/pio_rp2350_questions -DPICO_BOARD=pico2
cmake --build /tmp/pio_rp2350_questions
```
