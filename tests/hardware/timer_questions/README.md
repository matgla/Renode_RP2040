# timer_questions

Bare-metal register measurements for RP2350 timer0. The program answers Q1-Q5
of `plans/generalization/PLAN_timer.txt`: ARMED and its aliases, raw/forced
interrupts and their aliases, alarm readback and low-32-bit matching, and a
stop/change of the Timer0 tick. It uses registers only: no flash writes and no
pin driving. It resets the timer before each case, disables the timer IRQ lines
in the NVIC, and restores the TICKS Timer0 settings at the end.

## Hardware status

No hardware result was obtained on 2027-01-01. Runs were attempted through the
rig, but board `a` was busy with `yasos.zig CI` for the whole 600 s wait and
board `b` was busy with the same CI for a 60 s wait. Thus there are no `[HW]`
answers below. The table records the explicit defaults from the datasheets and
pico-sdk; alias details and the exact border behaviour still need hardware
confirmation when the rig is available. RP2040 behaviour is assumed to be the
same and was not measured.

| Question | Default / status |
|---|---|
| Q1 ARMED | Reads the four armed bits. A plain write of 1 disarms only the named alarms; writing 0 does not arm anything. The alias default is XOR/CLEAR clear the named WC bits and SET does not clear them; not measured. |
| Q2 Interrupt state | A fired alarm sets raw INTR regardless of INTE. Default: `INTS = (INTR & INTE) | INTF`, and IRQ n follows INTS bit n. Not measured. |
| Q3 Interrupt aliases | Default: INTR is WC, INTE and INTF are RW, INTS is RO. Plain and XOR/SET/CLEAR alias behaviour still needs measurement. |
| Q4 Target and wrap | ALARMn reads the written target. Default: compare the low 32 bits; a past target does not fire immediately, and a target across the 2^32 us wrap fires at the match. The exact target == TIMELR and TIMELR + 1 write borders were not measured. |
| Q5 Tick changes | Not measured. Keep the current tick-source behaviour in this PR; do not change it without a later hardware measurement. |

The program's result struct has 87 words including `cpuid` and the completion
magic. `measure.sh` reads all of them; `decode.py` prints the names from
`timer_questions.h` and reports `NOT COMPLETE` for missing or interrupted runs.

## On a board without a debugger

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/timer_questions -DPICO_BOARD=pico2
cmake --build /tmp/timer_questions
```

## From SRAM with a debugger

It does not touch the flash. With a CMSIS-DAP probe and a free board, build and
run directly:

```bash
arm-none-eabi-gcc -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding -nostdlib \
    -T ram.ld main_ram.c timer_questions.c -lgcc -o ram.elf
./measure.sh "$PWD/ram.elf" > result.txt
python3 decode.py result.txt
```

The last word is `0x600dd00d` when the measurement completed.
