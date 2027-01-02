/**
 * sysblocks_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures SYSINFO, SYSCFG, TBMAN and BUSCTRL of RP2350. Only registers, no pins. AUXCTRL and DBGFORCE are never written.
// The code, the stack and the results are in SRAM0-3, so the counters of the other banks see only what is measured.

#include "sysblocks_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define REG8(address) (*(volatile uint8_t *)(address))
#define REG16(address) (*(volatile uint16_t *)(address))

#define XOR 0x1000
#define SET 0x2000
#define CLEAR 0x3000

#define SYSINFO 0x40000000
#define SYSCFG 0x40008000
#define PSM 0x40018000
#define RESETS 0x40020000
#define BUSCTRL 0x40068000
#define TBMAN 0x40160000
#define DMA 0x50000000
#define SIO 0xd0000000

#define BIT_BUSCTRL 1
#define BIT_DMA 2
#define BIT_SYSCFG 20
#define BIT_SYSINFO 21
#define BIT_TBMAN 22

#define PSM_PROC1 (1u << 24)

#define SRAM47 0x20040000
#define SRAM8 0x20080000
#define SRAM9 0x20081000
#define XIP 0x14000000

#define PRIORITY REG(BUSCTRL)
#define ACK REG(BUSCTRL + 4)
#define ENABLE REG(BUSCTRL + 8)
#define COUNTER(n) REG(BUSCTRL + 0xc + 8 * (n))
#define SELECT(n) REG(BUSCTRL + 0x10 + 8 * (n))
#define SRAM9_ACCESS 0x13
#define SRAM8_ACCESS 0x17

#define DMA_BYTE 0
#define DMA_WORD (2u << 2)
#define DMA_START (0x3fu << 17 | 1u)
#define DMA_BUSY (1u << 26)

static volatile struct sysblocks_results *results;
static volatile uint32_t fault;

// A fault of a probe continues after its instruction, any other one is only counted
__attribute__((used)) static void fault_handler(uint32_t *frame)
{
    extern const uint16_t probe_load[];
    uint32_t cfsr = REG(0xe000ed28);
    REG(0xe000ed28) = cfsr;
    fault = cfsr | 1u << 31;
    if (frame[6] != (uint32_t)probe_load)
    {
        results->faults[0] = cfsr;
    }
    frame[6] += 2;
}

__attribute__((naked, used)) static void fault_entry(void)
{
    __asm volatile("mrs r0, msp\n"
                   "ldr r1, =fault_handler\n"
                   "bx r1\n"
                   ".ltorg\n");
}

__attribute__((aligned(512))) static uint32_t vectors[80];

__attribute__((noinline)) static uint32_t load(uint32_t address)
{
    register uint32_t r0 __asm("r0") = address;
    fault = 0;
    __asm volatile("dsb\n"
                   ".global probe_load\n"
                   ".balign 4\n"
                   "probe_load: ldr r0, [r0]\n"
                   "dsb\n" : "+r"(r0) :: "memory");
    return r0;
}

static void delay(uint32_t loops)
{
    __asm volatile("1: sub %0, #1\n"
                   "bne 1b\n" : "+l"(loops) :: "cc");
}

static void hold(uint32_t bit)
{
    REG(RESETS + SET) = 1u << bit;
    delay(100);
}

static void release(uint32_t bit)
{
    REG(RESETS + CLEAR) = 1u << bit;
    for (uint32_t i = 0; i < 10000 && !(REG(RESETS + 8) & (1u << bit)); ++i)
    {
    }
    delay(100);
}

static void prepare(void)
{
    for (uint32_t i = 1; i < 80; ++i)
    {
        vectors[i] = (uint32_t)fault_entry | 1;
    }
    REG(0xe000ed08) = (uint32_t)vectors;
    __asm volatile("dsb");
    release(BIT_BUSCTRL);
    release(BIT_DMA);
    release(BIT_SYSCFG);
    release(BIT_SYSINFO);
    release(BIT_TBMAN);
}

// ---- Workloads of Q6 ----

#define REPEAT(name, count, instruction)                                                     \
    __attribute__((noinline)) static void name(uint32_t address)                             \
    {                                                                                        \
        uint32_t value = 0;                                                                  \
        __asm volatile(".rept " #count "\n" instruction "\n.endr\n"                          \
                       "dsb\n" : "+l"(value), "+l"(address) :: "memory", "r4", "r5", "r6", "r7"); \
    }

REPEAT(load_words, 64, "ldr %0, [%1]")
REPEAT(store_words, 64, "str %0, [%1]")
REPEAT(load_bytes, 64, "ldrb %0, [%1]")
REPEAT(load_next, 64, "ldr %0, [%1]\nadd %1, #4")
REPEAT(nops, 1024, "nop")

__attribute__((noinline)) static void load_multiple(uint32_t address)
{
    // ldm of a Cortex-M0+ has only the low registers, so 4 words at a time
    __asm volatile(".rept 8\n"
                   "ldm %0!, {r4-r7}\n"
                   "ldm %0!, {r4-r7}\n"
                   ".endr\n"
                   "dsb\n" : "+l"(address) :: "memory", "r4", "r5", "r6", "r7");
}

static void dma(uint32_t from, uint32_t to, uint32_t count, uint32_t control)
{
    REG(DMA + 0x0) = from;
    REG(DMA + 0x4) = to;
    REG(DMA + 0x8) = count;
    REG(DMA + 0xc) = control | DMA_START;
}

static void workload(uint32_t index)
{
    switch (index)
    {
    case 1: load_words(SRAM9); break;
    case 2: store_words(SRAM9); break;
    case 3: load_bytes(SRAM9 + 1); break;
    case 4: load_multiple(SRAM9); break;
    case 5: load_next(SRAM47); break;
    case 6: load_words(SYSINFO); break;
    case 7: store_words(SYSINFO); break;
    case 8: load_words(DMA + 0x400); break;
    case 9: load_words(SIO); break;
    case 10: load_words(0); break;
    case 11: load_next(XIP); break;
    case 12: nops(0); break;
    case 13: dma(SRAM9, SRAM8, 64, DMA_WORD); break;
    case 14: dma(SRAM9, SRAM8, 64, DMA_BYTE); break;
    case 15: dma(SRAM9, SYSINFO, 64, DMA_WORD); break;
    case 16: dma(SYSINFO, SRAM9, 64, DMA_WORD); break;
    case 17: dma(SYSINFO, SYSINFO, 64, DMA_WORD); break;
    case 18: dma(SRAM9, SRAM9, 64, DMA_WORD); break;
    default: break;
    }
    if (index >= 13)
    {
        delay(1000); // Without reads of the DMA, they would be counted
    }
}

static void clear_counters(void)
{
    for (uint32_t i = 0; i < 4; ++i)
    {
        COUNTER(i) = 0;
    }
}

static void count_sram9(void)
{
    ENABLE = 1;
    load_words(SRAM9);
    ENABLE = 0;
}

static void measure_counters(volatile struct sysblocks_results *r)
{
    r->q6_registers[0] = ENABLE;
    r->q6_registers[1] = COUNTER(0);
    for (uint32_t i = 0; i < 4; ++i)
    {
        r->q6_registers[2 + i] = SELECT(i);
    }
    SELECT(0) = 0xffffffff;
    r->q6_mask[0] = SELECT(0);
    ENABLE = 0xffffffff;
    r->q6_mask[1] = ENABLE;
    ENABLE = 0;
    SELECT(0) = SRAM9_ACCESS;
    clear_counters();
    load_words(SRAM9);
    r->q6_disabled[0] = COUNTER(0);

    count_sram9();
    r->q6_kept[0] = COUNTER(0);
    SELECT(0) = SRAM8_ACCESS;
    r->q6_kept[1] = COUNTER(0);
    SELECT(0) = SRAM9_ACCESS;
    count_sram9();
    r->q6_kept[2] = COUNTER(0);
    COUNTER(0) = 0x1234;
    r->q6_kept[3] = COUNTER(0);
    count_sram9();
    REG8(BUSCTRL + 0xd) = 0;
    r->q6_kept[4] = COUNTER(0);

    for (uint32_t w = 0; w < SYSBLOCKS_WORKLOAD_COUNT; ++w)
    {
        for (uint32_t port = 0; port < SYSBLOCKS_PORTS; ++port)
        {
            for (uint32_t i = 0; i < 4; ++i)
            {
                SELECT(i) = 4 * port + i;
            }
            clear_counters();
            __asm volatile("dsb");
            ENABLE = 1;
            workload(w);
            ENABLE = 0;
            __asm volatile("dsb");
            for (uint32_t i = 0; i < 4; ++i)
            {
                r->q6[SYSBLOCKS_EVENTS * w + 4 * port + i] = COUNTER(i);
            }
        }
    }
}

static void measure_ack(volatile uint32_t *out, uint32_t value)
{
    uint32_t a, b, c, d;
    __asm volatile("str %5, [%4]\n"
                   "ldr %0, [%4, #4]\n"
                   "ldr %1, [%4, #4]\n"
                   "ldr %2, [%4, #4]\n"
                   "ldr %3, [%4, #4]\n" : "=&l"(a), "=&l"(b), "=&l"(c), "=&l"(d) : "l"(BUSCTRL), "l"(value) : "memory");
    out[0] = a;
    out[1] = b;
    out[2] = c;
    out[3] = d;
}

static void measure_registers(volatile struct sysblocks_results *r)
{
    for (uint32_t i = 0; i < 6; ++i)
    {
        r->q7_syscfg[i] = REG(SYSCFG + 4 * i);
        r->q1_sysinfo[i] = REG(SYSINFO + 4 * i);
    }
    r->q1_bootrom[0] = load(0x10);
    r->q1_bootrom[1] = load(0x14);
    REG(SYSINFO) = 0xffffffff;
    REG(SYSINFO + 4) = 0xffffffff;
    r->q1_written[0] = REG(SYSINFO);
    r->q1_written[1] = REG(SYSINFO + 4);
    r->q2_platform[0] = REG(TBMAN);
    REG(TBMAN) = 0xffffffff;
    r->q2_platform[1] = REG(TBMAN);

    r->q3_config[0] = REG(SYSCFG);
    REG(PSM + 4 + SET) = PSM_PROC1;
    delay(1000);
    r->q3_config[1] = REG(SYSCFG);
    REG(PSM + 4 + CLEAR) = PSM_PROC1;
    delay(10000);
    r->q3_config[2] = REG(SYSCFG);
    REG(SYSCFG) = 0xffffffff;
    r->q3_config[3] = REG(SYSCFG);

    r->q5_ack[0] = ACK;
    measure_ack(&r->q5_ack[1], 0x1111);
    measure_ack(&r->q5_ack[5], 0x1111);
    delay(1000);
    r->q5_ack[9] = ACK;
    PRIORITY = 0;
    delay(1000);
    r->q5_ack[10] = ACK;
    PRIORITY = 0xffffffff;
    r->q5_mask[0] = PRIORITY;
    PRIORITY = 0;
    REG8(BUSCTRL + 1) = 0x11;
    r->q5_mask[1] = PRIORITY;
    REG(BUSCTRL + XOR) = 0x101;
    r->q5_mask[2] = PRIORITY;
    REG(BUSCTRL + CLEAR) = 0x1000;
    r->q5_mask[3] = PRIORITY;
    PRIORITY = 0;

    REG(SYSCFG + 4) = 0xffffffff;
    r->q7_bypass[0] = REG(SYSCFG + 4);
    REG(SYSCFG + 8) = 0xffffffff;
    r->q7_bypass[1] = REG(SYSCFG + 8);
    REG(SYSCFG + 8) = 0;
    REG(SYSCFG + 4) = 0;
    REG8(SYSCFG + 5) = 0x5a;
    r->q7_bypass[2] = REG(SYSCFG + 4);
    REG16(SYSCFG + 6) = 0xa55a;
    r->q7_bypass[3] = REG(SYSCFG + 4);
    REG(SYSCFG + 4) = 0;
    REG(SYSCFG + 4 + SET) = 1;
    r->q7_bypass[4] = REG(SYSCFG + 4);
    REG(SYSCFG + 4 + CLEAR) = 1;
    r->q7_bypass[5] = REG(SYSCFG + 4);
    REG(SYSCFG + 4 + XOR) = 3;
    r->q7_bypass[6] = REG(SYSCFG + 4);
    REG(SYSCFG + 4) = 0;
}

static uint32_t count_kept(void)
{
    uint32_t kept = 0;
    for (uint32_t i = 0; i < 256; ++i)
    {
        kept += REG(SRAM9 + 4 * i) == 0xa5000000 + i * 0x101;
    }
    return kept;
}

// Core 1 may have its stack in SRAM9, it is held in reset
static void measure_power_down(volatile struct sysblocks_results *r)
{
    REG(PSM + 4 + SET) = PSM_PROC1;
    delay(1000);
    for (uint32_t i = 0; i < 256; ++i)
    {
        REG(SRAM9 + 4 * i) = 0xa5000000 + i * 0x101;
    }
    r->q4_register[0] = REG(SYSCFG + 0x10);
    REG(SYSCFG + 0x10) = 1u << 9;
    r->q4_register[1] = REG(SYSCFG + 0x10);
    delay(1000);
    REG(SYSCFG + 0x10) = 0;
    r->q4_register[2] = REG(SYSCFG + 0x10);
    delay(1000);
    r->q4_kept[0] = count_kept();

    r->q4_data[0] = REG(SRAM9 + 0x40);
    REG(SYSCFG + 0x10) = 1u << 9;
    delay(1000);
    r->q4_data[1] = load(SRAM9 + 0x40);
    r->q4_data[2] = fault;
    REG(SYSCFG + 0x10) = 0;
    delay(1000);
    r->q4_data[3] = REG(SRAM9 + 0x40);
    r->q4_kept[1] = count_kept();
}

static void measure_saturation(volatile struct sysblocks_results *r)
{
    SELECT(0) = SRAM9_ACCESS;
    clear_counters();
    ENABLE = 1;
    dma(SRAM9, SRAM8, (1u << 24) + (1u << 20), DMA_WORD);
    while (REG(DMA + 0xc) & DMA_BUSY)
    {
    }
    r->q6_saturated[0] = COUNTER(0);
    r->q6_saturated[1] = REG(DMA + 0xc) & DMA_BUSY;
    load_words(SRAM9);
    r->q6_saturated[2] = COUNTER(0);
    ENABLE = 0;
}

static void measure_reset(volatile struct sysblocks_results *r, uint32_t case_id)
{
    switch (case_id)
    {
    case 3:
        PRIORITY = 0x1111;
        SELECT(0) = SRAM9_ACCESS;
        clear_counters();
        count_sram9();
        ENABLE = 1;
        r->q8_busctrl[0] = PRIORITY;
        r->q8_busctrl[1] = ACK;
        r->q8_busctrl[2] = ENABLE;
        r->q8_busctrl[3] = SELECT(0);
        r->q8_busctrl[4] = COUNTER(0);
        hold(BIT_BUSCTRL);
        r->q8_busctrl[5] = load(BUSCTRL);
        r->q8_busctrl[6] = load(BUSCTRL + 0x10);
        release(BIT_BUSCTRL);
        r->q8_busctrl[7] = PRIORITY;
        r->q8_busctrl[8] = SELECT(0);
        r->q8_busctrl_more[0] = ENABLE;
        r->q8_busctrl_more[1] = COUNTER(0);
        r->q8_busctrl_more[2] = ACK;
        hold(BIT_BUSCTRL);
        PRIORITY = 0x1111;
        ENABLE = 1;
        SELECT(0) = SRAM9_ACCESS;
        load_words(SRAM9);
        release(BIT_BUSCTRL);
        r->q8_written[0] = PRIORITY;
        r->q8_written[1] = ENABLE;
        r->q8_written[2] = SELECT(0);
        r->q8_written[3] = COUNTER(0);
        hold(BIT_SYSCFG);
        REG(SYSCFG + 4) = 0x5a5a;
        release(BIT_SYSCFG);
        r->q8_written[4] = REG(SYSCFG + 4);
        break;
    case 4:
        REG(SYSCFG + 4) = 0x5a5a;
        r->q8_syscfg[0] = REG(SYSCFG + 4);
        r->q8_syscfg[1] = REG(SYSCFG + 0xc);
        hold(BIT_SYSCFG);
        r->q8_syscfg[2] = load(SYSCFG + 4);
        r->q8_syscfg[3] = load(SYSCFG + 0xc);
        release(BIT_SYSCFG);
        r->q8_syscfg[4] = REG(SYSCFG + 4);
        r->q8_syscfg[5] = REG(SYSCFG + 0xc);
        break;
    case 5:
        hold(BIT_SYSINFO);
        r->q8_sysinfo[0] = load(SYSINFO);
        r->q8_sysinfo[1] = load(SYSINFO + 0x14);
        release(BIT_SYSINFO);
        r->q8_sysinfo[2] = REG(SYSINFO);
        r->q8_sysinfo[3] = REG(SYSINFO + 0x14);
        break;
    case 6:
        hold(BIT_TBMAN);
        r->q8_tbman[0] = load(TBMAN);
        release(BIT_TBMAN);
        r->q8_tbman[1] = REG(TBMAN);
        break;
    default:
        break;
    }
}

void sysblocks_measure(volatile struct sysblocks_results *r, uint32_t case_id)
{
    results = r;
    r->cpuid = REG(0xe000ed00);
    r->case_id[0] = case_id;
    r->faults[0] = 0;
    uint32_t vtor = REG(0xe000ed08);
    prepare();
    switch (case_id)
    {
    case 0:
        measure_registers(r);
        REG(PSM + 4 + SET) = PSM_PROC1; // Core 1 must not access anything
        delay(1000);
        measure_counters(r);
        REG(PSM + 4 + CLEAR) = PSM_PROC1;
        break;
    case 1:
        measure_power_down(r);
        break;
    case 2:
        measure_saturation(r);
        break;
    default:
        measure_reset(r, case_id);
        break;
    }
    REG(0xe000ed08) = vtor;
    __asm volatile("dsb");
    r->done = SYSBLOCKS_QUESTIONS_DONE;
}
