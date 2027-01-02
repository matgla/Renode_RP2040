/**
 * aon_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures the always-on timer of RP2350 (datasheet 12.10). Only the timer registers of POWMAN are written, never
// the ones of power states, regulators or wake-up. No flash writes, no pins.

#include "aon_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define CPUID REG(0xe000ed00)
#define NVIC_ICER1 REG(0xe000e184)
#define NVIC_ISPR1 REG(0xe000e204)
#define NVIC_ICPR1 REG(0xe000e284)

#define RESETS 0x40020000u
#define RESET_TIMER0 (1u << 23)
#define RESET_DONE REG(RESETS + 0x08)

#define XOSC_CTRL REG(0x40048000)
#define XOSC_STATUS REG(0x40048004)
#define XOSC_STARTUP REG(0x4004800c)
#define CLK_REF_CTRL REG(0x40010030)
#define CLK_REF_DIV REG(0x40010034)
#define CLK_REF_SELECTED REG(0x40010038)
#define CLK_SYS_CTRL REG(0x4001003c)

#define TIMERAWL REG(0x400b0028)
#define TICKS_TIMER0_CTRL REG(0x40108018)
#define TICKS_TIMER0_CYCLES REG(0x4010801c)

#define POWMAN 0x40100000u
#define PASSWORD 0x5afe0000u
#define PM(offset) REG(POWMAN + (offset))
#define WRITE(offset, value) (PM(offset) = PASSWORD | (value))

#define BADPASSWD 0x00
#define EXT_TIME_REF 0x4c
#define LPOSC_INT 0x50
#define LPOSC_FRAC 0x54
#define XOSC_INT 0x58
#define XOSC_FRAC 0x5c
#define SET_63 0x60
#define SET_15 0x6c
#define UPPER 0x70
#define LOWER 0x74
#define ALARM_63 0x78
#define ALARM_15 0x84
#define TIMER 0x88
#define INTR 0xe0
#define INTE 0xe4
#define INTF 0xe8
#define INTS 0xec

#define XOR 0x1000
#define SET 0x2000
#define CLEAR 0x3000

#define NONSEC_WRITE (1u << 0)
#define RUN (1u << 1)
#define CLEAR_TIME (1u << 2)
#define ALARM_ENAB (1u << 4)
#define ALARM (1u << 6)
#define USE_LPOSC (1u << 8)
#define USE_XOSC (1u << 9)
#define USE_GPIO_1KHZ (1u << 10)
#define USE_GPIO_1HZ (1u << 13)
#define USING_XOSC (1u << 16)
#define USING_LPOSC (1u << 17)

static void wait_us(uint32_t us)
{
    uint32_t start = TIMERAWL;
    while (TIMERAWL - start < us)
    {
    }
}

static void prepare(void)
{
    XOSC_STARTUP = 0x00c4;
    XOSC_CTRL = 0xfabaa0;
    while (!(XOSC_STATUS & 0x80000000u))
    {
    }
    CLK_SYS_CTRL = 0;
    CLK_REF_DIV = 1u << 16;
    CLK_REF_CTRL = 2;
    while (CLK_REF_SELECTED != 4)
    {
    }
    REG(RESETS + SET) = RESET_TIMER0;
    REG(RESETS + CLEAR) = RESET_TIMER0;
    while (!(RESET_DONE & RESET_TIMER0))
    {
    }
    TICKS_TIMER0_CYCLES = 12;
    TICKS_TIMER0_CTRL = 1;
    wait_us(1000);
}

static void write_time(uint32_t first, uint64_t time)
{
    for (uint32_t i = 0; i < 4; ++i)
    {
        WRITE(first + 4 * i, (uint32_t)(time >> (48 - 16 * i)) & 0xffff);
    }
}

// Stopped, no alarm, with the source selected and SET_TIME written. Ends 3 ms later
static void prepare_timer(uint32_t source, uint64_t time)
{
    WRITE(TIMER, 0);
    wait_us(200);
    PM(INTE) = 0;
    PM(INTF) = 0;
    WRITE(TIMER, ALARM);
    WRITE(LPOSC_INT, 32);
    WRITE(LPOSC_FRAC, 0xc49c);
    WRITE(XOSC_INT, 12000);
    WRITE(XOSC_FRAC, 0);
    write_time(SET_63, time);
    WRITE(TIMER, source);
    wait_us(3000);
    NVIC_ICPR1 = 3u << 12;
}

static void start_timer(uint32_t source, uint64_t time)
{
    prepare_timer(source, time);
    WRITE(TIMER, RUN);
}

// Time of a number of ticks, from an edge to an edge. 0 when it does not count
static uint32_t ticks_time(uint32_t ticks)
{
    uint32_t begin = TIMERAWL;
    uint32_t first = PM(LOWER);
    while (PM(LOWER) == first)
    {
        if (TIMERAWL - begin > 20000)
        {
            return 0;
        }
    }
    uint32_t start = TIMERAWL;
    first = PM(LOWER);
    while (PM(LOWER) - first < ticks)
    {
        if (TIMERAWL - start > 3000000)
        {
            return 0;
        }
    }
    return TIMERAWL - start;
}

static uint32_t next_tick(void)
{
    uint32_t start = TIMERAWL;
    uint32_t first = PM(LOWER);
    while (PM(LOWER) == first && TIMERAWL - start < 50000)
    {
    }
    return TIMERAWL - start;
}

static uint32_t wait_timer(uint32_t mask)
{
    uint32_t start = TIMERAWL;
    while (!(PM(TIMER) & mask) && TIMERAWL - start < 50000)
    {
    }
    return TIMERAWL - start;
}

static uint32_t flags(void)
{
    wait_us(5);
    return ((PM(TIMER) >> 6) & 1) | (((PM(INTR) >> 1) & 1) << 4) | (((PM(INTS) >> 1) & 1) << 8)
        | (((NVIC_ISPR1 >> 13) & 1) << 12) | (((NVIC_ISPR1 >> 12) & 1) << 16);
}

static uint32_t flags_after(uint32_t us)
{
    wait_us(us);
    return flags();
}

// Fired at 1010, still enabled and running at about 1012
static void fire(void)
{
    prepare_timer(USE_XOSC, 1000);
    write_time(ALARM_63, 1010);
    WRITE(TIMER, RUN | ALARM_ENAB);
    wait_timer(ALARM);
    wait_us(2000);
}

static uint32_t stopped_alarm(uint32_t difference)
{
    start_timer(USE_XOSC, 1000);
    wait_us(300);
    WRITE(TIMER, 0);
    wait_us(3000);
    write_time(ALARM_63, PM(LOWER) + difference);
    WRITE(TIMER, ALARM_ENAB);
    return flags_after(5000);
}

static void measure_source(volatile struct aon_results *r)
{
    prepare_timer(USE_LPOSC, 1000);
    r->stopped_set_read = PM(LOWER);
    WRITE(TIMER, RUN);
    r->run_timer_now = PM(TIMER);
    r->run_read_now = PM(LOWER);
    r->run_using_time = wait_timer(USING_LPOSC);
    wait_us(5000);
    r->run_timer_later = PM(TIMER);
    r->lposc_delta = ticks_time(1000);

    WRITE(TIMER, RUN | USE_XOSC);
    r->xosc_switch_now = PM(TIMER);
    r->xosc_switch_time = wait_timer(USING_XOSC);
    r->xosc_switch_timer = PM(TIMER);
    r->xosc_delta = ticks_time(100);

    WRITE(TIMER, 0);
    wait_us(5000);
    r->stop_timer = PM(TIMER);
    uint32_t stopped = PM(LOWER);
    wait_us(5000);
    r->stop_moves = PM(LOWER) - stopped;

    uint32_t start = TIMERAWL;
    WRITE(TIMER, RUN);
    while (PM(LOWER) != 1001 && TIMERAWL - start < 50000)
    {
    }
    r->rerun_first = TIMERAWL - start;
    wait_us(5000);
    r->rerun_timer = PM(TIMER);

    prepare_timer(USE_LPOSC, 1000);
    wait_us(2000);
    r->stopped_use_lposc = PM(TIMER);
    WRITE(TIMER, RUN);
    r->stopped_use_lposc_run = PM(TIMER);
    wait_us(5000);
    r->stopped_use_lposc_later = PM(TIMER);
    prepare_timer(USE_XOSC, 1000);
    wait_us(2000);
    r->stopped_use_xosc = PM(TIMER);
    WRITE(TIMER, RUN);
    r->stopped_use_xosc_run = PM(TIMER);
    wait_us(5000);
    r->stopped_use_xosc_later = PM(TIMER);

    ticks_time(1);
    wait_us(300);
    WRITE(TIMER, 0);
    wait_us(100);
    WRITE(TIMER, RUN);
    r->run_phase = next_tick();
    ticks_time(1);
    wait_us(300);
    WRITE(TIMER, RUN | CLEAR_TIME);
    r->clear_phase = next_tick();

    WRITE(TIMER, RUN | USE_LPOSC);
    r->lposc_back_time = wait_timer(USING_LPOSC);
    r->lposc_back_timer = PM(TIMER);

    // TIMER0 is slower by the same factor
    start_timer(USE_XOSC, 1000);
    wait_us(5000);
    CLK_REF_DIV = 2u << 16;
    wait_us(1000);
    r->ref_div2_delta = ticks_time(100);
    CLK_REF_DIV = 1u << 16;
    wait_us(1000);

    prepare_timer(USE_XOSC, 1000);
    WRITE(XOSC_INT, 6000);
    WRITE(TIMER, RUN);
    r->freq_half_delta = ticks_time(100);

    prepare_timer(USE_XOSC, 1000);
    WRITE(XOSC_INT, 12);
    WRITE(XOSC_FRAC, 0x8000);
    WRITE(TIMER, RUN);
    r->freq_frac_delta = ticks_time(10000);

    start_timer(USE_XOSC, 1000);
    wait_us(5000);
    WRITE(XOSC_INT, 6000);
    r->freq_running_read = PM(XOSC_INT);
    wait_us(5000);
    r->freq_running_delta = ticks_time(100);

    start_timer(USE_XOSC, 1000);
    wait_us(3000);
    WRITE(TIMER, RUN | USE_GPIO_1KHZ);
    wait_us(5000);
    r->gpio_1khz_timer = PM(TIMER);
    uint32_t before = PM(LOWER);
    wait_us(5000);
    r->gpio_1khz_ticks = PM(LOWER) - before;

    start_timer(USE_XOSC, 1000);
    wait_us(3000);
    WRITE(TIMER, RUN | USE_GPIO_1HZ);
    wait_us(5000);
    r->gpio_1hz_timer = PM(TIMER);
    WRITE(TIMER, USE_GPIO_1HZ);
    write_time(SET_63, 900);
    wait_us(3000);
    WRITE(TIMER, RUN | USE_GPIO_1HZ);
    wait_us(300000);
    r->gpio_1hz_step = PM(LOWER);
}

static void measure_control(volatile struct aon_results *r)
{
    start_timer(USE_XOSC, 1000);
    wait_us(2500);
    WRITE(SET_15, 0x5000);
    r->set_running_reg = PM(SET_15);
    wait_us(1000);
    r->set_running_read = PM(LOWER);
    WRITE(TIMER, RUN);
    wait_us(1000);
    r->run_again_read = PM(LOWER);

    start_timer(USE_XOSC, 10000);
    wait_us(2500);
    WRITE(TIMER, RUN | CLEAR_TIME);
    r->clear_timer = PM(TIMER);
    r->clear_read_now = PM(LOWER);
    wait_us(5500);
    r->clear_read_later = PM(LOWER);
    r->clear_set_reg = PM(SET_15);

    start_timer(USE_XOSC, 10000);
    wait_us(2500);
    WRITE(TIMER, 0);
    wait_us(1000);
    WRITE(TIMER, CLEAR_TIME);
    wait_us(2000);
    r->clear_stopped = PM(LOWER);

    prepare_timer(USE_XOSC, 1000);
    WRITE(TIMER, RUN | CLEAR_TIME);
    wait_us(500);
    r->run_clear = PM(LOWER);
}

static void measure_alarm(volatile struct aon_results *r)
{
    prepare_timer(USE_XOSC, 1000);
    write_time(ALARM_63, 1010);
    WRITE(TIMER, RUN | ALARM_ENAB);
    r->alarm_time = wait_timer(ALARM);
    r->alarm_read = PM(LOWER);
    r->alarm_timer = PM(TIMER);

    fire();
    r->alarm_flags = flags();
    PM(INTE) = 2;
    r->alarm_inte = flags();
    PM(INTR) = 2;
    NVIC_ICPR1 = 3u << 12;
    r->alarm_intr_write = flags();
    WRITE(TIMER, RUN | ALARM_ENAB);
    r->alarm_zero = flags();
    WRITE(TIMER + SET, NONSEC_WRITE);
    r->alarm_set_other = flags();
    WRITE(TIMER + CLEAR, NONSEC_WRITE);
    WRITE(TIMER + SET, ALARM);
    r->alarm_set_alias = flags();

    fire();
    WRITE(TIMER, RUN | ALARM_ENAB | ALARM);
    r->alarm_w1c = flags();
    r->alarm_w1c_later = flags_after(5000);

    fire();
    WRITE(TIMER, RUN);
    r->alarm_disable = flags_after(1000);
    WRITE(TIMER, RUN | ALARM);
    r->alarm_disabled_w1c = flags_after(1000);

    fire();
    WRITE(TIMER + CLEAR, ALARM_ENAB);
    WRITE(TIMER + CLEAR, ALARM);
    r->alarm_clear_alias = flags_after(1000);

    fire();
    WRITE(TIMER + CLEAR, ALARM_ENAB);
    WRITE(TIMER + XOR, ALARM);
    r->alarm_xor_alias = flags_after(1000);

    fire();
    WRITE(TIMER + CLEAR, ALARM_ENAB);
    WRITE(TIMER + SET, ALARM);
    r->alarm_disabled_set_alias = flags_after(1000);

    start_timer(USE_XOSC, 1000);
    wait_us(3000);
    write_time(ALARM_63, 500);
    WRITE(TIMER, RUN | ALARM_ENAB);
    r->alarm_past = flags();
    r->alarm_past_later = flags_after(5000);

    r->alarm_equal = stopped_alarm(0);
    r->alarm_stopped_past = stopped_alarm(-1u);
    r->alarm_stopped_future = stopped_alarm(1);

    start_timer(USE_XOSC, 1000);
    write_time(ALARM_63, 2000);
    WRITE(TIMER, RUN | ALARM_ENAB);
    wait_us(2000);
    WRITE(ALARM_15, 500);
    r->alarm_moved = PM(ALARM_15);
    r->alarm_moved_flags = flags_after(5000);

    prepare_timer(USE_XOSC, 1000);
    WRITE(XOSC_INT, 12);
    write_time(ALARM_63, 2000);
    WRITE(TIMER, RUN | ALARM_ENAB);
    r->alarm_fast = flags_after(5000);

    prepare_timer(USE_XOSC, 1000);
    PM(INTF) = 2;
    r->alarm_force = flags();
    PM(INTF) = 0;
    NVIC_ICPR1 = 3u << 12;
}

static void measure_password(volatile struct aon_results *r)
{
    prepare_timer(USE_XOSC, 1000);
    WRITE(BADPASSWD, 1);
    r->nopass_bad_before = PM(BADPASSWD);
    PM(SET_15) = 0x1234;
    r->nopass_set_time = PM(SET_15);
    PM(TIMER) = RUN;
    wait_us(2000);
    r->nopass_timer = PM(TIMER);
    r->nopass_bad = PM(BADPASSWD);
    WRITE(BADPASSWD, 1);
    WRITE(LOWER, 5);
    r->nopass_read_bad = PM(BADPASSWD);
}

static void measure_rollover(volatile struct aon_results *r)
{
    start_timer(USE_XOSC, 0xfffffffeull);
    wait_us(300);
    r->roll_upper = PM(UPPER);
    wait_us(5000);
    r->roll_lower = PM(LOWER);
    r->roll_upper_after = PM(UPPER);

    start_timer(USE_XOSC, 0xfffffffeull);
    wait_us(300);
    r->roll_lower_first = PM(LOWER);
    wait_us(5000);
    r->roll_upper_second = PM(UPPER);

    start_timer(USE_XOSC, 0xfffffffffffffffeull);
    wait_us(5500);
    r->wrap_lower = PM(LOWER);
    r->wrap_upper = PM(UPPER);
}

void aon_measure(volatile struct aon_results *r)
{
    r->cpuid = CPUID;
    r->start_timer = PM(TIMER);
    r->start_upper = PM(UPPER);
    r->start_lower = PM(LOWER);
    r->start_lposc_int = PM(LPOSC_INT);
    r->start_lposc_frac = PM(LPOSC_FRAC);
    r->start_xosc_int = PM(XOSC_INT);
    r->start_xosc_frac = PM(XOSC_FRAC);
    r->start_ext = PM(EXT_TIME_REF);
    r->start_inte = PM(INTE);

    NVIC_ICER1 = 3u << 12;
    prepare();
    measure_source(r);
    measure_control(r);
    measure_alarm(r);
    measure_password(r);
    measure_rollover(r);

    // As after a reset
    prepare_timer(USE_LPOSC, 0);
    write_time(ALARM_63, 0);
    WRITE(TIMER, CLEAR_TIME);
    WRITE(BADPASSWD, 1);
    r->done = AON_QUESTIONS_DONE;
}
