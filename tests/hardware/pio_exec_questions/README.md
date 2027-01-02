# pio_exec_questions

Measures a stalled instruction that comes from `MOV EXEC` or `OUT EXEC` while the clock divider is 1000. Runs from SRAM at `0x20010000` with the results at `0x20020000`, the flash is not changed. Only PIO0 is used, no pins.

The program is `PULL`, `MOV X, OSR`, the instruction, `MOV ISR, NULL`, `PUSH`. The state machine stalls in the instruction with an empty TX FIFO. Then the divider is restarted, a word is written and the time to the `PUSH` is measured.

## Results

Measured on 2027-01-02 on two Pimoroni Pico Plus 2 boards (RP2350B, `CPUID` 0x411fd210), two runs on each. Only the last digit of a time differs.

| Instruction | Cycles to the `PUSH` | `EXEC_STALLED` |
|---|---|---|
| `PULL` in the program | 3009 | 0 |
| `PULL [3]` in the program | 6006 | 0 |
| `PULL` by `MOV EXEC` | 3009 | 0 |
| `PULL [3]` by `MOV EXEC` | 6005 | 0 |
| `PULL` by `OUT EXEC` | 3009 | 0 |
| `PULL [3]` by `OUT EXEC` | 6006 | 0 |

- The instruction waits for the clock divider and executes its delay, like one of the program. An instruction written to `SMx_INSTR` does not wait, see [`pio_rp2350_questions`](../pio_rp2350_questions/README.md)
- `EXEC_STALLED` shows only instructions written to `SMx_INSTR`
- The model needs one cycle of the divider less in all rows (2 and 5 instead of 3 and 6), also for the plain `PULL`. Probably the first cycle after `CLKDIV_RESTART` comes too early in the model, this was not measured on its own. The test compares the rows with the first one

Not measured: RP2040.

## Running

With a rig, see `.claude/skills/hardware-measurements/SKILL.md`:

```bash
export RIG_HOST=<rig-address>
tests/hardware/run_on_rig.sh pio_exec_questions a b a b
```

Without a debugger build with `PICO_BOARD=pico2`, the results are printed on USB and UART0 every 3 seconds.
