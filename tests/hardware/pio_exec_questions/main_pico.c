/**
 * main_pico.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// The same for a board without a debugger

#include <stdio.h>
#include "pico/stdlib.h"
#include "pio_exec_questions.h"

static volatile struct pio_exec_results results;

int main()
{
    pio_exec_measure(&results);
    stdio_init_all();

    while (true)
    {
        printf("pio_exec_questions, CPUID 0x%08lx\n", results.cpuid);
#define X(name, count, text)                                 \
    for (uint32_t i = 0; i < count; ++i)                     \
    {                                                        \
        printf("%s [%lu] %lu\n", text, i, results.name[i]); \
    }
        PIO_EXEC_RESULTS(X)
#undef X
        printf("done 0x%lx\n\n", results.done);
        sleep_ms(3000);
    }
}
