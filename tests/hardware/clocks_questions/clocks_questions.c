/**
 * clocks_questions.c
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures behaviour of the clocks that the datasheets do not settle:
//   - Q2: what CLK_SYS_SELECTED shows while resus holds clk_sys on clk_ref,
//   - Q3: whether BADWRITE of XOSC and ROSC (type WC) needs a 1 to be cleared,
//         and what a write through the XOR, SET and CLEAR aliases does to it,
//   - which writes to XOSC and ROSC set BADWRITE,
//   - RP2350: clk_peri with an integer divider of 0.

#include "clocks_questions.h"

#include "hardware/clocks.h"
#include "hardware/pll.h"
#include "hardware/structs/rosc.h"
#include "hardware/structs/xosc.h"
#include "hardware/sync.h"
#include "hardware/timer.h"
#include "pico/runtime_init.h"

#define BADWRITE XOSC_STATUS_BADWRITE_BITS
#define ROSC_PHASE_PASSWD_VALUE 0xaau
_Static_assert(XOSC_STATUS_BADWRITE_BITS == ROSC_STATUS_BADWRITE_BITS, "one mask is used for both");

#define RESUS_TIMEOUT_US 10000

const char *const resus_names[RESUS_CASES] = {
    "FRCE, ENABLE = 0",
    "FRCE, ENABLE = 1",
    "PLL SYS stopped, ENABLE = 1",
};

const char *const wc_names[WC_CASES] = {
    "write 0x00000000",
    "write 0xfeffffff",
    "write 0x01000000",
    "SET   0x00000001",
    "SET   0x01000000",
    "CLEAR 0x00000001",
    "CLEAR 0x01000000",
    "XOR   0x00000001",
    "XOR   0x01000000",
};

const char *const provoke_names[ROSC_PROVOKE_CASES] = {
    "DORMANT = 0",
    "DORMANT = 0x12345678",
    "CTRL, FREQ_RANGE as found",
    "CTRL, FREQ_RANGE = 0x123",
    "CTRL, ENABLE = 0x123",
    "CTRL, ENABLE = 0",
    "CTRL, FREQ_RANGE = 0",
    "FREQA, PASSWD = 0",
    "FREQB, PASSWD = 0",
    "PHASE, PASSWD = 0",
    "DIV = 0",
};

static void read_clk_sys(volatile struct clk_sys_state *state)
{
    state->ctrl = clocks_hw->clk[clk_sys].ctrl;
    state->selected = clocks_hw->clk[clk_sys].selected;
    state->resus_status = clocks_hw->resus.status;
    state->khz = frequency_count_khz(CLOCKS_FC0_SRC_VALUE_CLK_SYS);
}

// The timer counts clk_ref, resus does not touch it
static bool wait_for_resus(void)
{
    const uint32_t start = time_us_32();
    while (!(clocks_hw->resus.status & CLOCKS_CLK_SYS_RESUS_STATUS_RESUSSED_BITS))
    {
        if (time_us_32() - start > RESUS_TIMEOUT_US)
        {
            return false;
        }
    }
    return true;
}

static void clear_resus(void)
{
    hw_set_bits(&clocks_hw->resus.ctrl, CLOCKS_CLK_SYS_RESUS_CTRL_CLEAR_BITS);
    hw_clear_bits(&clocks_hw->resus.ctrl, CLOCKS_CLK_SYS_RESUS_CTRL_CLEAR_BITS);
}

static void measure_frce(volatile struct resus_case *c, uint32_t enable)
{
    read_clk_sys(&c->before);
    clocks_hw->resus.ctrl = CLOCKS_CLK_SYS_RESUS_CTRL_TIMEOUT_BITS | enable;
    hw_set_bits(&clocks_hw->resus.ctrl, CLOCKS_CLK_SYS_RESUS_CTRL_FRCE_BITS);
    c->resussed = wait_for_resus();
    read_clk_sys(&c->during);
    hw_clear_bits(&clocks_hw->resus.ctrl, CLOCKS_CLK_SYS_RESUS_CTRL_FRCE_BITS);
    read_clk_sys(&c->released);
    clear_resus();
    read_clk_sys(&c->cleared);
    clocks_hw->resus.ctrl = CLOCKS_CLK_SYS_RESUS_CTRL_RESET;
}

static void measure_stopped_pll(volatile struct resus_case *c)
{
    read_clk_sys(&c->before);
    clocks_hw->resus.ctrl = CLOCKS_CLK_SYS_RESUS_CTRL_TIMEOUT_BITS | CLOCKS_CLK_SYS_RESUS_CTRL_ENABLE_BITS;
    // The core stands still from here until resus starts
    pll_deinit(pll_sys);
    c->resussed = wait_for_resus();
    read_clk_sys(&c->during);
    // As clocks_handle_resus() of the SDK: leave the stopped source, then CLEAR
    hw_clear_bits(&clocks_hw->clk[clk_sys].ctrl, CLOCKS_CLK_SYS_CTRL_SRC_BITS);
    read_clk_sys(&c->released);
    clear_resus();
    read_clk_sys(&c->cleared);
    // Starts the PLLs again and sets every clock, resus is disabled
    runtime_init_clocks();
}

static void write_status(io_rw_32 *status, int id)
{
    switch (id)
    {
    case 0: *status = 0; break;
    case 1: *status = ~BADWRITE; break;
    case 2: *status = BADWRITE; break;
    case 3: hw_set_bits(status, 1); break;
    case 4: hw_set_bits(status, BADWRITE); break;
    case 5: hw_clear_bits(status, 1); break;
    case 6: hw_clear_bits(status, BADWRITE); break;
    case 7: hw_xor_bits(status, 1); break;
    case 8: hw_xor_bits(status, BADWRITE); break;
    }
}

// CTRL and DORMANT have the same fields in XOSC and ROSC. Invalid values of CTRL keep the
// oscillator as it was, invalid values of DORMANT select WAKE.
_Static_assert(XOSC_DORMANT_VALUE_WAKE == ROSC_DORMANT_VALUE_WAKE, "one value is used for both");
_Static_assert(XOSC_CTRL_ENABLE_BITS == ROSC_CTRL_ENABLE_BITS, "one mask is used for both");
_Static_assert(XOSC_CTRL_FREQ_RANGE_BITS == ROSC_CTRL_FREQ_RANGE_BITS, "one mask is used for both");

static bool is_rosc(const io_rw_32 *ctrl)
{
    return ctrl == &rosc_hw->ctrl;
}

// Every register gets a valid value: BADWRITE is not set again by an invalid write while
// one of them still holds an invalid value
static void make_valid(io_rw_32 *ctrl, io_rw_32 *dormant, uint32_t valid_ctrl)
{
    *ctrl = valid_ctrl;
    *dormant = XOSC_DORMANT_VALUE_WAKE;
    if (is_rosc(ctrl))
    {
        rosc_hw->freqa = ROSC_FREQA_PASSWD_VALUE_PASS << ROSC_FREQA_PASSWD_LSB;
        rosc_hw->freqb = ROSC_FREQB_PASSWD_VALUE_PASS << ROSC_FREQB_PASSWD_LSB;
        rosc_hw->phase = (ROSC_PHASE_PASSWD_VALUE << ROSC_PHASE_PASSWD_LSB) | ROSC_PHASE_RESET;
        rosc_hw->div = ROSC_DIV_VALUE_PASS + 8;
    }
    busy_wait_us_32(10);
}

static void provoke(int id, io_rw_32 *ctrl, io_rw_32 *dormant, uint32_t initial_range)
{
    const uint32_t enable = XOSC_CTRL_ENABLE_VALUE_ENABLE << XOSC_CTRL_ENABLE_LSB;
    const uint32_t range = *ctrl & XOSC_CTRL_FREQ_RANGE_BITS;
    switch (id)
    {
    case 0: *dormant = 0; break;
    case 1: *dormant = 0x12345678; break;
    // rosc_disable() of the SDK writes FREQ_RANGE back like this, 0xaa0 after a reset
    case 2: *ctrl = enable | initial_range; break;
    case 3: *ctrl = enable | 0x123; break;
    case 4: *ctrl = (0x123 << XOSC_CTRL_ENABLE_LSB) | range; break;
    // The first write of xosc_init() of the SDK
    case 5: *ctrl = range; break;
    // ROSC only
    case 6: *ctrl = enable; break;
    case 7: rosc_hw->freqa = 0; break;
    case 8: rosc_hw->freqb = 0; break;
    case 9: rosc_hw->phase = ROSC_PHASE_RESET; break;
    case 10: rosc_hw->div = 0; break;
    }
}

static void measure_wc(volatile struct wc_results *r, int provoke_cases, io_rw_32 *status, io_rw_32 *ctrl, io_rw_32 *dormant)
{
    const uint32_t initial_range = *ctrl & XOSC_CTRL_FREQ_RANGE_BITS;
    // 0xaa0, the reset value of both, is valid only in XOSC
    const uint32_t valid_range = is_rosc(ctrl) ? ROSC_CTRL_FREQ_RANGE_VALUE_LOW : initial_range;
    const uint32_t valid_ctrl = (XOSC_CTRL_ENABLE_VALUE_ENABLE << XOSC_CTRL_ENABLE_LSB) | valid_range;
    r->initial_status = *status;
    r->initial_ctrl = *ctrl;
    r->used = NOT_PROVOKED;
    for (int i = 0; i < provoke_cases; ++i)
    {
        make_valid(ctrl, dormant, valid_ctrl);
        *status = BADWRITE;
        busy_wait_us_32(10);
        r->provoke[i].before = *status;
        provoke(i, ctrl, dormant, initial_range);
        busy_wait_us_32(10);
        r->provoke[i].after = *status;
        // The same again, but the register is left invalid
        *status = BADWRITE;
        busy_wait_us_32(10);
        provoke(i, ctrl, dormant, initial_range);
        busy_wait_us_32(10);
        r->repeated[i] = *status;
        if (r->used == NOT_PROVOKED && !(r->provoke[i].before & BADWRITE) && (r->provoke[i].after & BADWRITE))
        {
            r->used = i;
        }
    }
    for (int i = 0; i < WC_CASES && r->used != NOT_PROVOKED; ++i)
    {
        make_valid(ctrl, dormant, valid_ctrl);
        provoke(r->used, ctrl, dormant, initial_range);
        busy_wait_us_32(10);
        make_valid(ctrl, dormant, valid_ctrl);
        r->clear[i].before = *status;
        write_status(status, i);
        busy_wait_us_32(10);
        r->clear[i].after = *status;
    }
    make_valid(ctrl, dormant, valid_ctrl);
    *status = BADWRITE;
}

static void measure_rosc_wc(volatile struct wc_results *r)
{
    // clk_ref and clk_sys do not use ROSC here
    const uint32_t freqa = rosc_hw->freqa;
    const uint32_t freqb = rosc_hw->freqb;
    const uint32_t div = rosc_hw->div;
    measure_wc(r, ROSC_PROVOKE_CASES, &rosc_hw->status, &rosc_hw->ctrl, &rosc_hw->dormant);
    rosc_hw->freqa = (ROSC_FREQA_PASSWD_VALUE_PASS << ROSC_FREQA_PASSWD_LSB) | (freqa & 0xffff);
    rosc_hw->freqb = (ROSC_FREQB_PASSWD_VALUE_PASS << ROSC_FREQB_PASSWD_LSB) | (freqb & 0xffff);
    rosc_hw->div = ROSC_DIV_VALUE_PASS | div;
    rosc_hw->status = BADWRITE;
}

#if PICO_RP2350
static void measure_peri_div(volatile struct clocks_results *r)
{
    clocks_hw->clk[clk_peri].div = 1u << CLOCKS_CLK_PERI_DIV_INT_LSB;
    r->peri_khz = frequency_count_khz(CLOCKS_FC0_SRC_VALUE_CLK_PERI);
    clocks_hw->clk[clk_peri].div = 0;
    busy_wait_us_32(10);
    r->peri_div_zero_khz = frequency_count_khz(CLOCKS_FC0_SRC_VALUE_CLK_PERI);
    clocks_hw->clk[clk_peri].div = 1u << CLOCKS_CLK_PERI_DIV_INT_LSB;
}
#endif

void clocks_measure(volatile struct clocks_results *r)
{
    const uint32_t interrupts = save_and_disable_interrupts();
    r->done = 0;
    r->chip_id = *(io_ro_32 *)SYSINFO_BASE;
    measure_wc(&r->xosc, XOSC_PROVOKE_CASES, &xosc_hw->status, &xosc_hw->ctrl, &xosc_hw->dormant);
    measure_rosc_wc(&r->rosc);
#if PICO_RP2350
    measure_peri_div(r);
#endif
    measure_frce(&r->resus[0], 0);
    measure_frce(&r->resus[1], CLOCKS_CLK_SYS_RESUS_CTRL_ENABLE_BITS);
    measure_stopped_pll(&r->resus[2]);
    r->done = CLOCKS_QUESTIONS_DONE;
    restore_interrupts(interrupts);
}
