/**
 * main_pico.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Prints the results on USB and UART, for a board without a debugger. Times are in cycles of clk_sys, see ratio

#include <stdio.h>
#include "pico/stdlib.h"
#include "hardware/clocks.h"
#include "adc_questions.h"

static volatile struct adc_results results;

int main()
{
    adc_measure(&results);
    // The measurement has moved the clocks to XOSC
    set_sys_clock_khz(125000, true);
    stdio_init_all();

    while (true)
    {
        printf("adc_questions, CPUID 0x%08lx, ratio %lu\n", results.cpuid, results.ratio);
#define X(name, text) printf("%-78s 0x%lx\n", text, results.name);
        ADC_RESULTS(X)
#undef X
        static const char *const names[] = {
#define X(text) text,
            ADC_TRACES(X)
#undef X
        };
        for (int i = 0; i < ADC_TRACE_COUNT; ++i)
        {
            printf("%s\n", names[i]);
            for (uint32_t j = 0; j < results.trace[i].count; ++j)
            {
                printf("  %lu 0x%lx\n", results.trace[i].change[j].time, results.trace[i].change[j].state);
            }
        }
        sleep_ms(3000);
    }
}
