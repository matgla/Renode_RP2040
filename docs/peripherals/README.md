# Supported peripherals

Peripherals with a link have their own page with details and limitations. Add a page here when a model needs more than a line in the table.

$${\color{green}✓}$$ supported, $${\color{yellow}✓}$$ partially supported, $${\color{red}✗}$$ not supported, — not present in the chip

|    Peripheral   |  RP2040  |  RP2350  | Known Limitations  |
|       :---:     |  :---:   |  :---:   |       :---:        |
| **Boot** | $${\color{green}✓}$$ | $${\color{yellow}✓}$$ | RP2350: the real bootrom is loaded, but its flash boot path (OTP, QMI, image verification) is not modelled. Core 0 starts from the vector table of the flash image (also after a watchdog reboot), core 1 waits in the bootrom and is launched with the SDK FIFO handshake |
| **SIO** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Shared `RpSioBase` (CPUID, GPIO, inter-core FIFOs — depth 8 on RP2040, 4 on RP2350 — spinlocks). RP2040 adds dividers and the QSPI HI GPIO bank, FIFO interrupts on both cores. RP2350 adds doorbells, per-core `PERI_NONSEC` (inert, interpolators/TMDS are not modelled) and erratum E2. No XOR/SET/CLEAR aliases; 8/16-bit writes replicate the value on all byte lanes. Not modelled: interpolators, TMDS encoder, RISC-V MTIME/soft IRQ, Secure/Non-secure banking, and the pins behind `GPIO_HI_*` on RP2350 (`GPIO_HI_IN` reads 0, HI writes are stored only) |
| **IRQ** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Propagation from some peripherals is implemented |
| **DMA** | $${\color{green}✓}$$ | $${\color{red}✗}$$ | DMA implemented with ringing and control blocks support |
| **Clocks** | $${\color{yellow}✓}$$ | $${\color{green}✓}$$ | RP2040: mostly just stubs, but with tree propagation, virtual time is always correct |
| **GPIO** | $${\color{green}✓}$$ | $${\color{yellow}✓}$$ | Pins manipulation implemented, with interrupts support. Output enable from the selected peripheral is kept separate from the `OEOVER` field of `GPIOx_CTRL`; SIO keeps the written OUT/OE values and applies them when a pin gets the SIO function. `OUTOVER`, `OEOVER` and the pad `OD` bit act on the last level written by the peripheral. PIO may need to be manually reevaluated due to CPU emulation (it's not step by step). Look for RP2040_SPI (PL022) peripheral as an example. Statuses may not be adequate to simplify simulation for now. RP2350: GPIO30-47 (RP2350B) not supported |
| **XOSC** | $${\color{green}✓}$$ | $${\color{green}✓}$$ |  |
| **ROSC** | $${\color{green}✓}$$ | $${\color{red}✗}$$ |  |
| **PLL** | $${\color{green}✓}$$ | $${\color{green}✓}$$ |  |
| **SysConfig** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **SysInfo** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **[PIO](pio.md)** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | IRQ and DMA supported, no `OUT_STICKY` |
| **USB** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **UART** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | Reimplemented PL011 to support DREQ generation for DMA and PIO interworking (in the future, not done yet) |
| **SPI** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Clock configuration not yet supported. Only master mode implemented with only one mode. Interworking with PIO is implemented! |
| **[I2C](i2c.md)** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Master mode with whole bytes, interrupts. No DMA, register aliases or slave mode |
| **PWM** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **Timers** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Alarms implemented, but not all registers. RP2350: TIMER0 and TIMER1 |
| **Watchdog** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | RP2040: tick generator is stubbed with just LimitTimer. RP2350: counts ticks of the TICKS block, scratch registers and reboot reason are kept over reboot |
| **RTC** | $${\color{red}✗}$$ | — | RP2350 has no RTC |
| **ADC** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Implemented, but RESD files were not verified. Resets and IRQs to be checked and to be added in all cases. |
| **SSI** | $${\color{yellow}✓}$$ | — | Implemented, XIP support/caches are stubbed. Resets/IRQs/DMA requests to be filled. RP2350 has QMI instead |
| **XIP** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | RP2040: partially implemented, bootrom correctly starts firmware. RP2350: flash is plain mapped memory, no cache |
| **Resets** | $${\color{green}✓}$$ | $${\color{yellow}✓}$$ | RP2040: device resetting works, added to support watchdog fully. RP2350: RESET_DONE reports all peripherals ready |
| **PSM** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Just a stub, doesn't reset anything, but model states |
| **Coprocessors** | — | $${\color{yellow}✓}$$ | Not implemented by Renode, so emulated with CPU hooks (`RP2350Coprocessors`). RCP (p7) checks always pass and salt is reported as initialised, GPIO coprocessor (p0) is fully emulated, double coprocessor (p4) arithmetic is not emulated yet |
| **TICKS** | — | $${\color{green}✓}$$ | Tick generators, COUNT is not modelled |
| **RISC-V cores (Hazard3)** | — | $${\color{red}✗}$$ | Only Cortex-M33 cores are simulated |
| **QMI, OTP, POWMAN, HSTX, TRNG, SHA256** | — | $${\color{red}✗}$$ |  |
