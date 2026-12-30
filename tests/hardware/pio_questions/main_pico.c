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
#include "pio_questions.h"

static volatile struct pio_results results;

int main()
{
    stdio_init_all();
    pio_measure(&results);

    while (true)
    {
        printf("pio_questions, CPUID 0x%08lx, timeouts %lu\n", results.cpuid, results.timeouts);
        for (int bypass = 0; bypass < 2; ++bypass)
        {
            printf("synchronizer %s: rise 0x%02lx, fall 0x%02lx\n", bypass ? "bypassed" : "enabled ",
                   results.rise[bypass], results.fall[bypass]);
        }
        printf("\n");
        sleep_ms(3000);
    }
}
