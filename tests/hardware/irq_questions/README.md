# irq_questions

Measures the interrupt lines, the NVIC, the NMI masks and `SLEEPCTRL` of RP2350. Only registers are used: interrupts are forced with
`INTF` of their blocks, the UARTs send one character in loopback. No pin is selected and the flash is not written.

Core 1 is started with the protocol of the bootrom and executes what core 0 gives it, so the NVIC of both cores is read by its own core.

## Results

Measured on 2027-01-02 on both boards of the rig (RP2350B, `CPUID` 0x411fd210), twice on each. All four runs are complete and equal.

| Question | Answer [HW] |
|---|---|
| Q1 `NVIC_IPR` after 0xff | 0xf0, 4 priority bits. `SHPR1-3`, too. The Non-secure alias reads 0 for a Secure interrupt and 0xf0 for a Non-secure one. Bytes of IRQ 52 and higher read 0 |
| Q2 number of lines | `ICTR` 1. `ISER`, `ISPR` and `ITNS` keep 0xffffffff, 0x000fffff, 0: IRQ 0-51 |
| Q3 spare interrupts | `ISPR` and `STIR` of IRQ 46-51 enter the handler. IRQ 14 (USB in reset) is not pending at the start and can be set by software, too |
| Q4 a forced line | Pending on both cores. `ICPR` does not clear it while the line is high. While its handler runs it reads as not pending. After `INTF` is cleared it stays pending until `ICPR` |
| Q4 block in reset | The line drops: it stays pending, `ICPR` clears it, and it does not come back after the release |
| Q5 NMI | A masked line that is high enters the NMI also with PRIMASK set and the interrupt disabled. The interrupt itself is pending, too. It is a level: the handler is entered again until the line or the mask is cleared. It does not matter if the mask or the line comes first |
| Q5 software | `ISPR` of a masked interrupt does not raise the NMI, neither IRQ 0 nor the spare IRQ 46 |
| Q5 bits of the masks | `NMI_MASK0` 0xffffffff, `NMI_MASK1` 0x000fffff, both 0 at the start |
| Q6 core-local | Each core has its own masks. A reset of core 1 by the PSM clears its masks and sets `SLEEPCTRL` to 6 |
| Q6 line high during a reset of the core | It is pending after the reset and `ICPR` does not clear it. `ISER` is 0 |
| Q7 `SLEEPCTRL` | 6 at the start on both cores. After `WICENREQ` = 0 the first read is 4, the next ones 0. After `WICENREQ` = 1: 2, then 6. Bit 0 (`LIGHT_SLEEP`) can be written |
| Q8 events | A write to the FIFO does not wake `WFE` of the other core, `SEV` does |

IRQ 25 is pending on both cores after the start of core 1, its protocol uses the FIFO.

### Sources

Each source was forced alone. Exactly one IRQ was pending each time, with the number of Table 95 of the datasheet.

| Source | IRQ | Cores |
|---|---|---|
| TIMER0, TIMER1 | 0-3, 4-7 | both |
| PWM | 8, 9 | both |
| DMA | 10-13 | both |
| PIO0, PIO1, PIO2 | 15-20 | both |
| IO_BANK0, `PROC0_INTF`, `PROC1_INTF` | 21 | only its own |
| IO_QSPI, `PROC0_INTF`, `PROC1_INTF` | 23 | only its own |
| SIO FIFO, doorbell | 25, 26 | only its own |
| CLOCKS | 30 | both |
| SPI0, SPI1 | 31, 32 | both |
| UART0, UART1 | 33, 34 | both |
| ADC | 35 | both |
| I2C0, I2C1 | 36, 37 | both |
| OTP | 38 | both |
| PLL_SYS, PLL_USB | 42, 43 | both |
| POWMAN: `VREG_OUTPUT_LOW`, `TIMER` | 44, 45 | both |

The line of every block that RESETS can reset drops in the reset: all of them except SIO, CLOCKS, OTP and POWMAN, which have no bit in
RESETS.

## Not measured

- RP2040, there is none on the rig.
- USB, TRNG, `MTIMECMP`, the CTI and the Non-secure lines of GPIO and SIO.
- How `SLEEPCTRL` changes a deep sleep.

## On the rig

```bash
export RIG_HOST=<address>
tests/hardware/run_on_rig.sh irq_questions a b a b
```

After the rescue reset the bootrom stops before it gives the RCP its salts, and core 1 waits for them. The program sets them.

## On a board without a debugger

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/irq_questions -DPICO_BOARD=pico2
cmake --build /tmp/irq_questions
```

The board measures, resets itself and prints the results on USB and UART0. This variant was not run on a board.
