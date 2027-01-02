/**
 * main_pico.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Prints the results on USB and UART, for a board without a debugger. The identifiers of the chip are not printed.

#include <stdio.h>
#include "hardware/structs/scb.h"
#include "hardware/sync.h"
#include "pico/stdlib.h"
#include "otp_questions.h"

static volatile struct otp_results results;

int main()
{
    stdio_init_all();

    // The measurement installs its own vectors
    uint32_t interrupts = save_and_disable_interrupts();
    uint32_t vectors = scb_hw->vtor;
    otp_measure(&results);
    scb_hw->vtor = vectors;
    __dsb();
    restore_interrupts(interrupts);

    while (true)
    {
        printf("otp_questions, CPUID 0x%08lx\n", results.cpuid);
#define X(name, text) printf("%-90s 0x%lx\n", text, results.name);
        OTP_RESULTS(X)
#undef X
        for (int i = 0; i < 64; ++i)
        {
            if (results.sw_lock[i] != 0)
            {
                printf("Q1 SW_LOCK%d 0x%lx\n", i, results.sw_lock[i]);
            }
        }
        for (int i = 0; i < 128; ++i)
        {
            if (results.locks[i] != 0)
            {
                printf("Q1 row 0x%x 0x%06lx\n", 0xf80 + i, results.locks[i]);
            }
        }
        printf("\n");
        sleep_ms(3000);
    }
}
