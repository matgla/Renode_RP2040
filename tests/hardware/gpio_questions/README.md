# gpio_questions

Bare-metal register measurements for Q1-Q14 of
`plans/generalization/PLAN_gpio.txt`. Register names, offsets and override
meanings are **[DS]** from the pico-sdk headers; values below are **[HW]**
from the rig.

## Measurement provenance and limitations

Measured on 2027-01-01 on both Pimoroni Pico Plus 2 boards of the rig
(RP2350B stepping A2, `CPUID` 0x411fd210, `SYSINFO.CHIP_ID` 0x20004927), in the order
`a b a b`. All four runs completed, were identical, and ended with
`restore rc=0`. Results are in `output/hardware/gpio_questions/run1_a.txt`
through `run4_b.txt`.

* RP2040 hardware was not measured; RP2040 values remain assumptions or
  datasheet/SDK values.
* `PROC1_INTS` and the summary registers were measured, but core 1's own NVIC
  pending bits were not readable by this core-0 program.
* An actual dormant power-down/wake was not tested; Q12 only measures the
  dormant-wake registers and summaries.
* Q14 runs only from SRAM. The flash-resident SDK build leaves it
  `GPIO_UNMEASURED` (`0xdeadc0de`), because instruction fetches must not read
  flash while SS `INOVER` is changed.
* The output latch of ISO was not measured, the pin would have to be driven.
* This is the second version of the program. In the first one erratum E9 kept the
  pin high from one case to the next (Q3, Q6, Q8, Q11), and the ISO case of Q10
  enabled the output before ISO latched it, so GPIO16 was most likely driven high.
* Raw edge flags are acknowledged during the run and cleared by the final
  reset in `measure.sh`; other saved RW registers are restored where practical.

## Safety and scope

`gpio_questions.c` uses direct MMIO only. It does not write flash and does not
drive a pin. In every bank-0 case GPIO16/17 have `OD=1` or `OEOVER=disable`, so
only pulls reach their pads. `ISO=1` is not a protection: it keeps an output
enable that is already on. In Q10 a pull-down stays on and `INFROMPAD` is 0 in
all results, so the pin was not driven. Every case starts with `settle()`: the
pin is pulled with `IE=0`, because E9 holds it high with `IE=1`. PWM slice 0 is used on both chips
(GPIO17 is PWM0_B). Q14 changes only `INOVER` and `IRQOVER` of `IO_QSPI.SS_CTRL`; it never writes
the SS pad or resets `PADS_QSPI`. After Q1, IO/PADS_BANK0 and PWM are released
from reset; IO_QSPI is released for Q14, but PADS_QSPI is not.

Q1 is read before any peripheral write, after the rescue reset has entered the
bootrom. Its arrays therefore describe the post-bootrom state, not necessarily
the electrical reset state.

## Answers [HW]

INTR/INTS nibbles use bits 3..0 as edge-high, edge-low, level-high, level-low
for the selected pin. `STATUS` values are raw register values.

