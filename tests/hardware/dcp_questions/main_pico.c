/**
 * main_pico.c
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

// Prints the results on USB and UART, for a board without a debugger

#include <stdio.h>
#include "pico/stdlib.h"
#include "dcp_questions.h"

static void print(const char *name, uint32_t index, const uint32_t *words, uint32_t count)
{
    printf("%s %lu", name, index);
    for (uint32_t i = 0; i < count; i++)
    {
        printf(" %08lx", words[i]);
    }
    printf("\n");
}

int main()
{
    stdio_init_all();
    while (true)
    {
        printf("dcp_questions\n");
        dcp_measure(print);
        dcp_measure_access(print);
        printf("end\n\n");
        sleep_ms(3000);
    }
}
