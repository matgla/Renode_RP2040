/**
 * main_ram.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Entry for a run from SRAM started by a debugger. Each result is kept with the address of its name, decode.py reads the names
// from ram.elf. The last word is a magic number, so an interrupted run is visible.

#include "i2c_questions.h"

#define MAX_RESULTS 400u

struct ram_results
{
    uint32_t cpuid;
    uint32_t count;
    uint32_t names[MAX_RESULTS];
    uint32_t values[MAX_RESULTS];
    uint32_t magic;
};

volatile struct ram_results ram_results;

static void store(const char *name, uint32_t value)
{
    if (ram_results.count < MAX_RESULTS)
    {
        ram_results.names[ram_results.count] = (uint32_t)(uintptr_t)name;
        ram_results.values[ram_results.count] = value;
        ram_results.count++;
    }
}

__attribute__((noreturn, used)) static void ram_main(void)
{
    ram_results.cpuid = *(volatile uint32_t *)0xe000ed00u;
    i2c_measure(store, 0); // the boards of the rig: no pin is driven
    ram_results.magic = 0x600dd00du;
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
