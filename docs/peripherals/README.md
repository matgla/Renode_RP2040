# Supported peripherals

Every model has its own page with the addresses and interrupts on both chips, what works and what does not.

$${\color{green}✓}$$ supported, $${\color{yellow}✓}$$ partially supported, $${\color{red}✗}$$ not supported, — not present in the chip

| Peripheral | RP2040 | RP2350 | Main limitations |
| :--- | :---: | :---: | :--- |
| **[Boot, cores and memory](boot.md)** | $${\color{green}✓}$$ | $${\color{yellow}✓}$$ | RP2350: no partition tables, OTP boot or secure boot. No USB boot. No cache or wait states, constant speed of the cores |
| **[Interrupts](interrupts.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | All lines of the modelled blocks, NMI, priority bits of the chip. No Non-secure lines |
| **[SIO](sio.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | No interpolators. RP2350: no TMDS, no pins above GPIO29 |
| **[GPIO and pads](gpio.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | All overrides, the bus keeper and `ReleasePin` are supported. RP2350: only GPIO0-29 |
| **[DMA](dma.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | RP2350: no effect of the security registers |
| **[PIO](pio.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | No GPIO30-47 on RP2350 |
| **[Clocks, XOSC, ROSC, PLL](clocks.md)** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | No sleep and dormant modes |
| **[Timers and ticks](timers.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Shared `RpTimerBase`: alarms and interrupt registers as measured on RP2350, low-32-bit matching, `TIMEHW`/`TIMELW`, latched `TIMEHR`/`TIMELR`, `PAUSE`, `DBGPAUSE`, RP2350 `LOCKED`/`SOURCE` |
| **[Watchdog](watchdog.md)** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | Any stage selected in the PSM resets the whole machine |
| **[Resets](resets.md)** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | Blocks without a model have only their bits |
| **[PSM](watchdog.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Resets cores, other stages are only stored |
| **[POWMAN](powman.md)** | — | $${\color{yellow}✓}$$ | Reset reasons, scratch and boot registers, always-on timer with its alarm. No power states |
| **[System blocks](system.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | SYSINFO, SYSCFG, BUSCTRL, TBMAN, regulator of RP2040. Counters count accesses of the cores only on request, without contention and instruction fetches |
| **[UART](uart.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Characters from the RX pin may come one quantum late. No IrDA |
| **[SPI](spi.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | FRF = 3 is reserved; exact 9–15-bit device models are not provided |
| **[I2C](i2c.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Whole bytes, no activity on the pins |
| **[ADC](adc.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Voltages are set by commands. No conversion errors or noise. RP2350B's nine inputs are not modelled; RESD files are not verified |
| **[Flash and XIP](flash.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Identification, erase and program. No cache or streaming |
| **[Coprocessors](coprocessors.md)** | — | $${\color{yellow}✓}$$ | GPIO works, checks of the RCP always pass, no double precision arithmetic |
| **[PWM](pwm.md)** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | RP2350: no pins of slices 8-11 |
| **USB** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **[RTC](rtc.md)** | $${\color{green}✓}$$ | — | Follows the datasheet, not measured. RP2350 has the always-on timer of [POWMAN](powman.md) |
| **RISC-V cores (Hazard3)** | — | $${\color{red}✗}$$ | Only the Cortex-M33 cores are simulated |
| **[OTP](otp.md)** | — | $${\color{yellow}✓}$$ | Factory rows, ECC, programming through the bootrom, locks and keys. No effects of the debug and security flags, no switch to RISC-V |
| **HSTX, TRNG, SHA-256** | — | $${\color{red}✗}$$ |  |

## Common to all models

- Watchdog, SPI, UART, XOSC, PLL, pads and ADC use an abstract `Rp*Base` with
  `RP2040*`/`RP2350*` concrete classes. Old class names and chip-selecting `.repl`
  parameters are not aliases for these classes.
- Registers have the XOR, SET and CLEAR aliases. SIO has none in the chip either
- An access to a register that is not modelled logs a warning. Start here when firmware does not work
- `ACCESSCTRL` of RP2350 is not modelled, registers are not protected
- Peripherals have to be released from reset by [RESETS](resets.md). Scripts without firmware use `sysbus.resets ReleaseAll`

A new model needs a page here, use the others as a template.
