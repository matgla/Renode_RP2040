# pwm_questions

Measures PWM behaviour that the datasheets do not settle:

- whether `TOP` and `CC` written while a slice is disabled wait for a wrap,
- how `INTR`, `INTE` and `INTF` make `INTS` and the interrupt,
- the phase of the clock divider and the two ends of the phase-correct mode,
- `PH_ADV` and `PH_RET` of a disabled slice, the aliases of `INTR`, narrow writes,
- the clock divider in the edge modes of the B input.

RP2350 was measured on a Pico Plus 2 (`CPUID` 0x411fd210), twice with the same result, each time
after a rescue reset. RP2040 is not measured.

| Question | RP2350 |
|---|---|
| `TOP` written with `EN` = 0 | used from the start, also when the slice was stopped in the middle of a period |
| `CC` written with `EN` = 0 | used from the start only if `CTR` is 0 when the slice starts, otherwise after the next wrap |
| `TOP`, `CC` written while running | used after the next wrap, also when they are written while `CTR` is 0 |
| Output of a disabled slice | keeps its level, also when `CC` or `CTR` is written. Follows `A_INV` at once |
| `CTR` above `TOP` | counts on, there is no wrap at `TOP` |
| `INTS` | `(INTR & INTE) \| INTF`. `INTF` raises the interrupt and does not change `INTR` |
| Aliases of `INTR` | CLEAR and XOR clear the named bit, SET keeps it |
| `PH_ADV` with `EN` = 0 | every write moves `CTR` by one, the bit reads 0 afterwards. The output takes the level of the count that is left, `CC` is latched when that is 0 |
| `PH_RET` with `EN` = 0 | reads 1, it waits for a count |
| Clock divider | the first count comes at once after a start, a stop clears the phase |
| Clock divider and edges of B | the edges are divided too. The first one counts at once, then the divider is `FRAC` + 15 sixteenths ahead: with 2.5 the edges 0, 2, 4, 7, 9, 12, 14 count. B high at the start is not an edge |
| Phase-correct mode | two counts at `TOP` and two at 0. `INTR` is set by the second count at 0. It works with `TOP` = 0 |
| 8- and 16-bit writes | the value is replicated over the register. At `+0x4000` the other lanes are 0 |

GPIO16 (PWM0 A) gets the PWM function with its output disabled by `OEOVER`, so nothing is driven.
The level is read from `OUTTOPAD`. GPIO17 (PWM0 B) gets its input from `INOVER`.

The model gives the same results, apart from a few cycles in the measured times, `+0x4000`,
which it does not have, and the edges of B: the model of GPIO only stores `INOVER`. The unit tests
repeat them with pins driven from outside.

## On a board without a debugger

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/pwm_questions -DPICO_BOARD=pico    # or pico2
cmake --build /tmp/pwm_questions                      # pwm_questions.uf2
```

## From SRAM with a debugger

It does not touch the flash. One file runs on both chips.

```bash
arm-none-eabi-gcc -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding -nostdlib -T ram.ld \
    main_ram.c pwm_questions.c -lgcc -o ram.elf
./measure.sh "$PWD/ram.elf"    # RP2350 with a CMSIS-DAP probe
```

`measure.sh` prints `struct pwm_results`: the words after `cpuid` are in the order of
`PWM_RESULTS` in `pwm_questions.h`, the last one is `0x600dd00d`.
