/**
 * main_pico.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Prints the results on USB and UART, for a board without a debugger. The clocks and the timer of the SDK are changed by the
// measurement, so it runs before stdio is started and the board resets itself after it.

#include <stdio.h>
#include "hardware/watchdog.h"
#include "pico/stdlib.h"
#include "irq_questions.h"

static struct irq_results __uninitialized_ram(results);

int main()
{
    if (results.done != IRQ_QUESTIONS_DONE)
    {
        irq_measure(&results);
        watchdog_reboot(0, 0, 0);
        while (true)
        {
        }
    }
    stdio_init_all();

    while (true)
    {
        printf("irq_questions, CPUID 0x%08lx\n", results.cpuid);
#define X(name, count, text)                                  \
    for (uint32_t i = 0; i < count; ++i)                      \
    {                                                         \
        printf("%s [%lu] 0x%lx\n", text, i, results.name[i]); \
    }
        IRQ_RESULTS(X)
#undef X
        printf("\n");
        sleep_ms(3000);
    }
}
