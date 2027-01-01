/**
 * main_pico.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Prints the non-reboot Q1 plain/Q3 part on USB and UART0. Q1 aliases need
// debugger writes, Q2/Q4 need a watchdog vector and Q5 needs debugger halt
// control, so those are driven by measure.sh.

#include <stdio.h>
#include "pico/stdlib.h"
#include "watchdog_questions.h"

static volatile struct watchdog_results results;

int main()
{
    stdio_init_all();
    watchdog_measure(&results, 0);

    while (true)
    {
        printf("watchdog_questions, CPUID 0x%08lx, case %lu\n", results.cpuid, results.case_id);
#define X(name, text) printf("%-78s 0x%lx\n", text, results.name);
        WATCHDOG_RESULTS(X)
#undef X
        printf("done 0x%lx\n\n", results.done);
        sleep_ms(3000);
    }
}
