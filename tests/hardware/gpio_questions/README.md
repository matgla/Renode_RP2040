# gpio_questions

Bare-metal register measurements for Q1-Q14 of
`plans/generalization/PLAN_gpio.txt`. Register names, offsets and override
meanings are **[DS]** from the pico-sdk headers; values below are **[HW]**
from the rig.

## Measurement provenance and limitations

Measured on 2027-01-01 on both Pimoroni Pico Plus 2 boards of the rig
(RP2350B, `CPUID` 0x411fd210, `SYSINFO.CHIP_ID` 0x20004927), in the order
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
* Raw edge flags are acknowledged during the run and cleared by the final
  reset in `measure.sh`; other saved RW registers are restored where practical.

## Safety and scope

`gpio_questions.c` uses direct MMIO only. It does not write flash and does not
drive a pin. GPIO16/17 use `OD=1` and `OEOVER=disable` for the bank-0 cases;
only pulls and `INOVER` reach their pads. PWM slice 0 is used on both chips
(GPIO17 is PWM0_B). Q14 changes only `IO_QSPI.SS_CTRL.INOVER`; it never writes
the SS pad or resets `PADS_QSPI`. After Q1, IO/PADS_BANK0 and PWM are released
from reset; IO_QSPI is released for Q14, but PADS_QSPI is not.

Q1 is read before any peripheral write, after the rescue reset has entered the
bootrom. Its arrays therefore describe the post-bootrom state, not necessarily
the electrical reset state. Outputs are not driven in Q10 either: each case
uses `OD`, `OEOVER`, or `ISO` to keep the pad safe. The output latch itself is
not measured.

## Answers [HW]

INTR/INTS nibbles use bits 3..0 as edge-high, edge-low, level-high, level-low
for the selected pin. `STATUS` values are raw register values.

| Question | Answer |
|---|---|
| Q1 | After the rescue bootrom: every bank-0 pad is `0x116`, CTRL `0x1f`, STATUS `0`; SWCLK and SWD are `0x5a`. QSPI pads are SCLK/SD0/SD1 `0x156`, SD2/SD3/SS `0x15a`; QSPI CTRL is `0x1f` and STATUS `0`. Voltage selects are 0. |
| Q2 | With IE=0 and pull-up, STATUS.INFROMPAD=0, SIO GPIO_IN=0, and INTR nibble=`1` (LEVEL_LOW). |
| Q3 | For INOVER=1/2/3, SIO GPIO_IN is `1/0/1`. Raw INTR nibbles are `1/0xa/0xa`; with GPIO17 LEVEL_HIGH enabled, PROC0 INTS nibbles are `0/2/2`. PWM rising/falling/rising edge counts are `1/1/0`. Thus GPIO_IN and the PWM B input see INOVER, while raw INTR and INTS follow the path before INOVER. The last case has no PWM rising edge because the pad had remained high. |
| Q4 | With IE=0 and INOVER=1 or 3, GPIO_IN is `1` in both cases, STATUS is `0`, and raw INTR nibble is `1`. The override is after IE for GPIO_IN; raw INTR stays low. |
| Q5 | IE 1->0 gives INTR nibble `5` (edge-low plus level-low); IE 0->1 gives `0xe` (both edge bits plus level-high). INOVER 2->3 and 3->2 gives `2` (level-high only), with no new raw edge. IE changes latch edges; INOVER changes do not latch raw INTR edges. |
| Q6 | With only LEVEL_HIGH enabled in INTE: IRQOVER=0 gives IRQTOPROC=1, raw INTR=`2`; with INTE=1 both PROC0/PROC1 INTS=`2`, core-0 pending=1, and secure P0/P1 summary bits=`3`. IRQOVER=1 (invert) and 2 (force low) give no INTS, pending, or summary; IRQOVER=3 (force high) behaves like normal high. INTE=0 gives no INTS or pending. Core-1 pending is unmeasured. |
| Q7 | Starting from `0xee`: plain INTR write of GPIO16 EDGE_HIGH gives `0xe6`, SET gives `0xee`, XOR gives `0xe6`, CLEAR gives `0xe6`. INTE and INTF readback is plain=`0xa`, SET=`0xf`, XOR=`0xf`, CLEAR=`0x5`: they are ordinary RW registers through the aliases. |
| Q8 | Fresh pull-down, pull-up, pull-down after pull-up, and both pulls all read STATUS=`0x4020000`, GPIO_IN=`1`, INTR nibble=`2` (level-high, no new edge) on these boards. The high level after pull-down is measured, not inferred; it is consistent with the E9 behaviour to record, but E9 is not modelled here. |
| Q9 | `SYSINFO.CHIP_ID` is `0x20004927` (revision field 2). With IE=1, pull-up and then pull-down both read high; with IE=0 before the read, pull-down reads low. This records the E9 question without implementing E9. |
| Q10 | STATUS values are: NULL=`0`; SIO OUT=1/OE=0=`0x200`; SIO OUT=1/OE=1 with OD=1=`0x2200`; OUTOVER=1=`0`; OEOVER=2 with OD=0=`0x200`; OEOVER=3 with OD=1=`0x2200`; ISO=1 with OD=0=`0x4022200`. OUTTOPAD follows OUTOVER, OETOPAD follows OEOVER, and these STATUS bits are not suppressed by OD or ISO in these reads. |
| Q11 | With ISO=1, pull-up, pull-down, and then IE=0 all read STATUS=`0x4020000` and GPIO_IN=`1`. After ISO=0, IE=0 and IE=1 both read STATUS=`0` and GPIO_IN=`0` in this pull-down sequence. Thus IE does not change GPIO_IN at once while ISO=1 here; the output latch was not measured. |
| Q12 | With a raw high pad, dormant INTE LEVEL_HIGH reads `2`, INTF=`0`, INTS=`2`; with INTE=0 and INTF forced, INTE=`0`, INTF=`2`, INTS=`2`. Event summaries have PROC0 secure0 and dormant secure0 bit 16 set (`0x10000`), other summary bits 0. No power-down was entered. |
| Q13 | FUNCSEL=12 reads back as CTRL=`0x800c` (FUNCSEL=12 plus OEOVER=disable); STATUS=`0x4020000`, with OETOPAD=0. The invalid function is stored and the output is off. |
| Q14 | Initial SS CTRL=`0x1f`, STATUS=`0x4020000`, GPIO_HI_IN=`0xc8000000`. INOVER=2 gives CTRL=`0x2001f` and GPIO_HI_IN=`0xc0000000` (bit 27 low); INOVER=3 gives CTRL=`0x3001f` and GPIO_HI_IN=`0xc8000000`. Raw SS INTR nibble stays `2`, and the INOVER 2->3 transition gives no edge or IRQ23 pending. Forced SS INTF LEVEL_HIGH (`0x2000`) gives INTS nibble `2` and IRQ23 pending=1 with INTE=0 and INTE=1. |

## Result layout and use

The result struct contains `cpuid`, the named scalar fields from
`GPIO_RESULTS`, the initial arrays, summary arrays, and the completion magic
`0x600dd00d`. It is **349 words**; `measure.sh` dumps exactly that many words,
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
