/**
 * sysblocks_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define SYSBLOCKS_QUESTIONS_DONE 0x600dd00du
// A word that the case did not write
#define SYSBLOCKS_NOT_RUN 0xdeadbeefu

// Ports of the crossbar, in the order of PERFSEL
#define SYSBLOCKS_PORTS 17
#define SYSBLOCKS_EVENTS (4 * SYSBLOCKS_PORTS)

// Accesses that are counted in Q6, 64 of each
#define SYSBLOCKS_WORKLOADS(X)                     \
    X("nothing")                                   \
    X("core: 64 ldr SRAM9")                        \
    X("core: 64 str SRAM9")                        \
    X("core: 64 ldrb SRAM9")                       \
    X("core: 8 ldm of 8 words SRAM9")              \
    X("core: 64 ldr 0x20040000 + 4 * n")           \
    X("core: 64 ldr SYSINFO")                      \
    X("core: 64 str SYSINFO")                      \
    X("core: 64 ldr DMA INTR")                     \
    X("core: 64 ldr SIO CPUID")                    \
    X("core: 64 ldr ROM")                          \
    X("core: 64 ldr XIP 0x14000000 + 4 * n")       \
    X("core: 1024 nop in SRAM0-3")                 \
    X("DMA: 64 words SRAM9 to SRAM8")              \
    X("DMA: 64 bytes SRAM9 to SRAM8")              \
    X("DMA: 64 words SRAM9 to SYSINFO")            \
    X("DMA: 64 words SYSINFO to SRAM9")            \
    X("DMA: 64 words SYSINFO to SYSINFO")          \
    X("DMA: 64 words SRAM9 to SRAM9")
#define SYSBLOCKS_WORKLOAD_COUNT 19

// field, number of words, text. The order is the one of the words in struct sysblocks_results.
#define SYSBLOCKS_RESULTS(X)                                                                                \
    X(case_id, 1, "case")                                                                                   \
    X(faults, 1, "faults outside of a probe, CFSR of the last one")                                         \
    X(q1_sysinfo, 6, "Q1 SYSINFO 0x00-0x14: CHIP_ID, PACKAGE_SEL, PLATFORM, -, -, GITREF")                  \
    X(q1_written, 2, "Q1 CHIP_ID and PACKAGE_SEL after a write of all ones")                                \
    X(q2_platform, 2, "Q2 TBMAN PLATFORM, after a write of all ones")                                       \
    X(q3_config, 4, "Q3 PROC_CONFIG: core 1 after boot, held by FRCE_OFF, released, all ones written")       \
    X(q1_bootrom, 2, "Q1 bootrom: word at 0x10 (version in the highest byte), git revision at 0x14")        \
    X(q4_register, 3, "Q4 MEMPOWERDOWN: at the start, SRAM9 off, SRAM9 on")                                 \
    X(q4_data, 4, "Q4 SRAM9: written, read when off, CFSR, read when on again")                             \
    X(q4_kept, 2, "Q4 of 256 words that were not accessed when off: kept, after one that was: kept")        \
    X(q5_ack, 11, "Q5 ACK at the start / 4 reads after 0x1111 / 4 reads after the same again / later / after 0") \
    X(q5_mask, 4, "Q5 BUS_PRIORITY after all ones, byte 1 = 0x11, XOR 0x101, CLEAR 0x1000")                  \
    X(q6_registers, 6, "Q6 PERFCTR_EN, PERFCTR0, PERFSEL0-3 at the start")                                  \
    X(q6_mask, 2, "Q6 PERFSEL0 and PERFCTR_EN after all ones")                                              \
    X(q6_disabled, 1, "Q6 SRAM9 accesses when disabled")                                                    \
    X(q6_kept, 5, "Q6 after 64: disabled, PERFSEL changed, enabled and 64 more, clear by 0x1234, by a byte") \
    X(q6_saturated, 3, "Q6 2^24 + 2^20 transfers: PERFCTR, DMA busy, 64 more")                              \
    X(q7_syscfg, 6, "Q7 SYSCFG 0x00-0x14 at the start: PROC_CONFIG, BYPASS, BYPASS_HI, DBGFORCE, MEMPOWERDOWN, AUXCTRL") \
    X(q7_bypass, 7, "Q7 BYPASS: all ones, HI all ones, byte 1 = 0x5a, half 1 = 0xa55a, SET 1, CLEAR 1, XOR 3") \
    X(q8_busctrl, 9, "Q8 BUSCTRL reset: PRIORITY, ACK, EN, SEL0, CTR0 before / in reset PRIORITY, SEL0 / after PRIORITY, SEL0") \
    X(q8_busctrl_more, 3, "Q8 BUSCTRL after the reset: EN, CTR0, ACK")                                      \
    X(q8_written, 5, "Q8 written in reset, read after: PRIORITY, EN, SEL0, CTR0, SYSCFG BYPASS")            \
    X(q8_syscfg, 6, "Q8 SYSCFG reset: BYPASS, DBGFORCE before / in reset / after")                          \
    X(q8_sysinfo, 4, "Q8 SYSINFO reset: CHIP_ID, GITREF in reset / after")                                  \
    X(q8_tbman, 2, "Q8 TBMAN reset: PLATFORM in reset / after")                                             \
    X(q6, SYSBLOCKS_WORKLOAD_COUNT * SYSBLOCKS_EVENTS, "Q6")

struct sysblocks_results
{
    uint32_t cpuid;
#define X(name, count, text) uint32_t name[count];
    SYSBLOCKS_RESULTS(X)
#undef X
    uint32_t done;
};

void sysblocks_measure(volatile struct sysblocks_results *r, uint32_t case_id);
