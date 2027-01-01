/**
 * main_ram.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Entry for a run from SRAM started by a debugger. Results are left in
// ram_results; this is the only entry which enables the Q14 SS measurement.

#include "gpio_questions.h"

volatile struct gpio_results ram_results;

__attribute__((noreturn, used)) static void ram_main(void)
{
    gpio_measure(&ram_results);
    while (1)
    {
        __asm volatile("nop");
    }
}

__attribute__((naked, section(".entry"))) void ram_entry(void)
{
    __asm volatile("cpsid i\n"
                   "ldr r0, =__stack_top\n"
                   "mov sp, r0\n"
                   "ldr r0, =ram_main\n"
                   "bx r0\n"
                   ".ltorg\n");
}
