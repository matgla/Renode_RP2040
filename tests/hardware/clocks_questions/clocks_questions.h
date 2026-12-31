/**
 * clocks_questions.h
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdbool.h>
#include <stdint.h>

#define CLOCKS_QUESTIONS_DONE 0x600dd00du

#define RESUS_CASES 3
#define WC_CASES 9
#define XOSC_PROVOKE_CASES 6
#define ROSC_PROVOKE_CASES 11
#define NOT_PROVOKED 0xffffffffu

// Registers of clk_sys at one moment
struct clk_sys_state
{
    uint32_t ctrl;
    uint32_t selected;
    uint32_t resus_status;
    uint32_t khz; // measured by the frequency counter
};

struct resus_case
{
    bool resussed;                 // RESUSSED was seen in time
    struct clk_sys_state before;
    struct clk_sys_state during;   // resus is active
    struct clk_sys_state released; // the cause is gone, CLEAR is not written yet
    struct clk_sys_state cleared;
};

// STATUS of an oscillator before and after one write
struct wc_case
{
    uint32_t before;
    uint32_t after;
};

struct wc_results
{
    uint32_t initial_status; // left by the bootrom and the SDK
    uint32_t initial_ctrl;
    struct wc_case provoke[ROSC_PROVOKE_CASES]; // BADWRITE is cleared before each write
    uint32_t repeated[ROSC_PROVOKE_CASES]; // STATUS after BADWRITE is cleared and the write repeated
    uint32_t used; // the first write that sets BADWRITE, or NOT_PROVOKED. It precedes each of these:
    struct wc_case clear[WC_CASES];
};

struct clocks_results
{
    uint32_t done;
    uint32_t chip_id;
    struct resus_case resus[RESUS_CASES];
    struct wc_results xosc;
    struct wc_results rosc;
    uint32_t peri_khz;          // clk_peri with DIV = 1, RP2350 only
    uint32_t peri_div_zero_khz; // clk_peri with DIV = 0, RP2350 only
};

extern const char *const resus_names[RESUS_CASES];
extern const char *const wc_names[WC_CASES];
extern const char *const provoke_names[ROSC_PROVOKE_CASES]; // XOSC has the first XOSC_PROVOKE_CASES

// Indexes of wc_names used for the answer to Q3
#define WC_WRITE_ZERO 0
#define WC_WRITE_OTHER 1
#define WC_WRITE_ONE 2

void clocks_measure(volatile struct clocks_results *r);
