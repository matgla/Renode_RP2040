/**
 * watchdog_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define WATCHDOG_QUESTIONS_DONE 0x600dd00du

// The order is the one of the words in struct watchdog_results. Q1 aliases
// and Q5 are sampled by measure.sh with the debugger, not by executing the
// alias write in the core (a core alias write faults on this board).
#define WATCHDOG_RESULTS(X)                                                                                      \
    X(case_id, "case: 0=Q1/Q3, 2=Q2, 4=Q4 trigger, 5=Q4 timeout, 7=Q4b, 8=Q4c, 9=Q5b")                                          \
    X(load_read_plain, "Q1 plain LOAD read after LOAD = 0x123456")                                               \
    X(load_time_plain, "Q1 CTRL.TIME after plain LOAD = 0x123456")                                               \
    X(disabled_time, "Q3 LOAD = 0x654321 while disabled: CTRL.TIME")                                             \
    X(disabled_load_read, "Q3 LOAD read while disabled")                                                         \
    X(initial_ctrl, "Q2/Q4 CTRL before the trigger or enable")                                                   \
    X(initial_time, "Q2/Q4 CTRL.TIME before the trigger or enable")                                              \
    X(tick_ctrl, "Q2/Q4 TICKS.WATCHDOG.CTRL after starting the tick")                                            \
    X(rebooted, "Q2/Q4 a watchdog reboot ran the scratch vector")                                                \
    X(reason, "Q2/Q4 WATCHDOG.REASON after the case")                                                            \
    X(time, "Q2/Q4 CTRL.TIME after the case")                                                                    \
    X(ctrl, "Q2/Q4 full WATCHDOG.CTRL after the case")                                                           \
    X(scratch0, "Q2/Q4 WATCHDOG.SCRATCH0 marker")                                                                \
    X(psm_wdsel, "Q2/Q4 PSM.WDSEL after the case")                                                               \
    X(resets_wdsel, "Q2/Q4 RESETS.WDSEL after the case")                                                         \
    X(powman_wdsel, "Q2/Q4 POWMAN.WDSEL after the case")

// Six words in the Q1 alias section: LOAD readback and CTRL.TIME for SET,
// XOR and CLEAR, in that order.
#define WATCHDOG_ALIAS_RESULTS(X)                                                                                \
    X(load_read_set, "Q1 SET alias: LOAD readback")                                                              \
    X(load_time_set, "Q1 SET alias: CTRL.TIME")                                                                  \
    X(load_read_xor, "Q1 XOR alias: LOAD readback")                                                              \
    X(load_time_xor, "Q1 XOR alias: CTRL.TIME")                                                                  \
    X(load_read_clear, "Q1 CLEAR alias: LOAD readback")                                                          \
    X(load_time_clear, "Q1 CLEAR alias: CTRL.TIME")

struct watchdog_results
{
    uint32_t cpuid;
#define X(name, text) uint32_t name;
    WATCHDOG_RESULTS(X)
#undef X
    uint32_t done;
};

void watchdog_measure(volatile struct watchdog_results *r, uint32_t case_id);
