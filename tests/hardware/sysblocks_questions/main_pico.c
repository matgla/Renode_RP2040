/**
 * main_pico.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Case 0 for a board without a debugger. The code runs from flash here, so the counters of XIP and of SRAM0-7 differ from a run
// from SRAM. The other cases need measure.sh.

#include <stdio.h>
#include "pico/stdlib.h"
#include "sysblocks_questions.h"

static volatile struct sysblocks_results results;

int main()
{
    uint32_t *words = (uint32_t *)&results;
    for (uint32_t i = 0; i < sizeof(results) / 4; ++i)
    {
        words[i] = SYSBLOCKS_NOT_RUN;
    }
    sysblocks_measure(&results, 0);
    stdio_init_all();

    while (true)
    {
        printf("sysblocks_questions, CPUID 0x%08lx\n", results.cpuid);
#define X(name, count, text)                                  \
    for (uint32_t i = 0; i < count; ++i)                      \
    {                                                         \
        printf("%s [%lu] 0x%lx\n", text, i, results.name[i]); \
    }
        SYSBLOCKS_RESULTS(X)
#undef X
        printf("done 0x%lx\n\n", results.done);
        sleep_ms(3000);
    }
}
