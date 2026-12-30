/**
 * main_pico.c
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Prints the results on USB and UART, for a board without a debugger

#include <stdio.h>
#include "pico/stdlib.h"
#include "sio_questions.h"

static volatile struct sio_results results;

int main()
{
    stdio_init_all();
    sio_measure(&results);

    while (true)
    {
        printf("sio_questions, CPUID 0x%08lx, FIFO depth %lu\n", results.cpuid, results.fifo_depth);
        for (int i = 0; i < FIFO_CASES; ++i)
        {
            printf("%s set, FIFO_ST reads 0x%lx 0x%lx, after a write of 0x%08lx: 0x%lx\n", results.fifo[i].flag == 8 ? "ROE" : "WOF",
                   results.fifo[i].before[0], results.fifo[i].before[1], results.fifo[i].value, results.fifo[i].after);
        }
        for (uint32_t i = 0; i < results.div_count; ++i)
        {
            printf("%s 0x%08lx / 0x%08lx = 0x%08lx r 0x%08lx\n", results.div[i].is_signed ? "signed  " : "unsigned",
                   results.div[i].dividend, results.div[i].divisor, results.div[i].quotient, results.div[i].remainder);
        }
        printf("\n");
        sleep_ms(3000);
    }
}
