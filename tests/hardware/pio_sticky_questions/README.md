# pio_sticky_questions

Measures `OUT_STICKY` of `EXECCTRL`. SM0 writes 5 with `OUT_STICKY`, then SM1 writes 10 to the same pins, and `PADOUT` or `PADOE` is read at once and 3000 cycles later. Runs from SRAM at `0x20010000` with the results at `0x20020000`, the flash is not changed. No pin has the function of the PIO, so nothing is driven.

## Results

Measured on 2027-01-02 on two Pimoroni Pico Plus 2 boards (RP2350B, `CPUID` 0x411fd210), the same values in all three runs.

| Question | Answer |
|---|---|
| What is held? | The last `OUT`, `SET` or `MOV` to pins or to pin directions, one for both: after `SET PINDIRS` the levels are not held any more. A side-set is not held. Instructions that do not write pins change nothing |
| When is it repeated? | In every cycle of the system clock, the clock divider does not matter. Also while the state machine is stopped or stalled |
| Another state machine writes the same pins | The one with the higher number wins in every cycle, with a held write too. A write of SM1 is visible for one cycle when SM0 holds the pins, and never when SM0 writes and SM1 holds them |
| Side-set of the same state machine | Wins in its own cycle, then the held write is back |
| `INLINE_OUT_EN` with the enable bit 0 | Ends the held write, the pins keep their levels |
| `OUT_STICKY` is cleared | Ends it, setting the bit again does not bring it back. A write made before the bit is set is not held |
| `PINCTRL` changes | The held data goes to the new pins at once, the old ones keep their levels |
| `SM_RESTART` | Ends it. `CLKDIV_RESTART` and `SM_ENABLE` = 0 do not |
| Reset of the PIO | Does not clear the instruction memory |

Not measured: RP2040, and a held `SET` when `SET_COUNT` changes.

## Running

With a rig, see `.claude/skills/hardware-measurements/SKILL.md`:

```bash
export RIG_HOST=<rig-address>
tests/hardware/run_on_rig.sh pio_sticky_questions a b a b
```

Without a debugger build with `PICO_BOARD=pico2`, the results are printed on USB and UART0 every 3 seconds.
