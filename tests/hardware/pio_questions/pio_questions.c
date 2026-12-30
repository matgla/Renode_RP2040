/**
 * pio_questions.c
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures after how many cycles of clk_sys a PIO program sees a pin that it has set itself: the instruction that sets the
// pin is executed in cycle 0, IN PINS in cycle 1 to 8.
// Uses only registers, so the same file runs on RP2040 and RP2350, with and without the SDK.

#include "pio_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define CPUID REG(0xe000ed00)
#define CPUID_M0PLUS 0x410cc601u

#define PIN 25u // the LED, nothing else should drive it

#define PIO0 0x50200000u
#define PIO_CTRL REG(PIO0 + 0x000)
#define PIO_FSTAT REG(PIO0 + 0x004)
#define PIO_RXF0 REG(PIO0 + 0x020)
#define PIO_INPUT_SYNC_BYPASS REG(PIO0 + 0x038)
#define PIO_INSTR_MEM(n) REG(PIO0 + 0x048 + 4 * (n))
#define PIO_SM0_CLKDIV REG(PIO0 + 0x0c8)
#define PIO_SM0_EXECCTRL REG(PIO0 + 0x0cc)
#define PIO_SM0_SHIFTCTRL REG(PIO0 + 0x0d0)
#define PIO_SM0_INSTR REG(PIO0 + 0x0d8)
#define PIO_SM0_PINCTRL REG(PIO0 + 0x0dc)

#define SET_PINS 0xe000u
#define SET_PINDIRS 0xe080u
#define DELAY_31 (31u << 8)
#define NOP 0xa042u
#define IN_PINS_1 0x4001u
#define PUSH 0x8020u
#define JMP 0x0000u

static void release_resets(uint32_t resets, uint32_t bits)
{
    REG(resets + 0x3000) = bits; // CLEAR alias
    while ((REG(resets + 0x8) & bits) != bits)
    {
    }
}

static void prepare_pin(void)
{
    if (CPUID == CPUID_M0PLUS)
    {
        release_resets(0x4000c000, 1u << 5 | 1u << 8 | 1u << 10); // IO_BANK0, PADS_BANK0, PIO0
        REG(0x4001c004 + 4 * PIN) = 0x52;                         // input enabled, 4 mA, schmitt trigger
        REG(0x40014004 + 8 * PIN) = 6;                            // PIO0
    }
    else
    {
        release_resets(0x40020000, 1u << 6 | 1u << 9 | 1u << 11);
        REG(0x40038004 + 4 * PIN) = 0x52; // clears also ISO
        REG(0x40028004 + 8 * PIN) = 6;
    }
}

// Returns the level read by the instruction executed `distance` cycles after the one that sets the pin
static uint32_t read_after(uint32_t level, uint32_t distance, volatile uint32_t *timeouts)
{
    uint32_t address = 0;
    PIO_CTRL = 0;
    PIO_INSTR_MEM(address++) = SET_PINS | (level ^ 1) | DELAY_31;
    PIO_INSTR_MEM(address++) = SET_PINS | level;
    for (uint32_t i = 1; i < distance; ++i)
    {
        PIO_INSTR_MEM(address++) = NOP;
    }
    PIO_INSTR_MEM(address++) = IN_PINS_1;
    PIO_INSTR_MEM(address++) = PUSH;
    PIO_INSTR_MEM(address) = JMP | address;

    PIO_CTRL = 1u << 4 | 1u << 8; // restart the state machine and its clock divider
    PIO_SM0_INSTR = JMP;
    PIO_CTRL = 1;
    for (uint32_t i = 0; i < 100000; ++i)
    {
        if ((PIO_FSTAT >> 8 & 1) == 0)
        {
            return PIO_RXF0 & 1;
        }
    }
    ++*timeouts;
    return 0;
}

void pio_measure(volatile struct pio_results *r)
{
    r->done = 0;
    r->cpuid = CPUID;
    r->timeouts = 0;
    prepare_pin();

    PIO_CTRL = 0;
    PIO_SM0_CLKDIV = 1u << 16;
    PIO_SM0_EXECCTRL = 31u << 12;
    PIO_SM0_SHIFTCTRL = 0;                       // IN shifts left
    PIO_SM0_PINCTRL = 1u << 26 | PIN << 15 | PIN << 5; // one SET pin, IN base
    PIO_SM0_INSTR = SET_PINDIRS | 1;

    for (uint32_t bypass = 0; bypass < 2; ++bypass)
    {
        PIO_INPUT_SYNC_BYPASS = bypass << PIN;
        uint32_t rise = 0, fall = 0;
        for (uint32_t distance = 1; distance <= PIO_DISTANCES; ++distance)
        {
            rise |= read_after(1, distance, &r->timeouts) << (distance - 1);
            fall |= read_after(0, distance, &r->timeouts) << (distance - 1);
        }
        r->rise[bypass] = rise;
        r->fall[bypass] = fall;
    }
    PIO_CTRL = 0;
    PIO_INPUT_SYNC_BYPASS = 0;
    PIO_SM0_INSTR = SET_PINDIRS;
    r->done = PIO_QUESTIONS_DONE;
}
