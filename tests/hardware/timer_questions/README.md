# timer_questions

Bare-metal register measurements for RP2350 timer0. The program answers Q1-Q5
of `plans/generalization/PLAN_timer.txt`: ARMED and its aliases, raw/forced
interrupts and their aliases, alarm readback and low-32-bit matching, and a
stop/change of the Timer0 tick. It uses registers only: no flash writes and no
pin driving. It resets the timer before each case and disables the timer IRQ
lines in the NVIC. After a rescue reset the bootrom has not started the tick
generators, so the program starts TICKS Timer0 itself (`CYCLES` = 12) and
restores its settings at the end. Timer1 is not measured and is assumed to
behave like timer0.

## Results

Measured on 2027-01-01 on both Pimoroni Pico Plus 2 boards of the rig
(RP2350B, `CPUID` 0x411fd210), twice on each (a, b, a, b). All four runs are
complete and equal; only "Q5 counter before stopping tick" is 0x2 or 0x3, a
time. RP2040 is not measured and is assumed to be the same. Timer1 is not
measured and is assumed to behave like timer0.

After the rescue reset TICKS Timer0 has `CTRL` = 0 and `CYCLES` = 0: the timer
does not count until the tick is started.

| Question | Answer [HW] |
|---|---|
| Q1 ARMED | Reads the armed alarms (0x3 after arming 0 and 1). With all four armed: plain 0 gives 0xf, plain 1 gives 0xe, plain 5 gives 0xa. The SET, XOR and CLEAR aliases of 5 all give 0xa: every alias disarms the named alarms, also SET. |
| Q2 Interrupt state | A fired alarm sets INTR also with INTE = 0. INTS = (INTR & INTE) \| INTF for every alarm and combination, and the NVIC pending bit follows INTS. After INTR is cleared and the pending bit cleared, it stays 0: the line drops. |
| Q3 Interrupt aliases | INTR (all set): plain 0 gives 0xf, plain 5 gives 0xa, SET of 5 gives 0xf (clears nothing), XOR and CLEAR of 5 give 0xa. INTE and INTF are ordinary RW registers through all aliases (5 then 0xa: plain 0xa, SET 0xf, XOR 0xf, CLEAR 0x5). INTS ignores writes through all aliases. |
| Q4 Target and wrap | ALARMn reads the written target. A target 100 us in the past does not fire and stays armed. With the counter at 0xfffffff0 and target 0x10 the alarm waits and fires after the wrap. A target equal to TIMELR fires at the write, also with PAUSE set; TIMELR + 1 fires only after the next tick. |
| Q5 Tick changes | With TICKS Timer0 stopped the counter stops and the alarm stays armed. After a restart (with another `CYCLES`) the counter continues from the same value and the alarm fires. |

The program's result struct has 88 words including `cpuid` and the completion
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
