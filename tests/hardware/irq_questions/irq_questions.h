/**
 * irq_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define IRQ_QUESTIONS_DONE 0x600dd00du

// Sources of Q4, the order is the one of the table in irq_questions.c
#define IRQ_SOURCES(X)                                                                                                   \
    X("TIMER0 0") X("TIMER0 1") X("TIMER0 2") X("TIMER0 3") X("TIMER1 0") X("TIMER1 1") X("TIMER1 2") X("TIMER1 3")       \
    X("PWM wrap 0") X("PWM wrap 1") X("DMA 0") X("DMA 1") X("DMA 2") X("DMA 3") X("PIO0 0") X("PIO0 1") X("PIO1 0")       \
    X("PIO1 1") X("PIO2 0") X("PIO2 1") X("IO_BANK0 PROC0") X("IO_BANK0 PROC1") X("IO_QSPI PROC0") X("IO_QSPI PROC1")     \
    X("SIO FIFO of core 1") X("SIO doorbell of core 0") X("SIO doorbell of core 1") X("CLOCKS") X("SPI0") X("SPI1")       \
    X("UART0") X("UART1") X("ADC") X("I2C0") X("I2C1") X("OTP") X("PLL_SYS") X("PLL_USB") X("POWMAN state") X("POWMAN timer")

#define IRQ_COUNT_ONE(text) +1
#define IRQ_SOURCE_COUNT (0 IRQ_SOURCES(IRQ_COUNT_ONE))

// field, number of words, text. The order is the one of the words in struct irq_results.
#define IRQ_RESULTS(X)                                                                                                    \
    X(fault, 1, "unexpected exception, number")                                                                           \
    X(q1_secure, 4, "Q1 all ones in IPR0, IPR12 (IRQ 48-51), IPR13 (52-55), IPR15 (60-63)")                                 \
    X(q1_nonsecure, 3, "Q1 IPR0_NS: IRQ 0-3 Secure, Non-secure, all ones written to the alias")                            \
    X(q1_nonsecure_back, 1, "Q1 IPR0 read as Secure after the write to the alias")                                         \
    X(q1_system, 3, "Q1 all ones in SHPR1, SHPR2, SHPR3")                                                                  \
    X(q2_ictr, 1, "Q2 ICTR")                                                                                              \
    X(q2_iser, 3, "Q2 all ones in ISER0, ISER1, ISER2")                                                                    \
    X(q2_ispr, 3, "Q2 all ones in ISPR0, ISPR1, ISPR2")                                                                    \
    X(q2_cleared, 3, "Q2 all ones in ICPR0, ICPR1, ICPR2")                                                                 \
    X(q2_itns, 3, "Q2 all ones in ITNS0, ITNS1, ITNS2")                                                                    \
    X(q3_start, 4, "Q3 at the start: ISPR0, ISPR1 of core 0, of core 1")                                                   \
    X(q3_entered, 7, "Q3 handler entered by ISPR: IRQ 46-51, 14")                                                          \
    X(q3_stir, 2, "Q3 handler entered by STIR: IRQ 46, 51")                                                                \
    X(q4_force, 3, "Q4 TIMER0 INTF = 1, pending on core 0 | core 1 << 1: forced, after ICPR, in the handler")                 \
    X(q4_release, 2, "Q4 INTF cleared: pending, after ICPR")                                                               \
    X(q4_reset, 3, "Q4 forced, block in reset: pending, after ICPR, after the release")                                    \
    X(q5_mask, 4, "Q5 NMI_MASK0, NMI_MASK1 at the start, all ones written")                                                \
    X(q5_level, 4, "Q5 line high, then mask set: entries until the mask is cleared in the 3rd, ISPR0, ICSR in the first, ISPR0 after") \
    X(q5_edge, 2, "Q5 mask set, then line high, cleared in the handler: entries, ISPR0 after")                              \
    X(q5_software, 3, "Q5 masked IRQ 0 set by ISPR, IRQ 46 by ISPR, IRQ 46 by ISPR without the mask: entries")              \
    X(q5_disabled, 1, "Q5 ISER0 during the NMI")                                                                           \
    X(q5_no_mask, 1, "Q5 line high, mask 0: entries")                                                                      \
    X(q5_other_bit, 1, "Q5 line 0 high, mask 2: entries")                                                                  \
    X(q6_mask, 4, "Q6 core 0 writes 0x55 and reads / core 1 at the start, writes 0xaa / core 0")                           \
    X(q6_reset, 2, "Q6 core 1 after PSM: NMI_MASK0, SLEEPCTRL")                                                            \
    X(q6_line, 3, "Q6 IRQ 0 high during the reset of core 1: ISPR0, after ICPR, ISER0")                                     \
    X(q7_start, 2, "Q7 SLEEPCTRL at the start: core 0, core 1")                                                            \
    X(q7_clear, 4, "Q7 WICENREQ = 0: four reads")                                                                          \
    X(q7_set, 4, "Q7 WICENREQ = 1: four reads")                                                                            \
    X(q7_bits, 2, "Q7 all ones, then the reset value")                                                                     \
    X(q8_events, 3, "Q8 core 1 left WFE: before, after a FIFO write without SEV, after SEV")                               \
    X(sources, IRQ_SOURCE_COUNT, "sources")

struct irq_results
{
    uint32_t cpuid;
#define X(name, count, text) uint32_t name[count];
    IRQ_RESULTS(X)
#undef X
    uint32_t done;
};

void irq_measure(volatile struct irq_results *r);
