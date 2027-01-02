/**
 * resets_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define RESETS_QUESTIONS_DONE 0x600dd00du
// A word that the case did not write
#define RESETS_NOT_RUN 0xdeadbeefu

#define RESETS_BLOCKS 11

// field, number of words, text. The order is the one of the words in struct resets_results.
#define RESETS_RESULTS(X)                                                                                        \
    X(case_id, 1, "case")                                                                                        \
    X(step, 1, "last step, tells where the bus hangs")                                                           \
    X(faults, 1, "faults outside of a probe, CFSR of the last one")                                              \
    X(q1_reset, 1, "Q1 RESET at the start")                                                                      \
    X(q1_wdsel, 1, "Q1 WDSEL at the start")                                                                      \
    X(q1_done, 1, "Q1 DONE at the start")                                                                        \
    X(q1_all_released, 1, "Q1 DONE after RESET = 0, all clocks on")                                              \
    X(q1_reset_read, 1, "Q1 RESET after RESET = 0")                                                              \
    X(q2_overhead, 1, "Q2 the loop of Q2 for a block that is released already, cycles")                          \
    X(q2_in_reset, 1, "Q2 DONE bits that stay 1 while the block is in reset")                                    \
    X(q2_cycles, 29, "Q2 bit n: cycles to DONE, bit 31: seen by the first read")                                 \
    X(q3, 5 * RESETS_BLOCKS, "Q3 before, read in reset / written and read in reset, after release, CFSR")     \
    X(q4_read_stopped, 1, "Q4 released, then the clock is off: read")                                            \
    X(q4_write_stopped, 1, "Q4 the same, written and read")                                                      \
    X(q4_after_clock, 1, "Q4 the same register when the clock is on again")                                      \
    X(q4_done_stopped, 1, "Q4 DONE 2000 cycles after the release without the clock")                             \
    X(q4_read_not_done, 1, "Q4 read then")                                                                       \
    X(q4_write_not_done, 1, "Q4 written and read then")                                                          \
    X(q4_done_clock, 1, "Q4 DONE when the clock is on again")                                                    \
    X(q4_read_done, 1, "Q4 read then")                                                                           \
    X(q4_faults, 1, "Q4 faults")                                                                                 \
    X(q5_uart, 11, "Q5 UART FR, RIS, IMSC, pending / FR, RIS, IMSC, CR, pending, pending cleared / received later") \
    X(q5_spi, 10, "Q5 SPI SR, RIS, IMSC, pending / SR, RIS, IMSC, pending, pending cleared / received later")    \
    X(q5_dma, 8, "Q5 DMA CTRL, COUNT, INTS0, pending / CTRL, COUNT, INTS0, pending cleared")                      \
    X(q5_dma_later, 1, "Q5 DMA words written after the reset")                                                   \
    X(q5_pwm, 6, "Q5 PWM CTR, INTS0, pending / CTR, EN, pending cleared")                                         \
    X(q5_timer, 8, "Q5 TIMER RAWL, ARMED, INTS, pending / RAWL, ARMED, INTS, pending cleared")                    \
    X(q6_count, 6, "Q6 COUNT: start, reset, 50000 cycles later, release, 50000 cycles later, UART set up again") \
    X(q6_busy, 1, "Q6 BUSY in reset, after release, at the end")                                                 \
    X(q7_wdsel, 7, "Q7 WDSEL: all ones, plain, SET, XOR, CLEAR, byte 1 = 0x15, half-word 1 = 0x0a5a")            \
    X(q7_done, 1, "Q7 DONE changed by a write of 0")                                                             \
    X(q8_plain, 4, "Q8 ISO = 0, pull-up: pad, GPIO_IN / pad in reset, pad after release")                        \
    X(q8_isolated, 5, "Q8 ISO = 1, pull-up: pad, GPIO_IN / pad after release, GPIO_IN with IE, with ISO = 0")     \
    X(q8_in_reset, 4, "Q8 pad in reset, ISO written by SET: read, after release / by CLEAR: read, after release")  \
    X(q9_before, 7, "Q9 CTRL, STATUS, INTR2, INTE2, SIO OUT, OE, pending")                                       \
    X(q9_after, 7, "Q9 after a reset of IO_BANK0, the same")                                                     \
    X(q9_pending_cleared, 1, "Q9 pending after it is cleared")                                                   \
    X(q9_status, 1, "Q9 STATUS with FUNCSEL = SIO again")                                                        \
    X(q9_pad, 2, "Q9 pad before and after a reset of IO_BANK0")                                                  \
    X(q10_rebooted, 1, "Q10 the vector ran")                                                                     \
    X(q10_done_early, 1, "Q10 DONE in the first reads after TRIGGER, ANDed")                                     \
    X(q10_regs, 5, "Q10 PWM TOP, PWM EN, UART IBRD, UART CR, DMA READ_ADDR")                                     \
    X(q10_resets, 3, "Q10 RESET, WDSEL, DONE")                                                                   \
    X(q10_watchdog, 2, "Q10 WATCHDOG CTRL, REASON")                                                              \
    X(q10_held, 3, "Q10 without the tick, DONE: after a pulse of RESET, with the tick, after another pulse")       \
    X(q11, 30, "Q11 ADC UART SPI PWM TIMER DMA PIO I2C PLL IO: changed registers, survivors, offset of the first") \
    X(q12_count, 6, "Q12 COUNT of a DMA to TXF0: full FIFO, reset, 50000 cycles later, release, 50000 cycles later, SM runs") \
    X(q12_busy, 1, "Q12 BUSY in reset, after release, at the end")                                               \
    X(q12_status, 3, "Q12 STATUS of the pin that the PIO drives high: before, in reset, after release")          \
    X(q12_pio, 7, "Q12 PIO INTS0, FLEVEL, pending / INTS0, FLEVEL, CTRL after release, pending cleared") \
    X(q13_running, 2, "Q13 PIO0 enables SM0 and sets flag 2 of PIO1: CTRL, IRQ of PIO1")                          \
    X(q13_in_reset, 4, "Q13 the same while PIO1 is in reset: CTRL, IRQ of PIO1 in reset / after release")         \
    X(q14_level, 4, "Q14 IO_BANK0 is reset, the level rises by it, level high enabled: INTR, pending before / INTR after, pending in 100 resets") \
    X(q14_edge, 4, "Q14 the same with edge high enabled")

struct resets_results
{
    uint32_t cpuid;
#define X(name, count, text) uint32_t name[count];
    RESETS_RESULTS(X)
#undef X
    uint32_t done;
};

void resets_measure(volatile struct resets_results *r, uint32_t case_id);
