# clocks_questions

Measures behaviour of the clocks that the datasheets do not settle:

- Q2: what `CLK_SYS_SELECTED` shows while resus holds `clk_sys` on `clk_ref`,
- Q3: whether `BADWRITE` of XOSC and ROSC (type WC) is cleared only by a write of 1, and what
  the XOR, SET and CLEAR aliases do to it,
- which writes to XOSC and ROSC set `BADWRITE`,
- `clk_peri` of RP2350 with an integer divider of 0.

RP2350 was measured on a Pico Plus 2 (`CHIP_ID` 0x20004927), twice with the same result, each time
after a rescue reset. RP2040 is not measured.

| Question | RP2350 |
|---|---|
| Q2, `SELECTED` during resus | `0x1` (`clk_ref`), also after the cause is gone, until `CLEAR` |
| `FRCE` with `ENABLE` = 0 | nothing happens. `ENABLE` = 0 also ends a resus |
| `FRCE` and `CLEAR` together | `FRCE` wins, `RESUSSED` stays 1 |
| Q3, plain write to `STATUS` | only a 1 clears `BADWRITE` |
| Aliases naming the bit | CLEAR and XOR clear `BADWRITE`, SET keeps it. PLL `LOCK_N` (`CS` and `INTR`) is the same |
| Aliases naming another bit | keep `BADWRITE` |
| Invalid `DORMANT`, `CTRL.ENABLE`, `CTRL.FREQ_RANGE`; ROSC also `FREQA`, `FREQB`, `PHASE`, `DIV` | set `BADWRITE` |
| Another invalid write while any register of the oscillator holds an invalid value | `BADWRITE` is not set again |
| ROSC after a reset | `BADWRITE` is 1 and `CTRL.FREQ_RANGE` = 0xaa0 is an invalid value |
| Invalid values of `CTRL`, `DORMANT` and `DIV` | read back as written |
| `clk_peri` with `DIV` = 0 | divided by 4 |

The model follows this table on both chips. The rows on `FRCE` with `CLEAR`, `ENABLE` = 0 ending a
resus, `LOCK_N` and reading back were measured by register writes from OpenOCD, the program does not
have them.

## Build and run

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/clocks_questions -DPICO_BOARD=pico2    # or pico
cmake --build /tmp/clocks_questions                       # clocks_questions.uf2
```

Hold BOOTSEL, connect the board and copy `clocks_questions.uf2` to it. The program runs from SRAM:
the flash is not changed, and after a power cycle the board runs its old program again. Add
`-DIN_FLASH=ON` to put it into the flash.

The results are printed every 3 s on USB (`/dev/ttyACM0`) and UART0 (GPIO0, 115200). The last
lines answer Q2 and Q3.

With a debugger: reset and halt the chip (on RP2350 with the rescue reset), load
`clocks_questions.elf` built for SRAM, resume from its entry point and read the variable `results`.
Its `done` is `0x600dd00d` at the end.

The program stops PLL SYS to start resus, and restores all clocks before it prints. When nothing
is printed the chip did not come back from one of the measurements: `results` shows which one.
