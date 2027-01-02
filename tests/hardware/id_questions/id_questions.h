/**
 * id_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define ID_QUESTIONS_DONE 0x600dd00du
#define SFDP_WORDS 64

// The order is the one of the words in struct id_results. Bytes read from the flash are packed
// with the first one in the lowest byte.
#define ID_RESULTS(X)                                                                      \
    X(rom_functions, "bootrom functions found: IF, EX, GS, FC, XM (bits 0-4)")             \
    X(flash_different, "commands repeated because two answers differ")                     \
    X(jedec, "JEDEC ID, 0x9f, four bytes")                                                 \
    X(uid0, "Q1 0x4b, bytes 0-3")                                                          \
    X(uid1, "Q1 0x4b, bytes 4-7")                                                          \
    X(uid2, "Q1 0x4b, bytes 8-11")                                                         \
    X(uid3, "Q1 0x4b, bytes 12-15")                                                        \
    X(uid4, "Q1 0x4b, bytes 16-19")                                                        \
    X(uid5, "Q1 0x4b, bytes 20-23")                                                        \
    X(sr1, "Q3 0x05, four bytes")                                                          \
    X(sr2, "Q3 0x35, four bytes")                                                          \
    X(sr3, "Q3 0x15, four bytes")                                                          \
    X(id90, "Q4 0x90, address 0, four bytes")                                              \
    X(id90_1, "Q4 0x90, address 1, four bytes")                                            \
    X(idab, "Q4 0xab, three dummy bytes, four bytes")                                      \
    X(sys_info_rc, "Q5 get_sys_info(CHIP_INFO), rescue reset, return")                     \
    X(sys_info0, "Q5 CHIP_INFO word 0, rescue reset")                                      \
    X(sys_info1, "Q5 CHIP_INFO word 1, rescue reset")                                      \
    X(sys_info2, "Q5 CHIP_INFO word 2, rescue reset")                                      \
    X(sys_info3, "Q5 CHIP_INFO word 3, rescue reset")                                      \
    X(otp_ecc0, "Q5 OTP_DATA, word at 0x0 (rows 0 and 1)")                                 \
    X(otp_ecc1, "Q5 OTP_DATA, word at 0x4 (rows 2 and 3)")                                 \
    X(otp_half1, "Q5 OTP_DATA, halfword at 0x2")                                           \
    X(otp_guarded0, "Q5 OTP_DATA_GUARDED, word at 0x0")                                    \
    X(otp_raw0, "Q5 OTP_DATA_RAW, row 0")                                                  \
    X(otp_raw1, "Q5 OTP_DATA_RAW, row 1")                                                  \
    X(otp_raw2, "Q5 OTP_DATA_RAW, row 2")                                                  \
    X(otp_raw3, "Q5 OTP_DATA_RAW, row 3")                                                  \
    X(otp_raw_guarded0, "Q5 OTP_DATA_RAW_GUARDED, row 0")                                  \
    X(randid_nonzero, "Q5 RANDID rows 4-11 that are not 0, one bit each")                  \
    X(latch_low, "Q6 counter 5:fffffff0, TIMELR")                                          \
    X(latch_high, "Q6 after the wrap, TIMEHR")                                             \
    X(latch_high_again, "Q6 TIMEHR read again")                                            \
    X(latch_raw_high, "Q6 TIMERAWH at the same time")                                      \
    X(latch_never, "Q6 after reset, counter 5:0, TIMEHR without TIMELR")                   \
    X(latch_second, "Q6 TIMELR, wrap, TIMELR, then TIMEHR")                                \
    X(latch_written, "Q6 latch 5, counter written to 9:0, TIMEHR")                         \
    X(latch_reset, "Q6 latch 5, reset by RESETS, TIMEHR")                                  \
    X(latch_paused, "Q6 PAUSE, counter 7:0, TIMELR, TIMEHR")                               \
    X(pause_reset, "Q7 PAUSE after reset")                                                 \
    X(pause_delta, "Q7 PAUSE = 1, TIMERAWL difference after a wait")                       \
    X(pause_low_equal, "Q7 PAUSE = 1, TIMELR equals TIMERAWL")                             \
    X(pause_intr, "Q7 alarm in 50 us, PAUSE for longer: INTR")                             \
    X(pause_armed, "Q7 alarm in 50 us, PAUSE for longer: ARMED")                           \
    X(pause_intf_ints, "Q7 PAUSE, INTF = 2: INTS")                                         \
    X(pause_intr_after, "Q7 after PAUSE = 0: INTR")                                        \
    X(pause_armed_after, "Q7 after PAUSE = 0: ARMED")                                      \
    X(pause_arm_intr, "Q7 alarm armed in PAUSE, INTR after PAUSE = 0")                     \
    X(pause_write_match, "Q7 PAUSE, counter written to the target: INTR")                  \
    X(pause_write_match_after, "Q7 the same after PAUSE = 0: INTR")                        \
    X(pause_all_ones, "Q7 PAUSE = 0xffffffff reads")                                       \
    X(dbgpause_reset, "Q7 DBGPAUSE after reset")                                           \
    X(dbgpause_zero, "Q7 DBGPAUSE = 0 reads")                                              \
    X(dbgpause_ones, "Q7 DBGPAUSE = 0xffffffff reads")                                     \
    X(locked_reset, "Q8 LOCKED after reset")                                               \
    X(locked_read, "Q8 LOCKED = 1 reads")                                                  \
    X(locked_time_high, "Q8 locked, counter 5:0, TIMEHW = 9: TIMERAWH")                    \
    X(locked_alarm, "Q8 locked, ALARM0 0x40000000 -> 0x50000000: ALARM0")                  \
    X(locked_alarm1_armed, "Q8 locked, ALARM1 written: ARMED (1 = alarm 0 only)")          \
    X(locked_armed, "Q8 locked, ARMED = 1: ARMED")                                         \
    X(locked_pause, "Q8 locked, PAUSE = 1: PAUSE")                                         \
    X(locked_dbgpause, "Q8 locked, DBGPAUSE = 0: DBGPAUSE")                                \
    X(locked_source, "Q8 locked, SOURCE = 1: SOURCE")                                      \
    X(locked_inte, "Q8 locked, INTE 1 -> 5: INTE")                                         \
    X(locked_intf, "Q8 locked, INTF 2 -> 8: INTF")                                         \
    X(locked_intr_before, "Q8 locked, alarm 2 fired before: INTR")                         \
    X(locked_intr, "Q8 locked, INTR = 4: INTR")                                            \
    X(locked_inte_set, "Q8 locked, SET alias of INTE = 4: INTE")                           \
    X(locked_pause_set, "Q8 locked, SET alias of PAUSE = 1: PAUSE")                        \
    X(locked_zero, "Q8 locked, LOCKED = 0: LOCKED")                                        \
    X(locked_clear, "Q8 locked, CLEAR alias of LOCKED = 1: LOCKED")                        \
    X(locked_latch, "Q8 locked, counter 5:x, TIMELR then TIMEHR")                          \
    X(locked_fires, "Q8 locked, alarm armed before: INTR later")                           \
    X(locked_after_reset, "Q8 LOCKED after a reset by RESETS")                             \
    X(locked_write_after_reset, "Q8 after that reset, PAUSE = 1: PAUSE")                   \
    X(source_reset, "Q9 SOURCE after reset")                                               \
    X(source_ones, "Q9 SOURCE = 0xffffffff reads")                                         \
    X(source_ratio, "Q9 TIMER0 CLK_SYS / TIMER1 tick, x100, clk_sys = clk_ref")            \
    X(source_ratio_div2, "Q9 the same with CLK_SYS_DIV = 2")                               \
    X(source_ratio_tick, "Q9 SOURCE = 0, TIMER0 / TIMER1, x100")                           \
    X(source_no_tick, "Q9 SOURCE = 1, TICKS Timer0 off: counter moves")                    \
    X(source_back_jump, "Q9 PAUSE, SOURCE 0 -> 1 -> 0: counter difference")                \
    X(source_alarm_fast, "Q9 alarm in 20000 ticks, SOURCE = 1: INTR after 3000 us")        \
    X(source_pause, "Q9 SOURCE = 1, PAUSE = 1: counter difference")

// Read by measure.sh with the debugger after the program has ended: TIMERAWL of TIMER0 twice,
// 100 ms apart, for each DBGPAUSE and state of core 0. Core 1 is never halted.
#define DEBUGGER_RESULTS(X)                                                                \
    X("Q7 core 0 halted, DBGPAUSE = 0x7 (reset value)")                                    \
    X("Q7 core 0 halted, DBGPAUSE = 0x6 (DBG1 and DBG0)")                                  \
    X("Q7 core 0 halted, DBGPAUSE = 0x5 (DBG1 and bit 0)")                                 \
    X("Q7 core 0 halted, DBGPAUSE = 0x2 (DBG0)")                                           \
    X("Q7 core 0 halted, DBGPAUSE = 0x4 (DBG1)")                                           \
    X("Q7 core 0 halted, DBGPAUSE = 0x1 (bit 0)")                                          \
    X("Q7 core 0 halted, DBGPAUSE = 0x0")                                                  \
    X("Q7 core 0 running, DBGPAUSE = 0x7")

// The same two words in boot RAM, 0x400e03f8, after a normal boot: get_sys_info reads them

struct id_results
{
    uint32_t cpuid;
#define X(name, text) uint32_t name;
    ID_RESULTS(X)
#undef X
    uint32_t sfdp[SFDP_WORDS]; // Q2, 0x5a from address 0
    uint32_t done;
};

void id_measure(volatile struct id_results *r);
