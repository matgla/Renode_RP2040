# sysblocks_questions

Measures the small system blocks of RP2350: SYSINFO, SYSCFG, TBMAN and BUSCTRL with its performance counters. It answers Q1-Q8 of
the plan of these models. Only registers are used. The flash is not written and no pin is driven: the input synchronisers are changed
only while the pads are isolated, and AUXCTRL is only read.

## Results

Measured on 2027-01-02 on both boards of the rig (RP2350B, `CPUID` 0x411fd210), twice on each. All four runs are complete and equal.

The chips are stepping **A2**, so the identification of an A4 chip is not measured.

| Question | Answer [HW] |
|---|---|
| Q1 SYSINFO | `CHIP_ID` 0x20004927 (A2), `PACKAGE_SEL` 0 (QFN-80), `GITREF` 0x5a09d5a2. `PLATFORM` is **0**, the datasheet says that it is always ASIC. All are read only |
| Q2 TBMAN | `PLATFORM` 1, read only |
| Q3 `PROC_CONFIG` | 0 for a core that runs, sleeps or is held by PSM `FRCE_OFF`. 1 while the debugger halts core 0, 3 while it halts both |
| Q4 `MEMPOWERDOWN` | Stored. SRAM9 reads 0 while it is off, without a fault. **The data are kept**: all 256 words are back after power up, also when one of them was read in between |
| Q5 `BUS_PRIORITY` | Writable bits 0x1111, narrow writes are replicated. `BUS_PRIORITY_ACK` is always 1, also at the start, in every read after a write and after a reset |
| Q6 counters | See below |
| Q7 SYSCFG | At the start `DBGFORCE` 0x6 (`SWDO` reads 0), all others 0. Writable bits of `PROC_IN_SYNC_BYPASS` 0xffffffff, of `_HI` 0xff00ffff. Narrow writes are replicated, the aliases work |
| Q8 reset | BUSCTRL and SYSCFG in reset read their reset values and lose writes. SYSINFO and TBMAN read as usual |

### Performance counters

- `PERFSEL` is 0x1f after reset and has 7 bits, `PERFCTR_EN` has one bit.
- A counter keeps its value when `PERFCTR_EN` is cleared and when `PERFSEL` changes. A write of any value clears it, also a byte.
- It stops at 0xffffff.
- Each of these is one access: a load or a store of any width, each word of an `ldm`, and each read and each write of the DMA.
- An APB read stalls for 2 cycles, a write for 3. The write that clears `PERFCTR_EN` is counted, too: 1 access and 3 stalls.
- SRAM0-3 and SRAM4-7 are striped by bits 3:2 of the address, the two XIP ports by bit 3.
- Registers of the DMA are counted on FASTPERI, SIO on the port of the core.
- Each instruction word that is fetched is counted, too. The rows of SRAM0-3 contain the program itself.

| 64 accesses | Accesses | Downstream stalls | Contested |
|---|---|---|---|
| core reads or writes SRAM9, also bytes and `ldm` | SRAM9 64 | 0 | 0 |
| core reads SYSINFO | APB 65 | 131 | 0 |
| core writes SYSINFO | APB 65 | 195 | 0 |
| core reads XIP without cache | XIP0 32, XIP1 32 | 4256, 4128 | 0 |
| DMA, SRAM9 to SYSINFO | SRAM9 64, APB 65 | APB 195 | 0 |
| DMA, SYSINFO to SRAM9 | APB 65, SRAM9 64 | APB 131 | 0 |
| DMA, SYSINFO to SYSINFO | APB 129 | 323 | 125 |
| DMA, SRAM9 to SRAM9 | SRAM9 128 | 0 | 124 |

One APB access with 3 stalls in every row is the write that stops the counters.

## Not measured

- RP2040, there is none on the rig.
- `CHIP_ID` and `GITREF` of stepping A4, and `PACKAGE_SEL` of RP2350A.
- `PROC_CONFIG` while only core 1 is halted: OpenOCD did not connect to core 1 alone.
- The voltage regulator and the brownout detector: they could damage or stop the board.
- `AUXCTRL`, `DBGFORCE`: they are not written.

## On the rig

```bash
export RIG_HOST=<address>
tests/hardware/run_on_rig.sh sysblocks_questions a a b b
```

`measure.sh` starts every case after a rescue reset and then halts the cores with the debugger for Q3.

## On a board without a debugger

The results are printed on USB and UART0. `PROC_CONFIG` of a halted core can not be measured this way.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/sysblocks_questions -DPICO_BOARD=pico2
cmake --build /tmp/sysblocks_questions
```

The last word of every case is `0x600dd00d` when it has completed.
