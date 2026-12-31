/**
 * pwm_questions.c
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures PWM behaviour that the datasheets do not settle:
//   - whether TOP and CC written while a slice is disabled wait for a wrap,
//   - how INTR, INTE and INTF make INTS and the interrupt,
//   - PH_ADV of a disabled slice, aliases of INTR, narrow writes,
//   - the clock divider with the edges of the input B.
// Uses only registers of slice 0, GPIO16 and GPIO17, whose outputs are kept off, so the same file runs on RP2040 and RP2350,
// with and without the SDK.

#include "pwm_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define REG16(address) (*(volatile uint16_t *)(address))
#define REG8(address) (*(volatile uint8_t *)(address))

#define CPUID REG(0xe000ed00)
#define NVIC_ISPR REG(0xe000e200)
#define NVIC_ICPR REG(0xe000e280)

#define CSR REG(pwm + 0x00)
#define DIV REG(pwm + 0x04)
#define CTR REG(pwm + 0x08)
#define CC REG(pwm + 0x0c)
#define TOP REG(pwm + 0x10)
// Slice 1 counts cycles for the measurements of time
#define TIME REG(pwm + 0x14 + 0x08)
#define ENABLES REG(global)
#define INTR REG(global + 0x04)
#define INTE REG(global + 0x08)
#define INTF REG(global + 0x0c)
#define INTS REG(global + 0x10)

#define EN 1u
#define PH_CORRECT 2u
#define A_INV 4u
#define B_RISE 0x20u
#define B_FALL 0x30u
#define PH_RET 0x40u
#define PH_ADV 0x80u
#define SLOWEST (255u << 4)

#define SET 0x2000
#define XOR 0x1000
#define CLEAR 0x3000

static uint32_t is_rp2040, pwm, global, resets, pwm_reset, gpio;

static void wait(uint32_t loops)
{
    while (loops--)
    {
        __asm volatile("nop");
    }
}

// GPIO16 is PWM0 A
#define PIN 16

static uint32_t output(void)
{
    wait(20);
    return (REG(gpio + 8 * PIN) >> 9) & 1; // OUTTOPAD
}

// GPIO17 is PWM0 B. INOVER sets its input, the pad is not used
#define PIN_B 17

static void input(uint32_t level)
{
    REG(gpio + 8 * PIN_B + 4) = 4 | (2u << (is_rp2040 ? 12 : 14)) | ((2u | level) << 16);
    wait(20);
}

static void reset(void)
{
    REG(resets + SET) = pwm_reset;
    wait(20);
    REG(resets + CLEAR) = pwm_reset;
    while (!(REG(resets + 8) & pwm_reset))
    {
    }
}

// Bit n is set when edge n of 32 moves the counter
static uint32_t counted_edges(uint32_t mode, uint32_t divider)
{
    uint32_t edges = 0;
    reset();
    DIV = divider;
    CSR = mode | EN;
    for (uint32_t i = 0; i < 32; ++i)
    {
        uint32_t before = CTR;
        input(1);
        input(0);
        edges |= (CTR - before) << i;
    }
    return edges;
}

// Stopped a few counts after 0, with the output high
static void stop_in_period(void)
{
    reset();
    DIV = SLOWEST;
    CC = 0x100;
    CSR = EN;
    wait(200);
    CSR = 0;
}

// Running with CC = 0 and TOP = 0xffff, INTR cleared
static void run_to_zero(void)
{
    reset();
    DIV = SLOWEST;
    CTR = 0xfffe;
    CSR = EN;
    while (CTR != 0)
    {
    }
    INTR = 1;
}

static void latch_wrap(void)
{
    reset();
    TOP = 0;
    CTR = 0xffff; // wraps also when TOP does not take effect at once
    CSR = EN;
    wait(100);
    CSR = 0;
}

static uint32_t interrupt(uint32_t latch, uint32_t enable, uint32_t force)
{
    const uint32_t irq = is_rp2040 ? 1u << 4 : 1u << 8;
    latch_wrap();
    if (!latch)
    {
        INTR = 1;
    }
    NVIC_ICPR = irq;
    INTE = enable;
    INTF = force;
    wait(20);
    return (INTS & 0xf) | (NVIC_ISPR & irq ? 0x10 : 0) | (INTR & 0xf) << 8;
}

void pwm_measure(volatile struct pwm_results *r)
{
    uint32_t others;

    r->done = 0;
    r->cpuid = CPUID;
    // Cores of RP2040 are Cortex-M0+, those of RP2350 are Cortex-M33
    is_rp2040 = ((CPUID >> 4) & 0xfff) == 0xc60;
    pwm = is_rp2040 ? 0x40050000 : 0x400a8000;
    global = pwm + (is_rp2040 ? 0xa0 : 0xf0);
    resets = is_rp2040 ? 0x4000c000 : 0x40020000;
    gpio = is_rp2040 ? 0x40014000 : 0x40028000;
    pwm_reset = is_rp2040 ? 1u << 14 : 1u << 16;
    others = is_rp2040 ? 1u << 5 | 1u << 8 : 1u << 6 | 1u << 9; // IO_BANK0, PADS_BANK0
    REG(resets + CLEAR) = others;
    while ((REG(resets + 8) & others) != others)
    {
    }
    // PWM with OEOVER = disable
    REG(gpio + 8 * PIN + 4) = (is_rp2040 ? 2u << 12 : 2u << 14) | 4;

    // TOP written before the first start
    reset();
    TOP = 3;
    CSR = EN;
    wait(200);
    r->top_first_ctr = CTR;
    r->top_first_intr = INTR;

    // CC written before the first start
    reset();
    r->cc_reset_out = output();
    DIV = SLOWEST;
    CC = 0x100;
    r->cc_disabled_out = output();
    CSR = EN;
    r->cc_enabled_out = output();
    r->cc_enabled_ctr = CTR;

    reset();
    CSR = A_INV;
    r->inv_disabled_out = output();

    // CC written in a stopped period
    stop_in_period();
    r->halt_running_out = output();
    r->halt_disabled_ctr = CTR;
    CC = 0;
    r->halt_disabled_out = output();
    CSR = EN;
    wait(100);
    r->halt_enabled_out = output();
    r->halt_enabled_ctr = CTR;
    wait(1000);
    r->halt_later_out = output();
    r->halt_later_ctr = CTR;

    stop_in_period();
    CTR = 0;
    CC = 0;
    CSR = EN;
    wait(100);
    r->zero_before_out = output();
    r->zero_before_ctr = CTR;

    stop_in_period();
    CC = 0;
    CTR = 0;
    CSR = EN;
    wait(100);
    r->zero_after_out = output();
    r->zero_after_ctr = CTR;

    // The first start with a counter that is not 0
    reset();
    DIV = SLOWEST;
    CTR = 5;
    CC = 0x100;
    CSR = EN;
    wait(100);
    r->start_at_5_out = output();
    r->start_at_5_ctr = CTR;

    reset();
    DIV = SLOWEST;
    CC = 0x100;
    CTR = 5;
    CSR = EN;
    wait(100);
    r->start_cc_first_out = output();
    r->start_cc_first_ctr = CTR;

    // Written while a running slice stays at 0 for 255 cycles
    run_to_zero();
    CC = 0x100;
    wait(80);
    r->cc_at_zero_out = output();
    r->cc_at_zero_ctr = CTR;

    run_to_zero();
    TOP = 3;
    wait(1000);
    r->top_at_zero_ctr = CTR;
    r->top_at_zero_intr = INTR;

    // CC written in a running period
    reset();
    DIV = SLOWEST;
    CSR = EN;
    CC = 0x100;
    wait(200);
    r->live_cc_out = output();
    r->live_cc_ctr = CTR;

    // TOP written in a stopped period
    reset();
    CSR = EN;
    wait(100);
    CSR = 0;
    r->retop_stopped_ctr = CTR;
    r->retop_top = CTR + 100;
    TOP = r->retop_top;
    CSR = EN;
    wait(1000);
    r->retop_ctr = CTR;
    r->retop_intr = INTR;

    // TOP written in a running period
    reset();
    CSR = EN;
    TOP = 2000;
    wait(3000);
    r->live_top_ctr = CTR;
    r->live_top_intr = INTR;

    reset();
    CTR = 100;
    TOP = 3;
    CSR = EN;
    wait(200);
    r->above_top_ctr = CTR;
    r->above_top_intr = INTR;

    reset();
    CSR = PH_ADV;
    wait(20);
    r->adv_ctr_1 = CTR;
    r->adv_csr_1 = CSR;
    CSR = PH_ADV;
    wait(20);
    r->adv_ctr_2 = CTR;

    r->irq_000 = interrupt(0, 0, 0);
    r->irq_001 = interrupt(0, 0, 1);
    r->irq_010 = interrupt(0, 1, 0);
    r->irq_011 = interrupt(0, 1, 1);
    r->irq_100 = interrupt(1, 0, 0);
    r->irq_101 = interrupt(1, 0, 1);
    r->irq_110 = interrupt(1, 1, 0);
    r->irq_111 = interrupt(1, 1, 1);

    latch_wrap();
    REG(global + 4 + SET) = 1;
    r->intr_set = INTR;
    latch_wrap();
    REG(global + 4 + XOR) = 1;
    r->intr_xor = INTR;
    latch_wrap();
    REG(global + 4 + CLEAR) = 1;
    r->intr_clear = INTR;

    reset();
    REG16(pwm + 0x0c) = 0x1234;
    r->narrow_word = CC;
    REG16(pwm + 0x0e) = 0x5678;
    r->narrow_high = CC;
    REG8(pwm + 0x0c) = 0xab;
    r->narrow_byte = CC;
    if (!is_rp2040)
    {
        REG16(pwm + 0x4000 + 0x0c) = 0x1234;
    }
    r->narrow_4000 = CC;

    // The clock divider
    reset();
    DIV = SLOWEST;
    ENABLES = 3;
    while (CTR == 0)
    {
    }
    r->first_count_time = TIME;
    while (CTR == 1)
    {
    }
    r->second_count_time = TIME;
    while (CTR == 2)
    {
    }
    wait(10);
    ENABLES = 0;
    TIME = 0;
    ENABLES = 3;
    while (CTR == 3)
    {
    }
    r->restart_time = TIME;

    reset();
    DIV = SLOWEST;
    TOP = 3;
    CSR = PH_CORRECT;
    ENABLES = 3;
    while (!(INTR & 1))
    {
    }
    r->correct_intr_1 = TIME;
    INTR = 1;
    while (!(INTR & 1))
    {
    }
    r->correct_intr_2 = TIME;
    while (CTR == 0)
    {
    }
    r->correct_leaves_0 = TIME;

    reset();
    TOP = 0;
    CSR = PH_CORRECT | EN;
    wait(200);
    r->correct_top_0_ctr = CTR;
    r->correct_top_0_intr = INTR;

    // Output of a slice that is not running
    reset();
    CC = 0x100;
    CSR = PH_ADV;
    r->adv_reset_out = output();

    reset();
    CC = 2;
    DIV = SLOWEST;
    CSR = EN;
    while (CTR != 1)
    {
    }
    CSR = 0;
    r->stopped_out = output();
    CSR = A_INV;
    r->stopped_inv_out = output();
    CSR = 0;
    CTR = 10;
    r->stopped_ctr_out = output();
    CTR = 1;
    CSR = PH_ADV;
    r->stopped_adv_out = output();
    r->stopped_adv_ctr = CTR;

    reset();
    CSR = PH_RET;
    wait(20);
    r->ret_csr = CSR;

    // The divider and the edges of the input B
    input(1);
    reset();
    DIV = 0x28;
    CSR = B_RISE | EN;
    wait(20);
    r->rise_started_high = CTR;
    input(0);
    r->edges_2_0 = counted_edges(B_RISE, 0x20);
    r->edges_1_1 = counted_edges(B_RISE, 0x11);
    r->edges_1_8 = counted_edges(B_RISE, 0x18);
    r->edges_1_15 = counted_edges(B_RISE, 0x1f);
    r->edges_2_8 = counted_edges(B_RISE, 0x28);
    r->edges_3_4 = counted_edges(B_RISE, 0x34);
    r->edges_3_13 = counted_edges(B_RISE, 0x3d);
    r->edges_fall_2_8 = counted_edges(B_FALL, 0x28);
    REG(gpio + 8 * PIN_B + 4) = 0x1f;

    reset();
    REG(gpio + 8 * PIN + 4) = 0x1f;
    r->done = PWM_QUESTIONS_DONE;
}
