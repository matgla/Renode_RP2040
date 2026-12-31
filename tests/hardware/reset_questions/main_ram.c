/**
 * main_ram.c
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Marks registers of RP2350, reboots the chip by the watchdog and stores what is left of the
// marks. The parameters are written by measure.sh: PSM WDSEL, POWMAN WDSEL and how to start
// the reboot (0: TRIGGER without ticks, 1: TRIGGER, 2: LOAD).

#include <stdint.h>
#define REG(a) (*(volatile uint32_t *)(a))
#define POWMAN 0x40100000u
#define WATCHDOG 0x400d8000u
#define PSM 0x40018000u
struct results { uint32_t done, before, chip_reset, reason, wd_scratch0, psm_wdsel, powman_wdsel, pm_scratch0, pm_scratch7, pm_boot3, lposc, bootdis; };
#define R ((volatile struct results *)0x20020000)
#define PARAM(n) REG(0x20020040u + 4 * (n))

__attribute__((noreturn, used)) static void after(void)
{
    R->chip_reset = REG(POWMAN + 0x2c);
    R->reason = REG(WATCHDOG + 0x08);
    R->wd_scratch0 = REG(WATCHDOG + 0x0c);
    R->psm_wdsel = REG(PSM + 0x08);
    R->powman_wdsel = REG(POWMAN + 0x30);
    R->pm_scratch0 = REG(POWMAN + 0xb0);
    R->pm_scratch7 = REG(POWMAN + 0xcc);
    R->pm_boot3 = REG(POWMAN + 0xdc);
    R->lposc = REG(POWMAN + 0x54);
    R->bootdis = REG(POWMAN + 0xa8);
    R->done = 0x600dd00d;
    for (;;) __asm volatile("nop");
}

__attribute__((noreturn, used)) static void start(void)
{
    // the debugger is gone when the reboot happens
    for (volatile uint32_t i = 0; i < 200000; ++i) {}
    REG(POWMAN + 0x54) = 0x5afe1234;
    REG(POWMAN + 0xb0) = 0x55667788;
    REG(POWMAN + 0xcc) = 0x55667799;
    REG(POWMAN + 0xdc) = 0x556677aa;
    REG(POWMAN + 0x2c) = 0x5afe0001; // DOUBLE_TAP
    REG(POWMAN + 0xa8) = 0x5afe0002; // BOOTDIS.NEXT
    REG(POWMAN + 0x30) = 0x5afe0000 | PARAM(1);
    REG(PSM + 0x08) = PARAM(0);
    REG(WATCHDOG + 0x0c) = 0x77777777;
    uint32_t pc = (uint32_t)after | 1;
    REG(WATCHDOG + 0x1c) = 0xb007c0d3;
    REG(WATCHDOG + 0x20) = pc ^ 0x4ff83f2d;
    REG(WATCHDOG + 0x24) = 0x20040000;
    REG(WATCHDOG + 0x28) = pc;
    R->before = REG(POWMAN + 0x2c);
    if (PARAM(2) != 0)
    {
        REG(0x40108034) = 12; // TICKS.WATCHDOG
        REG(0x40108030) = 1;
    }
    if (PARAM(2) == 2)
    {
        REG(WATCHDOG + 0x04) = 1000;
        REG(WATCHDOG) = 0x40000000;
    }
    else
    {
        REG(WATCHDOG) = 0x80000000;
    }
    for (;;) __asm volatile("nop");
}

__attribute__((naked, section(".entry"))) void entry(void)
{
    __asm volatile("cpsid i\n ldr r0, =0x20040000\n mov sp, r0\n b start\n .ltorg");
}
