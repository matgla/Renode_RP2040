# Interrupts

Every core has its own NVIC, `sysbus.nvic0` and `sysbus.nvic1`. They are `RP2040NVIC` and `RP2350NVIC` (`emulation/peripherals/cpu`), the NVIC of Renode with the lines, priority bits and NMI of the chip from `RpNvicBase`.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Lines | 32 | 52 |
| Priority bits | 2, `0xc0` | 4, `0xf0` |
| Spare interrupts, set pending by software | 26-31 | 46-51 |
| NMI masks | SYSCFG `PROC0_NMI_MASK`, `PROC1_NMI_MASK` | `NMI_MASK0`, `NMI_MASK1` at `0xe0080000` (`sysbus.eppb0`, `sysbus.eppb1`), each core has its own |
| `SLEEPCTRL` | not in the chip | ✅ |

## Interrupt lines

All inputs of both chips. "both" means that the line reaches the NVIC of both cores.

| Source | RP2040 | RP2350 | Cores |
| :--- | :--- | :--- | :--- |
| Timer | 0-3 | 0-3 (`timer0`), 4-7 (`timer1`) | both |
| PWM wrap | 4 | 8 (`IRQ0`), 9 (`IRQ1`) | both |
| USB | 5, no model | 14, no model | both |
| XIP (SSI) | 6 | — | both |
| PIO | 7-10 | 15-20 | both |
| DMA | 11, 12 | 10-13 | both |
| GPIO | 13 | 21 | each core has its own |
| GPIO, Non-secure | — | 22, never set | each core has its own |
| GPIO of the QSPI pins | 14 | 23 | each core has its own |
| GPIO of the QSPI pins, Non-secure | — | 24, never set | each core has its own |
| SIO FIFO | 15, 16 | 25 | RP2040: both cores get both, RP2350: each core has its own |
| SIO doorbell | — | 26 | each core has its own |
| SIO FIFO and doorbell, Non-secure | — | 27, 28, never set | each core has its own |
| SIO `MTIMECMP` | — | 29, no model | each core has its own |
| Clocks (resus) | 17 | 30 | both |
| SPI | 18, 19 | 31, 32 | both |
| UART | 20, 21 | 33, 34 | both |
| ADC | 22 | 35 | both |
| I2C | 23, 24 | 36, 37 | both |
| RTC | 25 | — | both |
| OTP | — | 38 | both |
| TRNG | — | 39, no model | both |
| CoreSight CTI | — | 40, 41, no model | both |
| PLL lost lock | — | 42, 43 | both |
| POWMAN, power states | — | 44, no model | both |
| POWMAN, always-on timer | — | 45 | both |
| Spare | 26-31 | 46-51 | only by software |

The lines are levels. `ICPR` does not clear an interrupt while its line is high, and a line drops when [RESETS](resets.md) holds its block in reset. A line that is high while the core is reset by the PSM is pending after it.

## NMI

An interrupt line selected in the NMI mask of a core also raises the NMI of this core, with PRIMASK set and with the interrupt disabled, too. The handler is entered again until the line drops or the mask is cleared. An interrupt set pending by software does not raise it.

A reset of the core by the PSM clears the masks of RP2350. Those of RP2040 stay, only a reset of SYSCFG clears them.

## GPIO interrupt registers

For GPIO `INTR`, plain, XOR and CLEAR writes clear only the named edge events; SET clears nothing. `INTE`, `INTF` and `INTR` updates are serialized with pin-edge latching. The alias behavior is measured on RP2350 (Q7) and assumed to be the same on RP2040. `DORMANT_WAKE` `INTE`/`INTF`/`INTS` work as those of the cores, without an interrupt line. RP2350 `IRQSUMMARY` has the secure halves; the non-secure ones read 0 (Q12).

## Limitations

**Do not work**

- Sources without a model, see the table
- Non-secure interrupts of GPIO and SIO: there is no Secure/Non-secure banking in these blocks

**Differ from the hardware**

- `SLEEPCTRL` does not change how the core sleeps. `WICENACK` follows `WICENREQ` after one read, as measured, so firmware that waits for it continues

## Hardware accuracy

Measured on two RP2350B with [`tests/hardware/irq_questions`](../../tests/hardware/irq_questions/README.md): the number and the cores of every connected line, the priority bits, the spare interrupts, the NMI and `SLEEPCTRL`.

RP2040 was not measured. Lines, priority bits and NMI masks follow its datasheet (2.3.2, 2.4), the rest is assumed to be as on RP2350.

## Tests

- `tests/unit/irq` on both chips. The tables `@{LINES}` and `@{NOT_MODELLED}` contain every input of the NVIC, a new model moves its row
- `tests/hardware/irq_questions`
