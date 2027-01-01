/**
 * adc_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define ADC_QUESTIONS_DONE 0x600dd00du

// The order is the one of the words in struct adc_results.
// A text that starts with "T " is a time in cycles of clk_sys, decode.py divides it by ratio.
// A text that starts with "P " is the time of 64 periods.
#define ADC_RESULTS(X)                                                                                         \
    X(package, "SYSINFO PACKAGE_SEL (RP2350: 0 = QFN80, 1 = QFN60)")                                           \
    X(reset_cs, "after a reset: CS")                                                                           \
    X(reset_fcs, "  FCS")                                                                                      \
    X(reset_intr, "  INTR")                                                                                    \
    X(all_cs, "AINSEL and RROBIN written with ones: CS")                                                       \
    X(en_time, "T EN = 1 to READY")                                                                            \
    X(once_cs, "START_ONCE: CS right after")                                                                   \
    X(once_time, "T   START_ONCE to READY")                                                                    \
    X(once_time_2, "T   again")                                                                                \
    X(once_time_div, "T   with DIV.INT = 999")                                                                 \
    X(p_0, "P DIV 0")                                                                                          \
    X(p_frac, "P DIV 0.5")                                                                                     \
    X(p_1, "P DIV 1")                                                                                          \
    X(p_50, "P DIV 50")                                                                                        \
    X(p_50_5, "P DIV 50.5")                                                                                    \
    X(p_94, "P DIV 94")                                                                                        \
    X(p_95, "P DIV 95")                                                                                        \
    X(p_95_5, "P DIV 95.5")                                                                                    \
    X(p_96, "P DIV 96")                                                                                        \
    X(p_97, "P DIV 97")                                                                                        \
    X(p_100, "P DIV 100")                                                                                      \
    X(p_200, "P DIV 200")                                                                                      \
    X(p_200_5, "P DIV 200.5")                                                                                  \
    X(p_200_25, "P DIV 200.25")                                                                                \
    X(many_300, "T DIV 999 written, START_MANY 300 later: START_MANY to first sample")                         \
    X(many_700, "T   START_MANY 700 later")                                                                    \
    X(many_div, "T DIV written 500 after a sample: write to next sample")                                      \
    X(between_cs, "DIV 999, 500 after START_MANY: CS")                                                         \
    X(en0_cs, "EN = 0 in a conversion (at 40): CS")                                                            \
    X(en0_later, "  200 later: CS")                                                                            \
    X(en0_level, "  FCS")                                                                                      \
    X(en0_on_cs, "  EN = 1, 200 later: CS")                                                                    \
    X(en0_on_level, "  FCS")                                                                                   \
    X(many0_level, "EN = 0 with START_MANY at 40, 400 later: FCS")                                             \
    X(many0_cs, "  CS")                                                                                        \
    X(many0_on, "  EN = 1, 150 later: FCS")                                                                    \
    X(off_once_cs, "START_ONCE with EN = 0: CS")                                                               \
    X(off_once_later, "  200 later: CS")                                                                       \
    X(off_once_on, "  EN = 1, 200 later: CS")                                                                  \
    X(off_once_level, "  FCS")                                                                                 \
    X(same_cs, "EN and START_ONCE in one write after a reset, 300 later: CS")                                  \
    X(same_level, "  FCS")                                                                                     \
    X(twice_time, "T START_ONCE again at 50: first start to READY")                                            \
    X(twice_level, "  300 later: FCS")                                                                         \
    X(stop_cs, "START_MANY = 0 at 40: CS")                                                                     \
    X(stop_time, "T   start to READY")                                                                         \
    X(stop_level, "  300 later: FCS")                                                                          \
    X(rr_once_before, "RROBIN 6, AINSEL 0, START_ONCE: CS right after")                                        \
    X(rr_once_after, "  CS after it")                                                                          \
    X(rr_next_3, "RROBIN 6, AINSEL 3, START_ONCE: CS after it")                                                \
    X(rr_next_2, "RROBIN 6, AINSEL 2, START_ONCE: CS after it")                                                \
    X(rr_next_15, "RROBIN 6, AINSEL max, START_ONCE: CS after it")                                             \
    X(rr_single, "RROBIN 2, AINSEL 1, START_ONCE: CS after it")                                                \
    X(in_0, "TS_EN = 1, AINSEL 0: RESULT")                                                                     \
    X(in_1, "  1") X(in_2, "  2") X(in_3, "  3") X(in_4, "  4") X(in_5, "  5")                                 \
    X(in_6, "  6") X(in_7, "  7") X(in_8, "  8") X(in_9, "  9") X(in_10, "  10")                               \
    X(in_11, "  11") X(in_12, "  12") X(in_13, "  13") X(in_14, "  14") X(in_15, "  15")                       \
    X(ts_off, "TS_EN = 0, temperature input: RESULT")                                                          \
    X(late_ainsel, "AINSEL temperature -> 9 (RP2040: 7) at 40 of a conversion: RESULT")                        \
    X(thresh0, "THRESH = 0, empty FIFO: INTR")                                                                 \
    X(thresh8, "8 samples, THRESH = 8: INTR")                                                                  \
    X(thresh9, "  THRESH = 9: INTR")                                                                           \
    X(irq_none, "8 samples, THRESH = 1, INTE = 0: INTS | pending << 4")                                        \
    X(irq_inte, "  INTE = 1: INTS | pending << 4")                                                             \
    X(irq_empty, "  FIFO drained, pending cleared: INTS | pending << 4")                                       \
    X(irq_force, "  INTE = 0, INTF = 1: INTS | pending << 4")                                                  \
    X(over_fcs, "9 samples: FCS")                                                                              \
    X(under_value, "read of the empty FIFO")                                                                   \
    X(under_last, "  the last valid word was")                                                                 \
    X(under_fcs, "  FCS")                                                                                      \
    X(off_fcs, "3 samples, FCS.EN = 0: FCS")                                                                   \
    X(off_read, "  a read, FCS")                                                                               \
    X(shift_plain, "2 samples without SHIFT: first")                                                           \
    X(shift_late, "  SHIFT = 1 afterwards: second")                                                            \
    X(shift_on, "sample with SHIFT = 1")                                                                       \
    X(fifo_write, "3 samples, FIFO written: FCS")                                                              \
    X(fifo_set, "3 samples, SET alias of FIFO written with 0: FCS")                                            \
    X(fifo_alias, "3 samples, FIFO read at +0x2000: FCS")                                                      \
    X(fifo_byte, "3 samples, 8-bit read of FIFO + 1")                                                          \
    X(fifo_byte_fcs, "  FCS")                                                                                  \
    X(dma_wait, "4 samples waiting, FCS.EN = 1, THRESH 1, DMA of 4: words left")                               \
    X(dma_off, "  the same with FCS.EN = 0: words left")                                                       \
    X(dma_thresh, "6 samples, THRESH 4, DMA of 6: words left, while it runs")                                  \
    X(dma_thresh_fcs, "  FCS")                                                                                 \
    X(dma_0, "FIFO empty, THRESH 0, DMA of 4: words left")                                                     \
    X(dma_0_fcs, "  FCS")                                                                                      \
    X(dma_noreq, "4 samples, DREQ_EN = 0, DMA of 4: words left")                                               \
    X(w_zero, "UNDER set, FCS written with EN only: FCS")                                                      \
    X(w_flag, "  written with UNDER: FCS")                                                                     \
    X(w_set_other, "  SET alias with SHIFT: FCS")                                                              \
    X(w_xor_other, "  XOR alias with SHIFT: FCS")                                                              \
    X(w_clear_other, "  CLEAR alias with SHIFT: FCS")                                                          \
    X(w_set_flag, "  SET alias with UNDER: FCS")                                                               \
    X(w_xor_flag, "  XOR alias with UNDER: FCS")                                                               \
    X(w_clear_flag, "  CLEAR alias with UNDER: FCS")                                                           \
    X(w_byte, "  8-bit write of 5 to FCS + 3: FCS")                                                            \
    X(read_time, "T one read of CS")                                                                           \
    X(write_time, "T one write of CS")                                                                         \
    X(see_start, "T one read after START_ONCE: first delay with READY = 0")                                    \
    X(see_level, "T   with LEVEL = 1")                                                                         \
    X(see_result, "T   with the new RESULT")                                                                   \
    X(see_ainsel, "T   with the next AINSEL (RROBIN)")                                                         \
    X(see_ready, "T   with READY = 1")                                                                         \
    X(div_en0, "T DIV 999 with EN = 0, EN and START_MANY 300 later: to first sample")                          \
    X(div_same, "T DIV 999 with START_MANY, DIV written 300 after START_MANY: write to first sample")          \
    X(dma_few, "DMA of 16, THRESH 4, 3 samples, 1000 cycles later: moved | LEVEL << 8")                        \
    X(dma_few_4, "  4 samples")                                                                                \
    X(dma_few_5, "  5 samples")                                                                                \
    X(dma_few_6, "  6 samples")                                                                                \
    X(dma_few_7, "  7 samples")                                                                                \
    X(dma_few_8, "  8 samples")                                                                                \
    X(dma_empty_0, "DMA of 16, FIFO empty, THRESH 0: moved | LEVEL << 8 | UNDER << 8")                         \
    X(dma_empty_1, "  THRESH 1")                                                                               \
    X(dma_empty_4, "  THRESH 4")                                                                               \
    X(dma_step_0, "DMA of 16, THRESH 4, FIFO empty, samples one by one: moved | LEVEL << 8 after 1")           \
    X(dma_step_1, "  2")                                                                                       \
    X(dma_step_2, "  3")                                                                                       \
    X(dma_step_3, "  4")                                                                                       \
    X(dma_step_4, "  5")                                                                                       \
    X(dma_step_5, "  6")                                                                                       \
    X(dma_step_6, "  7")                                                                                       \
    X(dma_step_7, "  8")                                                                                       \
    X(dma_step_8, "  9")                                                                                       \
    X(dma_step_9, "  10")                                                                                      \
    X(dma_fast_0, "  the same with THRESH 1: 1")                                                               \
    X(dma_fast_1, "  2")                                                                                       \
    X(dma_fast_2, "  3")                                                                                       \
    X(dma_many_left, "THRESH 1, START_MANY, DMA of 64: words left after 64 * 96 + 200")                        \
    X(dma_many_fcs, "  FCS")

// Changes seen by polling: number of changes, then pairs of time in cycles of clk_sys and state.
// State: READY | AINSEL << 4 | LEVEL << 8
#define ADC_TRACES(X)                                                                                          \
    X("RROBIN 6, AINSEL 0, DIV 0")                                                                             \
    X("RROBIN 6, AINSEL 0, DIV 199")                                                                           \
    X("DIV 50")

#define ADC_TRACE_COUNT 3
#define ADC_TRACE_LENGTH 30

struct adc_trace
{
    uint32_t count;
    struct
    {
        uint32_t time;
        uint32_t state;
    } change[ADC_TRACE_LENGTH];
};

struct adc_results
{
    uint32_t cpuid;
#define X(name, text) uint32_t name;
    ADC_RESULTS(X)
#undef X
    uint32_t ratio; // cycles of clk_sys in a cycle of clk_adc
    struct adc_trace trace[ADC_TRACE_COUNT];
    uint32_t done;
};

void adc_measure(volatile struct adc_results *r);
