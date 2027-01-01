/**
 * timer_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define TIMER_QUESTIONS_DONE 0x600dd00du

// The order is the one of the words in struct timer_results.
// Q2 values are INTS | (NVIC pending << 4) | (INTR << 8), for one alarm.
#define TIMER_RESULTS(X)                                                                                       \
    X(armed_read, "Q1 arm alarms 0 and 1: ARMED")                                                             \
    X(armed_plain_zero, "Q1 all armed, plain ARMED = 0: ARMED")                                                \
    X(armed_plain_one, "Q1 all armed, plain ARMED = 1: ARMED")                                                 \
    X(armed_plain_five, "Q1 all armed, plain ARMED = 5: ARMED")                                                \
    X(armed_set, "Q1 all armed, SET alias of ARMED = 5: ARMED")                                                \
    X(armed_xor, "Q1 all armed, XOR alias of ARMED = 5: ARMED")                                                \
    X(armed_clear, "Q1 all armed, CLEAR alias of ARMED = 5: ARMED")                                            \
    X(irq0_000, "Q2 alarm 0, INTR/INTE/INTF = 0 0 0")                                                          \
    X(irq0_001, "Q2 alarm 0, INTR/INTE/INTF = 0 0 1")                                                          \
    X(irq0_010, "Q2 alarm 0, INTR/INTE/INTF = 0 1 0")                                                          \
    X(irq0_011, "Q2 alarm 0, INTR/INTE/INTF = 0 1 1")                                                          \
    X(irq0_100, "Q2 alarm 0, INTR/INTE/INTF = 1 0 0")                                                          \
    X(irq0_101, "Q2 alarm 0, INTR/INTE/INTF = 1 0 1")                                                          \
    X(irq0_110, "Q2 alarm 0, INTR/INTE/INTF = 1 1 0")                                                          \
    X(irq0_111, "Q2 alarm 0, INTR/INTE/INTF = 1 1 1")                                                          \
    X(irq1_000, "Q2 alarm 1, INTR/INTE/INTF = 0 0 0")                                                          \
    X(irq1_001, "Q2 alarm 1, INTR/INTE/INTF = 0 0 1")                                                          \
    X(irq1_010, "Q2 alarm 1, INTR/INTE/INTF = 0 1 0")                                                          \
    X(irq1_011, "Q2 alarm 1, INTR/INTE/INTF = 0 1 1")                                                          \
    X(irq1_100, "Q2 alarm 1, INTR/INTE/INTF = 1 0 0")                                                          \
    X(irq1_101, "Q2 alarm 1, INTR/INTE/INTF = 1 0 1")                                                          \
    X(irq1_110, "Q2 alarm 1, INTR/INTE/INTF = 1 1 0")                                                          \
    X(irq1_111, "Q2 alarm 1, INTR/INTE/INTF = 1 1 1")                                                          \
    X(irq2_000, "Q2 alarm 2, INTR/INTE/INTF = 0 0 0")                                                          \
    X(irq2_001, "Q2 alarm 2, INTR/INTE/INTF = 0 0 1")                                                          \
    X(irq2_010, "Q2 alarm 2, INTR/INTE/INTF = 0 1 0")                                                          \
    X(irq2_011, "Q2 alarm 2, INTR/INTE/INTF = 0 1 1")                                                          \
    X(irq2_100, "Q2 alarm 2, INTR/INTE/INTF = 1 0 0")                                                          \
    X(irq2_101, "Q2 alarm 2, INTR/INTE/INTF = 1 0 1")                                                          \
    X(irq2_110, "Q2 alarm 2, INTR/INTE/INTF = 1 1 0")                                                          \
    X(irq2_111, "Q2 alarm 2, INTR/INTE/INTF = 1 1 1")                                                          \
    X(irq3_000, "Q2 alarm 3, INTR/INTE/INTF = 0 0 0")                                                          \
    X(irq3_001, "Q2 alarm 3, INTR/INTE/INTF = 0 0 1")                                                          \
    X(irq3_010, "Q2 alarm 3, INTR/INTE/INTF = 0 1 0")                                                          \
    X(irq3_011, "Q2 alarm 3, INTR/INTE/INTF = 0 1 1")                                                          \
    X(irq3_100, "Q2 alarm 3, INTR/INTE/INTF = 1 0 0")                                                          \
    X(irq3_101, "Q2 alarm 3, INTR/INTE/INTF = 1 0 1")                                                          \
    X(irq3_110, "Q2 alarm 3, INTR/INTE/INTF = 1 1 0")                                                          \
    X(irq3_111, "Q2 alarm 3, INTR/INTE/INTF = 1 1 1")                                                          \
    X(irq_deassert, "Q2 alarm 0 fired with INTE = 1, INTR cleared, then ICPR")                                  \
    X(intr_plain_zero, "Q3 raw INTR = 0xf, plain INTR = 0: INTR")                                              \
    X(intr_plain_five, "Q3 raw INTR = 0xf, plain INTR = 5: INTR")                                              \
    X(intr_set, "Q3 raw INTR = 0xf, SET alias of INTR = 5: INTR")                                              \
    X(intr_xor, "Q3 raw INTR = 0xf, XOR alias of INTR = 5: INTR")                                              \
    X(intr_clear, "Q3 raw INTR = 0xf, CLEAR alias of INTR = 5: INTR")                                          \
    X(inte_plain, "Q3 INTE = 5, plain INTE = 0xa: INTE")                                                       \
    X(inte_set, "Q3 INTE = 5, SET alias of INTE = 0xa: INTE")                                                  \
    X(inte_xor, "Q3 INTE = 5, XOR alias of INTE = 0xa: INTE")                                                  \
    X(inte_clear, "Q3 INTE = 5, CLEAR alias of INTE = 0xa: INTE")                                              \
    X(intf_plain, "Q3 INTF = 5, plain INTF = 0xa: INTF")                                                       \
    X(intf_set, "Q3 INTF = 5, SET alias of INTF = 0xa: INTF")                                                  \
    X(intf_xor, "Q3 INTF = 5, XOR alias of INTF = 0xa: INTF")                                                  \
    X(intf_clear, "Q3 INTF = 5, CLEAR alias of INTF = 0xa: INTF")                                              \
    X(ints_plain, "Q3 INTE = 5, INTF = 0xa, plain INTS = 0xf: INTS")                                           \
    X(ints_set, "Q3 INTE = 5, INTF = 0xa, SET alias of INTS = 0xf: INTS")                                      \
    X(ints_xor, "Q3 INTE = 5, INTF = 0xa, XOR alias of INTS = 0xf: INTS")                                      \
    X(ints_clear, "Q3 INTE = 5, INTF = 0xa, CLEAR alias of INTS = 0xf: INTS")                                  \
    X(alarm_readback, "Q4 ALARM2 = 0x12345678: ALARM2")                                                        \
    X(past_readback, "Q4 counter = 0x1000, ALARM0 = 0xf9c: ALARM0")                                            \
    X(past_intr, "Q4 past target, later: INTR")                                                                \
    X(past_armed, "Q4 past target, later: ARMED")                                                              \
    X(wrap_readback, "Q4 counter near wrap, ALARM0 = 0x10: ALARM0")                                            \
    X(wrap_armed_before, "Q4 across wrap, before: ARMED")                                                      \
    X(wrap_intr_before, "Q4 across wrap, before: INTR")                                                        \
    X(wrap_intr_after, "Q4 across wrap, after: INTR")                                                          \
    X(wrap_armed_after, "Q4 across wrap, after: ARMED")                                                        \
    X(border_equal_readback, "Q4 PAUSE, ALARM0 = TIMELR: ALARM0")                                              \
    X(border_equal_armed_now, "Q4 ALARM0 = TIMELR, just after write: ARMED")                                   \
    X(border_equal_intr_now, "Q4 ALARM0 = TIMELR, just after write: INTR")                                     \
    X(border_equal_intr_after, "Q4 ALARM0 = TIMELR, after unpause: INTR")                                      \
    X(border_equal_armed_after, "Q4 ALARM0 = TIMELR, after unpause: ARMED")                                    \
    X(border_plus1_readback, "Q4 PAUSE, ALARM0 = TIMELR + 1: ALARM0")                                          \
    X(border_plus1_armed_now, "Q4 ALARM0 = TIMELR + 1, just after write: ARMED")                               \
    X(border_plus1_intr_now, "Q4 ALARM0 = TIMELR + 1, just after write: INTR")                                 \
    X(border_plus1_intr_after, "Q4 ALARM0 = TIMELR + 1, after unpause: INTR")                                  \
    X(border_plus1_armed_after, "Q4 ALARM0 = TIMELR + 1, after unpause: ARMED")                                \
    X(tick_ctrl_before, "TICKS Timer0 CTRL at the start, before the program starts it")                         \
    X(tick_cycles_before, "TICKS Timer0 CYCLES at the start")                                                  \
    X(tick_armed_initial, "Q5 alarm armed before stopping tick: ARMED")                                        \
    X(tick_counter_initial, "Q5 counter before stopping tick")                                                 \
    X(tick_armed_stopped, "Q5 alarm while tick stopped: ARMED")                                                \
    X(tick_counter_stopped, "Q5 counter after waiting with tick stopped")                                      \
    X(tick_armed_restarted, "Q5 alarm just after tick restart: ARMED")                                         \
    X(tick_counter_restarted, "Q5 counter just after tick restart")                                            \
    X(tick_intr_after, "Q5 later after tick restart: INTR")                                                    \
    X(tick_armed_after, "Q5 later after tick restart: ARMED")

struct timer_results
{
    uint32_t cpuid;
#define X(name, text) uint32_t name;
    TIMER_RESULTS(X)
#undef X
    uint32_t done;
};

void timer_measure(volatile struct timer_results *r);
