/**
 * main.c
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures once, then prints the results on USB and UART0 every 3 s

#include <stdio.h>
#include "clocks_questions.h"
#include "hardware/regs/clocks.h"
#include "hardware/regs/xosc.h"
#include "pico/stdlib.h"

#define BADWRITE XOSC_STATUS_BADWRITE_BITS

// Read it with a debugger when there is no USB or UART
volatile struct clocks_results results;

static void print_state(const char *name, const volatile struct clk_sys_state *s)
{
    printf("  %-8s CTRL 0x%02lx  SELECTED 0x%lx  RESUSSED %lu  clk_sys %lu kHz\n", name, s->ctrl, s->selected, s->resus_status, s->khz);
}

static void print_wc(const char *name, const volatile struct wc_results *r, int provoke_cases)
{
    printf("%s, at the start STATUS 0x%08lx, CTRL 0x%06lx\n", name, r->initial_status, r->initial_ctrl);
    for (int i = 0; i < provoke_cases; ++i)
    {
        printf("  %-25s STATUS 0x%08lx -> 0x%08lx%s, cleared and repeated 0x%08lx\n", provoke_names[i], r->provoke[i].before,
               r->provoke[i].after, (r->provoke[i].after & BADWRITE) ? " BADWRITE" : "", r->repeated[i]);
    }
    if (r->used == NOT_PROVOKED)
    {
        printf("  nothing sets BADWRITE\n");
        return;
    }
    printf("  BADWRITE set by: %s\n", provoke_names[r->used]);
    for (int i = 0; i < WC_CASES; ++i)
    {
        printf("  STATUS %s: 0x%08lx -> 0x%08lx, %s\n", wc_names[i], r->clear[i].before, r->clear[i].after,
               !(r->clear[i].before & BADWRITE) ? "BADWRITE was not set, no result" : (r->clear[i].after & BADWRITE) ? "kept" : "cleared");
    }
}

static const char *answer_q2(void)
{
    const volatile struct resus_case *stopped = &results.resus[RESUS_CASES - 1];
    if (!stopped->resussed)
    {
        return "no answer, resus did not start";
    }
    switch (stopped->during.selected)
    {
    case 1: return "SELECTED is 0x1 (clk_ref) during resus, as in the model";
    case 2: return "SELECTED stays 0x2 (as in CTRL) during resus, the model is wrong";
    default: return "SELECTED has another value, see above";
    }
}

static const char *answer_q3(const volatile struct wc_case *cases)
{
    for (int i = WC_WRITE_ZERO; i <= WC_WRITE_ONE; ++i)
    {
        if (!(cases[i].before & BADWRITE))
        {
            return "no answer, BADWRITE was not set";
        }
    }
    const bool zero = !(cases[WC_WRITE_ZERO].after & BADWRITE);
    const bool other = !(cases[WC_WRITE_OTHER].after & BADWRITE);
    const bool one = !(cases[WC_WRITE_ONE].after & BADWRITE);
    if (one && !zero && !other)
    {
        return "only a write of 1 clears it, as in the model";
    }
    if (one && zero && other)
    {
        return "a write of any value clears it, the model is wrong";
    }
    return "another rule, see above";
}

int main()
{
    clocks_measure(&results);
    stdio_init_all();

    while (true)
    {
        printf("clocks_questions, CHIP_ID 0x%08lx, done 0x%08lx\n", results.chip_id, results.done);
        for (int i = 0; i < RESUS_CASES; ++i)
        {
            printf("resus: %s%s\n", resus_names[i], results.resus[i].resussed ? "" : ", DID NOT START");
            print_state("before", &results.resus[i].before);
            print_state("during", &results.resus[i].during);
            print_state("released", &results.resus[i].released);
            print_state("cleared", &results.resus[i].cleared);
        }
        print_wc("XOSC", &results.xosc, XOSC_PROVOKE_CASES);
        print_wc("ROSC", &results.rosc, ROSC_PROVOKE_CASES);
#if PICO_RP2350
        printf("clk_peri: DIV = 1 gives %lu kHz, DIV = 0 gives %lu kHz (the model divides by 4)\n", results.peri_khz, results.peri_div_zero_khz);
#endif
        printf("Q2: %s\n", answer_q2());
        printf("Q3 XOSC: %s\n", answer_q3(results.xosc.clear));
        printf("Q3 ROSC: %s\n\n", answer_q3(results.rosc.clear));
        sleep_ms(3000);
    }
}
