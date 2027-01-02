/**
 * main_pico.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Prints the results on USB and UART, for a board without a debugger.

#include <stdio.h>
#include "pico/stdlib.h"
#include "aon_questions.h"

static volatile struct aon_results results;

int main()
{
    stdio_init_all();
    aon_measure(&results);

    while (true)
    {
        printf("aon_questions, CPUID 0x%08lx\n", results.cpuid);
#define X(name, text) printf("%-78s 0x%lx\n", text, results.name);
        AON_RESULTS(X)
#undef X
        printf("\n");
        sleep_ms(3000);
    }
}
