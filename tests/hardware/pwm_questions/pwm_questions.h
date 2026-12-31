/**
 * pwm_questions.h
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define PWM_QUESTIONS_DONE 0x600dd00du

// The order is the one of the words in struct pwm_results
#define PWM_RESULTS(X)                                                                      \
    X(top_first_ctr, "TOP = 3 with EN = 0, then EN = 1: CTR after hundreds of cycles")      \
    X(top_first_intr, "  INTR")                                                             \
    X(cc_reset_out, "after a reset, EN = 0: output A")                                      \
    X(cc_disabled_out, "  CC_A = 0x100, still EN = 0: output A")                            \
    X(cc_enabled_out, "  EN = 1, before the first wrap: output A")                          \
    X(cc_enabled_ctr, "  CTR")                                                              \
    X(inv_disabled_out, "A_INV = 1 after a reset, EN = 0: output A")                        \
    X(halt_running_out, "stopped in a period with CC_A = 0x100: output A")                  \
    X(halt_disabled_ctr, "  CTR")                                                           \
    X(halt_disabled_out, "  CC_A = 0: output A")                                            \
    X(halt_enabled_out, "  EN = 1, one or two counts later: output A")                      \
    X(halt_enabled_ctr, "  CTR")                                                            \
    X(halt_later_out, "  many counts later, same period: output A")                         \
    X(halt_later_ctr, "  CTR")                                                              \
    X(zero_before_out, "the same, CTR = 0 before CC_A = 0, then EN = 1: output A")          \
    X(zero_before_ctr, "  CTR")                                                             \
    X(zero_after_out, "the same, CTR = 0 after CC_A = 0, then EN = 1: output A")            \
    X(zero_after_ctr, "  CTR")                                                              \
    X(start_at_5_out, "after a reset CTR = 5, CC_A = 0x100, then EN = 1: output A")         \
    X(start_at_5_ctr, "  CTR")                                                              \
    X(start_cc_first_out, "after a reset CC_A = 0x100, CTR = 5, then EN = 1: output A")     \
    X(start_cc_first_ctr, "  CTR")                                                          \
    X(cc_at_zero_out, "running, CC_A = 0x100 written while CTR = 0, one count later: output A")\
    X(cc_at_zero_ctr, "  CTR")                                                              \
    X(top_at_zero_ctr, "running, TOP = 3 written while CTR = 0, later: CTR")                \
    X(top_at_zero_intr, "  INTR")                                                           \
    X(live_cc_out, "running with CC_A = 0, CC_A = 0x100 written: output A")                 \
    X(live_cc_ctr, "  CTR")                                                                 \
    X(retop_stopped_ctr, "stopped in a period with TOP = 0xffff: CTR")                      \
    X(retop_top, "  TOP written with EN = 0")                                               \
    X(retop_ctr, "  EN = 1, later: CTR")                                                    \
    X(retop_intr, "  INTR")                                                                 \
    X(live_top_ctr, "TOP = 2000 written while running with 0xffff, later: CTR")             \
    X(live_top_intr, "  INTR")                                                              \
    X(above_top_ctr, "CTR = 100, TOP = 3 with EN = 0, then EN = 1, later: CTR")             \
    X(above_top_intr, "  INTR")                                                             \
    X(adv_ctr_1, "PH_ADV with EN = 0, once: CTR")                                           \
    X(adv_csr_1, "  CSR")                                                                   \
    X(adv_ctr_2, "  twice: CTR")                                                            \
    X(irq_000, "INTR, INTE, INTF = 0 0 0: INTS | pending << 4 | INTR << 8")                 \
    X(irq_001, "  0 0 1")                                                                   \
    X(irq_010, "  0 1 0")                                                                   \
    X(irq_011, "  0 1 1")                                                                   \
    X(irq_100, "  1 0 0")                                                                   \
    X(irq_101, "  1 0 1")                                                                   \
    X(irq_110, "  1 1 0")                                                                   \
    X(irq_111, "  1 1 1")                                                                   \
    X(intr_set, "INTR = 1, SET alias with 1: INTR")                                         \
    X(intr_xor, "INTR = 1, XOR alias with 1: INTR")                                         \
    X(intr_clear, "INTR = 1, CLEAR alias with 1: INTR")                                     \
    X(narrow_word, "CC = 0, 16-bit write of 0x1234 to CC: CC")                              \
    X(narrow_high, "  16-bit write of 0x5678 to CC + 2: CC")                                \
    X(narrow_byte, "  8-bit write of 0xab to CC: CC")                                       \
    X(narrow_4000, "  RP2350, 16-bit write of 0x1234 at +0x4000: CC")                       \
    X(first_count_time, "DIV = 255 after a reset, cycles from the start: first count")      \
    X(second_count_time, "  second count")                                                  \
    X(restart_time, "stopped about 70 cycles after a count, cycles from the restart: next count")\
    X(correct_intr_1, "phase-correct, TOP = 3, DIV = 255, cycles from the start: INTR")     \
    X(correct_intr_2, "  INTR again")                                                       \
    X(correct_leaves_0, "  CTR leaves 0")                                                   \
    X(correct_top_0_ctr, "phase-correct, TOP = 0, later: CTR")                              \
    X(correct_top_0_intr, "  INTR")                                                         \
    X(adv_reset_out, "after a reset CC_A = 0x100, PH_ADV with EN = 0: output A")            \
    X(stopped_out, "CC_A = 2, stopped at CTR = 1: output A")                                \
    X(stopped_inv_out, "  A_INV = 1: output A")                                             \
    X(stopped_ctr_out, "  A_INV = 0, CTR = 10: output A")                                   \
    X(stopped_adv_out, "  CTR = 1, then PH_ADV: output A")                                  \
    X(stopped_adv_ctr, "  CTR")                                                             \
    X(ret_csr, "PH_RET with EN = 0: CSR")                                                   \
    X(rise_started_high, "rising edges, DIV = 2.5, started with B high: CTR")               \
    X(edges_2_0, "rising edges that count, bit n is edge n, DIV = 2 0/16")                  \
    X(edges_1_1, "  1 1/16")                                                                \
    X(edges_1_8, "  1 8/16")                                                                \
    X(edges_1_15, "  1 15/16")                                                              \
    X(edges_2_8, "  2 8/16")                                                                \
    X(edges_3_4, "  3 4/16")                                                                \
    X(edges_3_13, "  3 13/16")                                                              \
    X(edges_fall_2_8, "falling edges, 2 8/16")

struct pwm_results
{
    uint32_t cpuid;
#define X(name, text) uint32_t name;
    PWM_RESULTS(X)
#undef X
    uint32_t done;
};

void pwm_measure(volatile struct pwm_results *r);
