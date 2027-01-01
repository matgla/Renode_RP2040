/**
 * main_pico.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Prints the results on USB and UART for a board without a debugger. The SDK
// build is flash-resident, so Q14 is deliberately left GPIO_UNMEASURED; use
// main_ram.c for the SS/INOVER measurement without flash instruction fetches.

#include <stdio.h>
#include "pico/stdlib.h"
#include "gpio_questions.h"

static volatile struct gpio_results results;

int main()
{
    // Q1 must be read before the SDK initializes stdio and touches pins.
    gpio_measure(&results);
    stdio_init_all();

    while (true)
    {
        printf("gpio_questions, CPUID 0x%08lx\n", results.cpuid);
#define X(name, text) printf("%-78s 0x%08lx\n", text, results.name);
        GPIO_RESULTS(X)
#undef X
        for (uint32_t i = 0; i < GPIO_BANK0_MAX; ++i)
        {
            printf("Q1 bank0 pad[%lu] 0x%08lx, CTRL 0x%08lx, STATUS 0x%08lx\n",
                   i, results.initial_bank0_pad[i], results.initial_bank0_ctrl[i],
                   results.initial_bank0_status[i]);
        }
        for (uint32_t i = 0; i < GPIO_QSPI_PADS; ++i)
        {
            printf("Q1 QSPI pad[%lu] 0x%08lx\n", i, results.initial_qspi_pad[i]);
        }
        for (uint32_t i = 0; i < GPIO_QSPI_PINS; ++i)
        {
            printf("Q1 QSPI CTRL[%lu] 0x%08lx, STATUS 0x%08lx\n",
                   i, results.initial_qspi_ctrl[i], results.initial_qspi_status[i]);
        }
        for (uint32_t i = 0; i < GPIO_SUMMARY_COUNT; ++i)
        {
            printf("Q12 summary initial[%lu] 0x%08lx, event 0x%08lx\n",
                   i, results.initial_summary[i], results.event_summary[i]);
        }
        printf("done 0x%08lx\n", results.done);
        sleep_ms(3000);
    }
}
