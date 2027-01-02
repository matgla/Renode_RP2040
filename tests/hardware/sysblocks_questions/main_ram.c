/**
 * main_ram.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Entry for a run from SRAM started by a debugger. measure.sh selects the case
// in PARAM_CASE; results are left in ram_results.

#include "sysblocks_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define PARAM_CASE REG(0x20028000)

volatile struct sysblocks_results ram_results;

__attribute__((noreturn, used)) static void ram_main(void)
{
    sysblocks_measure(&ram_results, PARAM_CASE);
    for (;;)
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
