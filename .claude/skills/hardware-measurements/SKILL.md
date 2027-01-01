---
name: hardware-measurements
description: How to check on a real chip what a model should do - writing a tests/hardware/<name>_questions program, running it on the RP2350 boards of the rig, and using the result in a plan and in tests. Use when writing any plan in plans/, before putting an expected value into a test, and whenever the datasheet is silent, unclear, or is the only source.
---

# Measurements on hardware

Expected values come from hardware whenever it can answer. The datasheet can be wrong: on RP2350
`FCS.THRESH` of the ADC does not delay the DMA request, although the datasheet says so.

## 1. Every plan contains this

- A section with numbered questions (Q1, Q2 ...): everything a test will expect that the datasheet does
  not settle, or that only the datasheet says. Write a default answer for what cannot be measured.
- Step 1 of the plan is the measurement and the reproductions, before any change in the model.
- The source of each fact: `[HW]` measured, `[DS]` datasheet, `[SDK]` pico-sdk, `[RUN]` seen in Renode,
  `[CODE]` only read from the code. `[CODE]` is a guess until it is run.
- Each expected value in the table of tests has a question or a source behind it.
- What was not measured, and why. The rig has only RP2350 (RP2350B, 80 pins), no RP2040.

When an answer differs from the plan, correct the plan first: bugs, design, expected values.

## 2. Write the program

Copy the layout of `tests/hardware/adc_questions`:

| File | Content |
|---|---|
| `<name>_questions.h` | the list of results (`X(field, "text")`) and the struct |
| `<name>_questions.c` | the measurement, only registers, both chips, no SDK |
| `main_ram.c`, `ram.ld` | start from SRAM at `0x20010000`, results at `0x20020000` |
| `main_pico.c`, `CMakeLists.txt` | the same with the SDK, for a board without a debugger |
| `measure.sh` | runs on the rig, the last `mdw` has to read the whole struct |
| `decode.py` | prints the results with their names |
| `README.md` | the answers as a table, what was measured, what was not |

Rules:

- Do not write the flash. The boards belong to another project, whose firmware is in it.
- Do not drive pins. Something may be connected: isolate the pads, disable the outputs, set inputs with
  `INOVER`, read levels from `GPIOx_STATUS`.
- Reset the block before every case, and the DMA too. A channel left running by the previous case takes the
  data of the next one.
- An access to a peripheral with its own slow clock waits for it (6-8 cycles of `clk_adc`), so polling makes
  times longer. Read once after a delay and scan the delay. Measure a period over many events.
- Wait until a transfer has ended before reading the count, or read it twice.
- Measure the exact sequence that the tests use. Setting `EN` and `START_ONCE` in one write looks the same as
  two writes, but the ADC loses the start.
- The last word is a magic number, so an interrupted run is visible.

## 3. Run it

    export RIG_HOST=<address>        # not in this public repository, ask the owner
    tests/hardware/run_on_rig.sh adc_questions            # once on each board
    tests/hardware/run_on_rig.sh adc_questions b b a      # boards to use, in this order

The script builds the program, copies it, takes the lock of each board (`yasos-board run`), runs
`measure.sh` and saves the decoded results in `output/hardware/<name>/`. It prints the differences between runs.

- Never start `openocd` on the rig without `yasos-board run`: it takes the lock and selects the probe. CI of the
  other project uses the same boards, a busy board is waited for.
- `measure.sh` resets the board at the end, so its own firmware starts again. Check `restore rc=0`.
- At least two runs, on both boards. Flags, levels and counts must be equal. Analog values and the last digit of
  a time may differ, anything else is a race in the program.
- `NOT COMPLETE`: the program hangs, or `mdw` in `measure.sh` is too short. The script checks the length.

## 4. Use the result

1. Write the table in `README.md` of the program and the short answers in the plan.
2. Calculate the expected values of the tests from the answers, do not take them from the datasheet or from the
   output of the model. Check borders: a first event can be one period later than you think.
3. A reproduction must fail on the assertion and with the value of the plan, see `running-tests`.
4. Look also at the tests that pass today: would they still pass on hardware?
5. In the code and in `docs/peripherals/` say what is measured and that RP2040 is assumed to be the same.
