/**
 * aon_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define AON_QUESTIONS_DONE 0x600dd00du

// The order is the one of the words in struct aon_results. Times are in us of TIMER0, which runs from the XOSC.
// "flags" is TIMER.ALARM | INTR.TIMER << 4 | INTS.TIMER << 8 | NVIC pending of IRQ 45 << 12 | pending of IRQ 44 << 16.
#define AON_RESULTS(X)                                                                  \
    X(start_timer, "Q1 after a rescue reset: TIMER")                                    \
    X(start_upper, "Q1 READ_TIME_UPPER")                                                \
    X(start_lower, "Q1 READ_TIME_LOWER")                                                \
    X(start_lposc_int, "Q1 LPOSC_FREQ_KHZ_INT")                                         \
    X(start_lposc_frac, "Q1 LPOSC_FREQ_KHZ_FRAC")                                       \
    X(start_xosc_int, "Q1 XOSC_FREQ_KHZ_INT")                                           \
    X(start_xosc_frac, "Q1 XOSC_FREQ_KHZ_FRAC")                                         \
    X(start_ext, "Q1 EXT_TIME_REF")                                                     \
    X(start_inte, "Q1 INTE")                                                            \
    X(stopped_set_read, "Q2 stopped, SET_TIME = 1000: READ_TIME_LOWER")                 \
    X(run_timer_now, "Q2 RUN = 1: TIMER at once")                                       \
    X(run_read_now, "Q2 RUN = 1: READ_TIME_LOWER at once")                              \
    X(run_using_time, "Q2 RUN = 1: time to USING_LPOSC")                                \
    X(run_timer_later, "Q2 RUN = 1: TIMER after 5 ms")                                  \
    X(lposc_delta, "Q2 LPOSC, time of 1000 ticks")                                      \
    X(xosc_switch_now, "Q2 running, USE_XOSC: TIMER at once")                           \
    X(xosc_switch_time, "Q2 running, USE_XOSC: time to USING_XOSC")                     \
    X(xosc_switch_timer, "Q2 running, USE_XOSC: TIMER when switched")                   \
    X(xosc_delta, "Q2 XOSC, time of 100 ticks")                                         \
    X(stop_timer, "Q2 RUN = 0 with XOSC: TIMER after 5 ms")                             \
    X(stop_moves, "Q2 RUN = 0: READ_TIME moves in 5 ms")                                \
    X(rerun_timer, "Q2 RUN = 1 again: TIMER after 5 ms")                                \
    X(rerun_first, "Q2 RUN = 1 again, SET_TIME = 1000: time to 1001")                   \
    X(stopped_use_lposc, "Q2 stopped on XOSC, USE_LPOSC: TIMER after 5 ms")             \
    X(stopped_use_lposc_run, "Q2 then RUN = 1: TIMER at once")                          \
    X(stopped_use_lposc_later, "Q2 then RUN = 1: TIMER after 5 ms")                     \
    X(stopped_use_xosc, "Q2 stopped on LPOSC, USE_XOSC: TIMER after 5 ms")              \
    X(stopped_use_xosc_run, "Q2 then RUN = 1: TIMER at once")                           \
    X(stopped_use_xosc_later, "Q2 then RUN = 1: TIMER after 5 ms")                      \
    X(run_phase, "Q2 stopped 300 us after a tick, 100 us later RUN = 1: time to the next tick") \
    X(clear_phase, "Q2 CLEAR 300 us after a tick: time to the next tick")               \
    X(lposc_back_time, "Q2 running, USE_LPOSC: time to USING_LPOSC")                    \
    X(lposc_back_timer, "Q2 running, USE_LPOSC: TIMER when switched")                   \
    X(ref_div2_delta, "Q2 XOSC, clk_ref / 2, time of 100 ticks")                        \
    X(freq_half_delta, "Q2 XOSC_FREQ_KHZ = 6000, time of 100 ticks")                    \
    X(freq_frac_delta, "Q2 XOSC_FREQ_KHZ = 12.5, time of 10000 ticks")                  \
    X(freq_running_read, "Q2 XOSC_FREQ_KHZ_INT written while running on XOSC: value")   \
    X(freq_running_delta, "Q2 then 6000, time of 100 ticks")                            \
    X(gpio_1khz_timer, "Q2 USE_GPIO_1KHZ, no signal: TIMER after 5 ms")                 \
    X(gpio_1khz_ticks, "Q2 USE_GPIO_1KHZ, no signal: ticks in 5 ms")                    \
    X(gpio_1hz_timer, "Q2 USE_GPIO_1HZ, no signal: TIMER after 5 ms")                   \
    X(gpio_1hz_step, "Q2 USE_GPIO_1HZ, no signal, SET_TIME = 900: READ_TIME_LOWER after 300 ms") \
    X(set_running_reg, "Q3 SET_TIME_15TO0 = 0x5000 while running: SET_TIME_15TO0")      \
    X(set_running_read, "Q3 SET_TIME_15TO0 = 0x5000 while running: READ_TIME_LOWER")    \
    X(run_again_read, "Q3 then RUN = 1 once more while running: READ_TIME_LOWER")       \
    X(clear_timer, "Q3 CLEAR while running at 10000: TIMER at once")                    \
    X(clear_read_now, "Q3 CLEAR while running: READ_TIME_LOWER at once")                \
    X(clear_read_later, "Q3 CLEAR while running: READ_TIME_LOWER after 5.5 ms")         \
    X(clear_set_reg, "Q3 CLEAR while running: SET_TIME_15TO0")                          \
    X(clear_stopped, "Q3 CLEAR while stopped at 10000: READ_TIME_LOWER")                \
    X(run_clear, "Q3 RUN and CLEAR in one write, SET_TIME = 1000: READ_TIME_LOWER")     \
    X(alarm_time, "Q4 SET_TIME = 1000, alarm at 1010: time to ALARM")                   \
    X(alarm_read, "Q4 READ_TIME_LOWER when ALARM is seen")                              \
    X(alarm_timer, "Q4 TIMER after the alarm")                                          \
    X(alarm_flags, "Q4 alarm, INTE = 0: flags")                                         \
    X(alarm_inte, "Q4 alarm, INTE = 2: flags")                                          \
    X(alarm_intr_write, "Q4 INTR = 2 written: flags")                                   \
    X(alarm_zero, "Q4 TIMER written with ALARM = 0: flags")                             \
    X(alarm_set_other, "Q4 SET alias of NONSEC_WRITE: flags")                           \
    X(alarm_set_alias, "Q4 SET alias of ALARM, after the time: flags")                  \
    X(alarm_w1c, "Q4 ALARM = 1 written, alarm enabled, time passed: flags")             \
    X(alarm_w1c_later, "Q4 the same after 5 ms")                                        \
    X(alarm_disable, "Q4 ALARM_ENAB = 0: flags")                                        \
    X(alarm_disabled_w1c, "Q4 ALARM_ENAB = 0, then ALARM = 1 written: flags")           \
    X(alarm_clear_alias, "Q4 ALARM cleared with the CLEAR alias, ALARM_ENAB = 0: flags") \
    X(alarm_xor_alias, "Q4 ALARM cleared with the XOR alias, ALARM_ENAB = 0: flags")    \
    X(alarm_disabled_set_alias, "Q4 SET alias of ALARM, ALARM_ENAB = 0: flags")         \
    X(alarm_past, "Q4 ALARM_TIME = 500 enabled at 1000: flags at once")                 \
    X(alarm_past_later, "Q4 ALARM_TIME = 500 enabled at 1000: flags after 5 ms")        \
    X(alarm_equal, "Q4 stopped, ALARM_TIME = READ_TIME enabled: flags after 5 ms")   \
    X(alarm_stopped_past, "Q4 stopped, ALARM_TIME = READ_TIME - 1 enabled: flags after 5 ms") \
    X(alarm_stopped_future, "Q4 stopped, ALARM_TIME = READ_TIME + 1 enabled: flags after 5 ms") \
    X(alarm_moved, "Q4 ALARM_TIME 2000 moved to 500 while enabled: ALARM_TIME_15TO0")   \
    X(alarm_moved_flags, "Q4 the same: flags after 5 ms")                               \
    X(alarm_fast, "Q4 alarm of 1 tick period 1 us, flags after 5 ms")                   \
    X(alarm_force, "Q4 INTF = 2, no alarm: flags")                                      \
    X(nopass_bad_before, "Q5 BADPASSWD cleared")                                        \
    X(nopass_set_time, "Q5 SET_TIME_15TO0 = 0x1234 without the password: value")        \
    X(nopass_timer, "Q5 TIMER.RUN = 1 without the password: TIMER")                     \
    X(nopass_bad, "Q5 BADPASSWD after them")                                            \
    X(nopass_read_bad, "Q5 BADPASSWD after a write of READ_TIME_LOWER with it")         \
    X(roll_upper, "Q6 before the rollover of LOWER: UPPER")                             \
    X(roll_lower, "Q6 then after 5 ms: LOWER")                                          \
    X(roll_upper_after, "Q6 then: UPPER")                                               \
    X(roll_lower_first, "Q6 before the rollover: LOWER")                                \
    X(roll_upper_second, "Q6 then after 5 ms: UPPER")                                   \
    X(wrap_lower, "Q6 SET_TIME = 2^64 - 2: LOWER after 5.5 ms")                         \
    X(wrap_upper, "Q6 SET_TIME = 2^64 - 2: UPPER after 5.5 ms")

struct aon_results
{
    uint32_t cpuid;
#define X(name, text) uint32_t name;
    AON_RESULTS(X)
#undef X
    uint32_t done;
};

void aon_measure(volatile struct aon_results *r);
