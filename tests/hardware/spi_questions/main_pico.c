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
#include "spi_questions.h"

static volatile struct spi_results results;

int main()
{
    stdio_init_all();
    spi_measure(&results);

    while (true)
    {
        printf("spi_questions, CPUID 0x%08lx, bit period %lu\n", results.cpuid, results.bit_period);
#define X(name, text) printf("%-76s 0x%lx\n", text, results.name);
        SPI_RESULTS(X)
#undef X
        static const char *const names[] = {
#define X(text) text,
            SPI_TRACES(X)
#undef X
        };
        for (int i = 0; i < SPI_TRACE_COUNT; ++i)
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
