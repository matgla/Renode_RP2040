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
#include "i2c_questions.h"

static void print(const char *name, uint32_t value)
{
    printf("%-36s 0x%08lx\n", name, value);
}

int main()
{
    stdio_init_all();
    while (true)
    {
        printf("i2c_questions\n");
        i2c_measure(print, 1); // a board with nothing on GPIO4-7
        printf("end\n\n");
        sleep_ms(3000);
    }
}
