/**
 * watchdog_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Register-only measurements for RP2350 watchdog Q1-Q4. Q2 and Q4 use the
// watchdog scratch vector to record what happens after a reboot. Q5 is sampled
// by measure.sh with OpenOCD while the cores are halted. No flash or pins are
// written, and no pico-sdk is used in this file.

#include "watchdog_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define CPUID REG(0xe000ed00)
#define WATCHDOG 0x400d8000u
#define CTRL REG(WATCHDOG + 0x00)
#define LOAD REG(WATCHDOG + 0x04)
#define REASON REG(WATCHDOG + 0x08)
#define SCRATCH0 REG(WATCHDOG + 0x0c)
#define SCRATCH4 REG(WATCHDOG + 0x1c)
#define SCRATCH5 REG(WATCHDOG + 0x20)
#define SCRATCH6 REG(WATCHDOG + 0x24)
#define SCRATCH7 REG(WATCHDOG + 0x28)
#define PSM_WDSEL REG(0x40018008)
#define RESETS_WDSEL REG(0x40020004)
#define POWMAN_WDSEL REG(0x40100030)
#define TICKS_CTRL REG(0x40108030)
#define TICKS_CYCLES REG(0x40108034)

#define TIME_MASK 0x00ffffffu
#define ENABLE (1u << 30)
#define TRIGGER (1u << 31)

static volatile struct watchdog_results *results;

static void wait_nop(uint32_t loops)
{
    while (loops--)
    {
        __asm volatile("nop");
    }
}

// The watchdog has no RESETS.RESET bit. Start each non-reboot case by
// disabling it, stopping its tick and clearing LOAD. Each case is preceded by
// a rescue reset in measure.sh, which also clears REASON and the scratch registers.
static void quiesce(void)
{
    CTRL = 0;
    // These cases do not need a chip reset. Keep WDSEL at zero so an
    // unexpected watchdog event cannot hide the register result.
    PSM_WDSEL = 0;
    RESETS_WDSEL = 0;
    POWMAN_WDSEL = 0x5afe0000;
    TICKS_CTRL = 0;
    TICKS_CYCLES = 0;
    LOAD = 0;
    wait_nop(20);
}

static void start_tick(void)
{
    TICKS_CTRL = 0;
    TICKS_CYCLES = 12; // clk_ref / 12
    TICKS_CTRL = 1;
    // Do not hang if a clock is not running. The recorded CTRL shows whether
    // the generator actually started.
    for (uint32_t i = 0; i < 1000 && !(TICKS_CTRL & 2); ++i)
    {
        __asm volatile("nop");
    }
}

static void finish(volatile struct watchdog_results *r, uint32_t rebooted)
{
    uint32_t ctrl = CTRL;
    r->rebooted = rebooted;
    r->reason = REASON;
    r->time = ctrl & TIME_MASK;
    r->ctrl = ctrl;
    r->scratch0 = SCRATCH0;
    r->psm_wdsel = PSM_WDSEL;
    r->resets_wdsel = RESETS_WDSEL;
    r->powman_wdsel = POWMAN_WDSEL;
    r->done = WATCHDOG_QUESTIONS_DONE;
}

// This is the vector in SCRATCH4-7. A watchdog reboot keeps SRAM and the
// scratch registers, so the result can be left here for the final mdw.
__attribute__((noreturn, used)) static void rebooted_main(void)
{
    finish(results, 1);
    for (;;)
    {
        __asm volatile("nop");
    }
}

static void set_vector(void)
{
    uint32_t pc = (uint32_t)rebooted_main | 1;
    SCRATCH0 = 0x77777777;
    SCRATCH4 = 0xb007c0d3;
    SCRATCH5 = pc ^ 0x4ff83f2d;
    SCRATCH6 = 0x20040000;
    SCRATCH7 = pc;
}

static void measure_q1_q3(volatile struct watchdog_results *r)
{
    quiesce();
    LOAD = 0x123456;
    r->load_read_plain = LOAD;
    r->load_time_plain = CTRL & TIME_MASK;

    // Q3 is deliberately separate: no ENABLE and no tick are active here.
    quiesce();
    LOAD = 0x654321;
    r->disabled_load_read = LOAD;
    r->disabled_time = CTRL & TIME_MASK;
}

static void measure_q2(volatile struct watchdog_results *r)
{
    // Do not call quiesce() or write LOAD in this case. After the rescue reset
    // LOAD has never been written by this program; TIME is expected to be zero.
    r->initial_ctrl = CTRL;
    r->initial_time = CTRL & TIME_MASK;
    PSM_WDSEL = 0x01fffff3; // the stages used by the SDK
    RESETS_WDSEL = 0;
    POWMAN_WDSEL = 0x5afe0000;
    set_vector();
    start_tick();
    r->tick_ctrl = TICKS_CTRL;
    CTRL = ENABLE;
    wait_nop(1000000);
    finish(r, 0); // reached only if no reboot happened
}

static void measure_q4(volatile struct watchdog_results *r, uint32_t timeout)
{
    quiesce();
    PSM_WDSEL = 0;
    RESETS_WDSEL = 0;
    POWMAN_WDSEL = 0x5afe0000;
    set_vector();
    LOAD = 1000;
    start_tick();
    r->initial_ctrl = CTRL;
    r->initial_time = CTRL & TIME_MASK;
    r->tick_ctrl = TICKS_CTRL;
    if (timeout)
    {
        CTRL = ENABLE;
    }
    else
    {
        CTRL = TRIGGER;
    }
    wait_nop(1000000);
    finish(r, 0); // reached only if the program runs on
}

// Q4b: TRIGGER and ENABLE in one write. LOAD is far from a timeout, so REASON.TIMER
// could only come from the trigger itself.
// Q4c: TRIGGER while the tick is stopped.
static void measure_q4_trigger(volatile struct watchdog_results *r, uint32_t tick, uint32_t ctrl)
{
    quiesce();
    set_vector();
    LOAD = 0xfffff0;
    if (tick)
    {
        start_tick();
    }
    r->initial_ctrl = CTRL;
    r->initial_time = CTRL & TIME_MASK;
    r->tick_ctrl = TICKS_CTRL;
    CTRL = ctrl;
    wait_nop(1000000);
    finish(r, 0); // reached only if the program runs on
}

// Q5b: everything is ready for a reboot to the vector. measure.sh halts the core and writes TRIGGER.
static void measure_q5b_setup(void)
{
    quiesce();
    set_vector();
    PSM_WDSEL = 0x01fffff3;
    LOAD = 0xfffff0;
    start_tick();
    CTRL = ENABLE | (1u << 25); // PAUSE_DBG0
    for (;;)
    {
        __asm volatile("nop");
    }
}

static void measure_q5_setup(void)
{
    quiesce();
    LOAD = 0x00ffff00; // far from expiry during the debugger samples
    start_tick();
    CTRL = ENABLE; // PAUSE_JTAG, PAUSE_DBG0 and PAUSE_DBG1 are all zero
    for (;;)
    {
        __asm volatile("nop");
    }
}

void watchdog_measure(volatile struct watchdog_results *r, uint32_t case_id)
{
    results = r;
    r->cpuid = CPUID;
    r->case_id = case_id;
    r->done = 0;

    if (case_id == 2)
    {
        measure_q2(r);
        return;
    }
    if (case_id == 4 || case_id == 5)
    {
        measure_q4(r, case_id == 5);
        return;
    }
    if (case_id == 6)
    {
        measure_q5_setup();
    }

    if (case_id == 7)
    {
        measure_q4_trigger(r, 1, TRIGGER | ENABLE);
        return;
    }
    if (case_id == 8)
    {
        measure_q4_trigger(r, 0, TRIGGER);
        return;
    }
    if (case_id == 9)
    {
        measure_q5b_setup();
    }

    measure_q1_q3(r);
    finish(r, 0);
}
