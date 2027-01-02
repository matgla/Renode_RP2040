# resets_questions

Measures RESETS of RP2350. Runs from SRAM at `0x20010000` with the results at `0x20020000`, the flash is not changed. SYSCFG, JTAG and the blocks of the QSPI pins are never reset. GPIO18 is the only pin that is used: its output is disabled in the pad, only its pulls reach it.

## Results

Measured on 2027-01-01, Q12-Q14 on 2027-01-02, on two Pimoroni Pico Plus 2 boards (RP2350B, `CPUID` 0x411fd210). Flags, counts and registers were the same in every run, only the last digit of a time differs.

| Question | Answer |
|---|---|
| Q1 Values at the start | After a reset of the chip `RESET` = 0x1fffffff, `WDSEL` = 0 and `RESET_DONE` = 0x00400000: the bit of TBMAN is always 1. When a watchdog vector starts after the bootrom, `RESET` = 0x1dfdffff: the bootrom has released only SHA256 and TRNG. |
| Q2 Time from release to DONE | The first read after the write does not see it, the second one does. ADC and HSTX need 9 cycles more. Read with a loop of 26 cycles, `clk_sys` from the ROSC, all clocks of the blocks running. |
| Q3 Access to a block in reset | No fault. ADC, UART, SPI, TIMER, PIO, I2C and PLL read 0, PWM, IO_BANK0 and PADS_BANK0 read their reset values. Writes are lost, except `ISO` (Q8). **A read or a write of the DMA stops the bus**: the chip and the debugger hang until a rescue reset. |
| Q4 Clock of the block is off | UART and SPI without `clk_peri`, ADC without `clk_adc`: DONE stays 0 and comes when the clock runs. Registers of UART and SPI work also without the clock. The ADC gives a bus fault then, reads and writes. |
| Q5 Reset in the middle of work | All registers of UART, SPI, DMA, PWM and TIMER have their reset values, nothing is received or written later. A pending bit of the NVIC stays and can be cleared. The timer starts from 0, its tick is not reset. |
| Q6 DMA paced by a UART in reset | `TRANS_COUNT` does not change and the channel stays busy, also after the release. It goes on when the UART is set up again. |
| Q7 Aliases and narrow writes | SET, XOR and CLEAR work. Bytes and half-words are replicated. Measured with `WDSEL`, a narrow write of `RESET` could reach JTAG or the flash. |
| Q8 Reset of PADS_BANK0 | The pad gets 0x16 when `ISO` was 0 and 0x116 when it was 1: `ISO` is not reset. An isolated pad keeps its pull-up. `ISO` can be written by SET and CLEAR while the block is in reset, the bootrom does it for all pads. |
| Q9 Reset of IO_BANK0 | `CTRL`, `INTE` and the edges in `INTR` are cleared, `OUT` and `OE` of SIO and the pad stay. SIO drives the pin again when its function is selected. |
| Q10 Watchdog, `WDSEL` of the PSM = 0 and of RESETS = PWM | `TRIGGER` and a timeout reset only PWM, the program runs on. `REASON` is set, `RESET` reads 0, `WDSEL` is kept and DONE is 1 again. Without the tick PWM stays in reset with `RESET` = 0. A pulse of `RESET` does not change it, starting the tick releases it. With only the processors in `WDSEL` of the PSM the vector runs and RESETS is not touched. |
| Q11 Registers that survive | None of 69 registers of ADC, UART, SPI, PWM, TIMER, DMA, PIO, I2C, PLL and IO_BANK0. |
| Q12 Reset of a PIO that drives a pin, an interrupt and a DMA | The output and its enable go low at once, the flag and the FIFO are cleared. A DMA channel that waits for the TX FIFO (4 words moved, 196 left) stays busy and moves nothing: in reset, after the release, and also when the state machine pulls again. |
| Q13 PIO0 enables a state machine and sets a flag of PIO1, which is in reset | Nothing happens: `CTRL` and `IRQ` of PIO1 are 0 in reset and after the release. Without the reset they are 1 and 4. |
| Q14 The reset of IO_BANK0 changes the level of a pin with an enabled interrupt | Nothing is pending in the NVIC, 0 of 100 resets, for a level and for an edge interrupt. The level was changed with `INOVER` and `IRQOVER`, not with an output. |

Not measured: RP2040, the blocks that are never reset, USBCTRL and HSTX without their clocks, TIMER1, UART1, SPI1, PIO1, PIO2 and I2C1 beyond Q2. A reset of I2C in a transfer with a device: the rig has none on the bus.

## Running

With a rig, see `.claude/skills/hardware-measurements/SKILL.md`:

```bash
export RIG_HOST=<rig-address>
tests/hardware/run_on_rig.sh resets_questions a b a b
```

Every case of `measure.sh` starts after a rescue reset. In cases 20-30 (read) and 40-50 (write) one block is used while it is in reset, `THE BUS STOPS` in the decoded results is an answer and not an error. Case 5 is a reboot, its results are read by a second session.

Without a debugger only case 0 is possible: build with `PICO_BOARD=pico2`, the results are printed on USB and UART0 every 3 seconds.