| Question | Answer |
|---|---|
| Q1 | After the rescue bootrom: every bank-0 pad is `0x116`, CTRL `0x1f`, STATUS `0`; SWCLK and SWD are `0x5a`. QSPI pads are SCLK/SD0/SD1 `0x156`, SD2/SD3/SS `0x15a`; QSPI CTRL is `0x1f` and STATUS `0`. Voltage selects are 0. |
| Q2 | With IE=0 and pull-up, STATUS.INFROMPAD=0, SIO GPIO_IN=0, and INTR nibble=`1` (LEVEL_LOW). |
| Q3 | For INOVER=1 (pad low), 2 (pad high), 3 (pad low): GPIO_IN is `1/0/1` and the PWM B input counts one edge each time. STATUS.INFROMPAD (`0/1/0`), INTR (`1/2/1`) and PROC0 INTS with LEVEL_HIGH enabled (`0/2/0`) follow the pad. GPIO_IN and PWM see INOVER, INTR and INTS do not. |
| Q4 | With IE=0 and INOVER=1 or 3, GPIO_IN is `1` in both cases, STATUS is `0`, and raw INTR nibble is `1`. The override is after IE for GPIO_IN; raw INTR stays low. |
| Q5 | IE 1->0 on a high pad gives INTR `5` (edge-low, level-low), IE 0->1 then `0xe` (both edges, level-high). INOVER 2->3 and 3->2 on a low pad leave INTR at `1`. A change of IE latches edges, a change of INOVER does not. |
| Q6 | INTR is `1/2/1/2` for IRQOVER=0/1/2/3 with a low pad and `2/1/1/2` with a high pad. IRQTOPROC is 1 exactly when INTR shows level-high, also with INTE=0. With LEVEL_HIGH enabled for both cores, PROC0 INTS, PROC1 INTS, the pending bit of core 0 and the secure summaries of both cores are set in the same cases; with INTE=0 never. On a low pad IRQOVER 2->3 gives INTR `0xa` and 3->2 gives `5`. INTF sets INTS with IRQOVER=2. IRQOVER is thus applied per pin, before the edge and level detection. Core-1 pending is unmeasured. |
| Q7 | Starting from `0xee`: plain INTR write of GPIO16 EDGE_HIGH gives `0xe6`, SET gives `0xee`, XOR gives `0xe6`, CLEAR gives `0xe6`. INTE and INTF readback is plain=`0xa`, SET=`0xf`, XOR=`0xf`, CLEAR=`0x5`: they are ordinary RW registers through the aliases. |
| Q8 | Both pulls after a pull-down: STATUS `0`, GPIO_IN `0`, INTR `1`. Both pulls after a pull-up: STATUS `0x4020000`, GPIO_IN `1`, INTR `2`. The level is kept and no edge is latched. |
| Q9 | `SYSINFO.CHIP_ID` is `0x20004927` (revision field 2, A2). With IE=1 a pull-down after a pull-up stays high. After IE 1->0->1 it reads low. This is erratum E9, it is not modelled. |
| Q10 | STATUS: NULL `0`; SIO OUT=1, OE=0 `0x200`; OUT=1, OE=1, OD=1 `0x2200`; OUTOVER=1 with OUT=1 `0`; OEOVER=2, OD=0 `0x200`; OUTOVER=3, OEOVER=3, OD=1 `0x2200`; the same changed while ISO=1 `0x2200`. OUTTOPAD and OETOPAD are after the overrides and before OD and ISO. |
| Q11 | With ISO=1 a change from pull-down to pull-up leaves the pad low, it goes high with ISO=0. With ISO=1 a change of IE has no effect: GPIO_IN stays `1` after IE 1->0 and `0` after IE 0->1 with a high pad, each changes with ISO=0. Pulls and IE are both latched. |
| Q12 | With a raw high pad, dormant INTE LEVEL_HIGH reads `2`, INTF=`0`, INTS=`2`; with INTE=0 and INTF forced, INTE=`0`, INTF=`2`, INTS=`2`. IRQSUMMARY_PROC0_SECURE0 is also set by PROC0 INTF alone. Event summaries have PROC0 secure0 and dormant secure0 bit 16 set (`0x10000`), other summary bits 0. No power-down was entered. |
| Q13 | FUNCSEL=12 reads back as CTRL=`0xc`; STATUS=`0` with OEOVER=0, so OETOPAD=0. The invalid function is stored and its output is off. |
| Q14 | Initial SS CTRL=`0x1f`, STATUS=`0x4020000`, GPIO_HI_IN=`0xc8000000`. INOVER=2 gives CTRL=`0x2001f` and GPIO_HI_IN=`0xc0000000` (bit 27 low); INOVER=3 gives CTRL=`0x3001f` and GPIO_HI_IN=`0xc8000000`. Raw SS INTR nibble stays `2`, and the INOVER 2->3 transition gives no edge or IRQ23 pending. Forced SS INTF LEVEL_HIGH (`0x2000`) gives INTS nibble `2` and IRQ23 pending=1 with INTE=0 and INTE=1. IRQOVER 2->3 with EDGE_HIGH enabled gives INTR `0xa`, INTS `8` and IRQ23 pending=1. |

## Result layout and use

The result struct contains `cpuid`, the named scalar fields from
`GPIO_RESULTS`, the initial arrays, summary arrays, and the completion magic
`0x600dd00d`. It is **322 words**; `measure.sh` dumps exactly that many words,
and `decode.py` prints the names and reports incomplete runs.

## On a board without a debugger

The SDK build prints the results every 3 seconds on USB and UART0. It skips
Q14 because its code is in flash.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/gpio_questions -DPICO_BOARD=pico2
cmake --build /tmp/gpio_questions
```

## From SRAM with a debugger

```bash
arm-none-eabi-gcc -Wall -Wextra -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding \
    -nostdlib -T ram.ld main_ram.c gpio_questions.c -lgcc -o ram.elf
./measure.sh "$PWD/ram.elf" > result.txt
python3 decode.py result.txt
```

For the rig, use `RIG_HOST=<address> tests/hardware/run_on_rig.sh gpio_questions`
(or specify boards). The last word is `0x600dd00d` only after all measurements
and the restore sequence have completed.
