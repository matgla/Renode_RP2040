/**
 * main_pico.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Case 0 (Q1, Q2, Q3, Q7) for a board without a debugger. It resets the UART and the USB clock of the SDK, so stdio is started
// only after the measurement. The other cases need measure.sh.

#include <stdio.h>
#include "pico/stdlib.h"
#include "resets_questions.h"

static volatile struct resets_results results;

int main()
{
    uint32_t *words = (uint32_t *)&results;
    for (uint32_t i = 0; i < sizeof(results) / 4; ++i)
    {
        words[i] = RESETS_NOT_RUN;
    }
    resets_measure(&results, 0);
    set_sys_clock_khz(150000, true);
    stdio_init_all();

    while (true)
    {
        printf("resets_questions, CPUID 0x%08lx\n", results.cpuid);
#define X(name, count, text)                                \
    for (uint32_t i = 0; i < count; ++i)                    \
    {                                                       \
        printf("%s [%lu] 0x%lx\n", text, i, results.name[i]); \
    }
        RESETS_RESULTS(X)
#undef X
        printf("done 0x%lx\n\n", results.done);
        sleep_ms(3000);
    }
}
