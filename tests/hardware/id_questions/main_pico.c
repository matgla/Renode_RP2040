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
#include "id_questions.h"

static volatile struct id_results results;

int main()
{
    stdio_init_all();
    id_measure(&results);

    while (true)
    {
        printf("id_questions, CPUID 0x%08lx\n", results.cpuid);
#define X(name, text) printf("%-74s 0x%lx\n", text, results.name);
        ID_RESULTS(X)
#undef X
        for (int i = 0; i < SFDP_WORDS; ++i)
        {
            printf("Q2 SFDP word %-61d 0x%08lx\n", i, results.sfdp[i]);
        }
        printf("\n");
        sleep_ms(3000);
    }
}
