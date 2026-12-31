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
#include "dma_questions.h"

static volatile struct dma_results results;

int main()
{
    stdio_init_all();
    dma_measure(&results);

    while (true)
    {
        printf("dma_questions, CPUID 0x%08lx, done 0x%08lx\n", results.cpuid, results.done);
        for (int f = 0; f < DMA_FLAGS; ++f)
        {
            for (int w = 0; w < DMA_WRITES; ++w)
            {
                printf("%-11s %-12s 0x%08lx -> 0x%08lx\n", dma_flag_names[f], dma_write_names[w], results.cases[f][w].before, results.cases[f][w].after);
            }
        }
        printf("\n");
        sleep_ms(3000);
    }
}
