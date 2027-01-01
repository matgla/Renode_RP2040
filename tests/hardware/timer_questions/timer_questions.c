/**
 * timer_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures timer behaviour that the datasheets do not settle: ARMED and its
// aliases, raw and forced interrupts, aliases of the interrupt registers, and
// alarm matching around the low-32-bit wrap. Uses registers only: no flash
// writes and no pin driving. The program is intended for RP2350 timer0.

#include "timer_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define CPUID REG(0xe000ed00)
#define NVIC_ICER REG(0xe000e180)
#define NVIC_ISPR REG(0xe000e200)
#define NVIC_ICPR REG(0xe000e280)

#define RESETS 0x40020000u
#define RESET_TIMER0 (1u << 23)
#define RESET_DONE REG(RESETS + 0x08)

#define TIMER 0x400b0000u
#define TIMEHW REG(TIMER + 0x00)
#define TIMELW REG(TIMER + 0x04)
#define TIMEHR REG(TIMER + 0x08)
#define TIMELR REG(TIMER + 0x0c)
#define ALARM(n) REG(TIMER + 0x10 + 4 * (n))
#define ARMED REG(TIMER + 0x20)
#define TIMERAWH REG(TIMER + 0x24)
#define TIMERAWL REG(TIMER + 0x28)
#define PAUSE REG(TIMER + 0x30)
#define SOURCE REG(TIMER + 0x38)
#define INTR REG(TIMER + 0x3c)
#define INTE REG(TIMER + 0x40)
#define INTF REG(TIMER + 0x44)
#define INTS REG(TIMER + 0x48)

#define TICKS_CTRL REG(0x40108018)
#define TICKS_CYCLES REG(0x4010801c)

#define XOR 0x1000
#define SET 0x2000
#define CLEAR 0x3000

static void wait_nop(uint32_t loops)
{
    while (loops--)
    {
        __asm volatile("nop");
    }
}

static void reset_timer(void)
{
    REG(RESETS + SET) = RESET_TIMER0;
    wait_nop(20);
    REG(RESETS + CLEAR) = RESET_TIMER0;
    while (!(RESET_DONE & RESET_TIMER0))
    {
    }
}

// Wait with a bound, so a stopped tick or a wrong target cannot hang the run.
// The longest wait that ends is about 20 ms (Q5 at half tick speed); 200000
// loops are a few hundred ms at the clk_sys of a rescue reset, so several
// timeouts still fit into the sleep of measure.sh.
static int wait_intr(uint32_t mask)
{
    for (uint32_t i = 0; i < 200000; ++i)
    {
        if ((INTR & mask) == mask)
        {
            return 1;
        }
        __asm volatile("nop");
    }
    return (INTR & mask) == mask;
}

static void arm_all_far(void)
{
    uint32_t target = TIMERAWL + 0x100000;
    for (uint32_t i = 0; i < 4; ++i)
    {
        ALARM(i) = target;
    }
}

static void fire_all(void)
{
    uint32_t target = TIMERAWL + 1000;
    for (uint32_t i = 0; i < 4; ++i)
    {
        ALARM(i) = target;
    }
    wait_intr(0xf);
}

static uint32_t armed_alias(uint32_t alias)
{
    reset_timer();
    arm_all_far();
    REG(TIMER + 0x20 + alias) = 5;
    return ARMED;
}

// One alarm, with NVIC enabled bits disabled. Clear pending before the final
// INTE/INTF writes, then read both INTS and the NVIC pending bit.
static uint32_t interrupt_case(uint32_t alarm, uint32_t raw, uint32_t enable, uint32_t force)
{
    uint32_t bit = 1u << alarm;
    reset_timer();
    INTE = 0;
    INTF = 0;
    if (raw)
    {
        ALARM(alarm) = TIMERAWL + 1000;
        wait_intr(bit);
    }
    NVIC_ICPR = bit;
    INTE = enable ? bit : 0;
    INTF = force ? bit : 0;
    wait_nop(20);
    uint32_t pending = (NVIC_ISPR >> alarm) & 1;
    return (INTS & 0xf) | (pending << 4) | ((INTR & 0xf) << 8);
}

// Alarm 0 fires with INTE = 1, then INTR is cleared. The NVIC latches pending,
// so clear it afterwards: it must stay clear when the IRQ line has dropped.
static uint32_t interrupt_deassert(void)
{
    reset_timer();
    INTF = 0;
    INTE = 1;
    ALARM(0) = TIMERAWL + 1000;
    wait_intr(1);
    INTR = 1;
    NVIC_ICPR = 1;
    wait_nop(20);
    uint32_t pending = NVIC_ISPR & 1;
    return (INTS & 0xf) | (pending << 4) | ((INTR & 0xf) << 8);
}

static uint32_t intr_alias(uint32_t alias, uint32_t value)
{
    reset_timer();
    fire_all();
    REG(TIMER + 0x3c + alias) = value;
    return INTR;
}

static uint32_t rw_alias(uint32_t offset, uint32_t alias, uint32_t initial, uint32_t value)
{
    reset_timer();
    REG(TIMER + offset) = initial;
    REG(TIMER + offset + alias) = value;
    return REG(TIMER + offset);
}

static uint32_t ints_alias(uint32_t alias)
{
    reset_timer();
    INTE = 5;
    INTF = 0xa;
    REG(TIMER + 0x48 + alias) = 0xf;
    return INTS;
}

static void set_counter(uint32_t high, uint32_t low)
{
    TIMELW = low;
    TIMEHW = high;
}

static void border_case(volatile struct timer_results *r, uint32_t offset, int equal)
{
    reset_timer();
    PAUSE = 1;
    set_counter(0, 0x2000);
    uint32_t now = TIMELR;
    ALARM(0) = now + offset;
    if (equal)
    {
        r->border_equal_readback = ALARM(0);
        r->border_equal_armed_now = ARMED;
        r->border_equal_intr_now = INTR;
    }
    else
    {
        r->border_plus1_readback = ALARM(0);
        r->border_plus1_armed_now = ARMED;
        r->border_plus1_intr_now = INTR;
    }
    PAUSE = 0;
    wait_intr(1);
    if (equal)
    {
        r->border_equal_intr_after = INTR;
        r->border_equal_armed_after = ARMED;
    }
    else
    {
        r->border_plus1_intr_after = INTR;
        r->border_plus1_armed_after = ARMED;
    }
}

void timer_measure(volatile struct timer_results *r)
{
    r->done = 0;
    r->cpuid = CPUID;
    // Keep all timer interrupts disabled in the NVIC; ISPR still shows pending.
    NVIC_ICER = 0xff;
    NVIC_ICPR = 0xff;

    // After a rescue reset the bootrom stops before it starts the tick
    // generators (reset_questions had to start TICKS.WATCHDOG itself). Start
    // Timer0 at clk_ref / 12 and restore the old settings at the end.
    uint32_t ctrl = TICKS_CTRL;
    uint32_t cycles = TICKS_CYCLES;
    r->tick_ctrl_before = ctrl;
    r->tick_cycles_before = cycles;
    TICKS_CTRL = 0;
    TICKS_CYCLES = 12;
    TICKS_CTRL = 1;

    // Q1: ARMED readback and plain/alias writes.
    reset_timer();
    uint32_t target = TIMERAWL + 0x100000;
    ALARM(0) = target;
    ALARM(1) = target;
    r->armed_read = ARMED;

    reset_timer();
    arm_all_far();
    ARMED = 0;
    r->armed_plain_zero = ARMED;

    reset_timer();
    arm_all_far();
    ARMED = 1;
    r->armed_plain_one = ARMED;

    reset_timer();
    arm_all_far();
    ARMED = 5;
    r->armed_plain_five = ARMED;

    r->armed_set = armed_alias(SET);
    r->armed_xor = armed_alias(XOR);
    r->armed_clear = armed_alias(CLEAR);

    // Q2: all combinations for each alarm. The value packs INTS, pending and INTR.
    for (uint32_t alarm = 0; alarm < 4; ++alarm)
    {
        uint32_t values[8];
        for (uint32_t bits = 0; bits < 8; ++bits)
        {
            values[bits] = interrupt_case(alarm, (bits >> 2) & 1, (bits >> 1) & 1, bits & 1);
        }
        if (alarm == 0)
        {
            r->irq0_000 = values[0]; r->irq0_001 = values[1];
            r->irq0_010 = values[2]; r->irq0_011 = values[3];
            r->irq0_100 = values[4]; r->irq0_101 = values[5];
            r->irq0_110 = values[6]; r->irq0_111 = values[7];
        }
        else if (alarm == 1)
        {
            r->irq1_000 = values[0]; r->irq1_001 = values[1];
            r->irq1_010 = values[2]; r->irq1_011 = values[3];
            r->irq1_100 = values[4]; r->irq1_101 = values[5];
            r->irq1_110 = values[6]; r->irq1_111 = values[7];
        }
        else if (alarm == 2)
        {
            r->irq2_000 = values[0]; r->irq2_001 = values[1];
            r->irq2_010 = values[2]; r->irq2_011 = values[3];
            r->irq2_100 = values[4]; r->irq2_101 = values[5];
            r->irq2_110 = values[6]; r->irq2_111 = values[7];
        }
        else
        {
            r->irq3_000 = values[0]; r->irq3_001 = values[1];
            r->irq3_010 = values[2]; r->irq3_011 = values[3];
            r->irq3_100 = values[4]; r->irq3_101 = values[5];
            r->irq3_110 = values[6]; r->irq3_111 = values[7];
        }
    }
    r->irq_deassert = interrupt_deassert();

    // Q3: plain and alias writes of the interrupt registers.
    reset_timer();
    fire_all();
    INTR = 0;
    r->intr_plain_zero = INTR;
    reset_timer();
    fire_all();
    INTR = 5;
    r->intr_plain_five = INTR;
    r->intr_set = intr_alias(SET, 5);
    r->intr_xor = intr_alias(XOR, 5);
    r->intr_clear = intr_alias(CLEAR, 5);

    reset_timer();
    INTE = 5;
    INTE = 0xa;
    r->inte_plain = INTE;
    r->inte_set = rw_alias(0x40, SET, 5, 0xa);
    r->inte_xor = rw_alias(0x40, XOR, 5, 0xa);
    r->inte_clear = rw_alias(0x40, CLEAR, 5, 0xa);

    reset_timer();
    INTF = 5;
    INTF = 0xa;
    r->intf_plain = INTF;
    r->intf_set = rw_alias(0x44, SET, 5, 0xa);
    r->intf_xor = rw_alias(0x44, XOR, 5, 0xa);
    r->intf_clear = rw_alias(0x44, CLEAR, 5, 0xa);

    r->ints_plain = ints_alias(0);
    r->ints_set = ints_alias(SET);
    r->ints_xor = ints_alias(XOR);
    r->ints_clear = ints_alias(CLEAR);

    // Q4: readback, a past target, a target across the low-word wrap, and borders.
    reset_timer();
    ALARM(2) = 0x12345678;
    r->alarm_readback = ALARM(2);

    reset_timer();
    set_counter(0, 0x1000);
    ALARM(0) = 0xf9c; // 100 counts in the past
    r->past_readback = ALARM(0);
    wait_nop(1000000);
    r->past_intr = INTR;
    r->past_armed = ARMED;

    reset_timer();
    set_counter(0, 0xfffffff0);
    ALARM(0) = 0x10;
    r->wrap_readback = ALARM(0);
    r->wrap_armed_before = ARMED;
    r->wrap_intr_before = INTR;
    wait_intr(1);
    r->wrap_intr_after = INTR;
    r->wrap_armed_after = ARMED;

    border_case(r, 0, 1);
    border_case(r, 1, 0);

    // Q5: an armed alarm across a stop and a change of the Timer0 tick.
    reset_timer();
    ALARM(0) = TIMERAWL + 10000;
    r->tick_armed_initial = ARMED;
    r->tick_counter_initial = TIMERAWL;
    TICKS_CTRL = 0;
    wait_nop(10000);
    r->tick_armed_stopped = ARMED;
    r->tick_counter_stopped = TIMERAWL;
    TICKS_CYCLES = 24;
    TICKS_CTRL = 1;
    r->tick_armed_restarted = ARMED;
    r->tick_counter_restarted = TIMERAWL;
    wait_intr(1);
    r->tick_intr_after = INTR;
    r->tick_armed_after = ARMED;
    TICKS_CTRL = 0;
    TICKS_CYCLES = cycles;
    TICKS_CTRL = ctrl;

    r->done = TIMER_QUESTIONS_DONE;
}
