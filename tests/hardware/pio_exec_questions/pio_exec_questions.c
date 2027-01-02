/**
 * pio_exec_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// An instruction that comes from MOV EXEC or OUT EXEC stalls, then the event comes: does it wait for the clock divider, and is its
// delay executed? The same PULL in the program is the reference. Only PIO0, no pins are used.

#include "pio_exec_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define RESETS 0x40020000
#define SET 0x2000
#define CLEAR 0x3000
#define BIT_PIO0 (1u << 11)
#define PIO0 0x50200000
#define CTRL REG(PIO0 + 0x00)
#define FSTAT REG(PIO0 + 0x04)
#define TXF0 REG(PIO0 + 0x10)
#define INSTR_MEM(n) REG(PIO0 + 0x48 + 4 * (n))
#define SM0_CLKDIV REG(PIO0 + 0xc8)
#define SM0_EXECCTRL REG(PIO0 + 0xcc)

#define SYST_CSR REG(0xe000e010)
#define SYST_RVR REG(0xe000e014)
#define SYST_CVR REG(0xe000e018)

#define DIVIDER 1000u
#define PULL 0x80a0u
#define PULL_3 0x83a0u
#define MOV_X_OSR 0xa027u
#define MOV_EXEC_X 0xa081u
#define OUT_EXEC 0x60e0u
#define MOV_ISR_NULL 0xa0c3u
#define PUSH 0x8020u
#define NOP 0xa042u

static uint32_t now(void)
{
    return 0xffffff - SYST_CVR; // The timer counts down
}

static void wait(uint32_t cycles)
{
    uint32_t start = now();
    while (((now() - start) & 0xffffff) < cycles)
    {
    }
}

// The state machine stalls in the instruction at address 2
static uint32_t stall(uint32_t instruction, uint32_t word)
{
    REG(RESETS + SET) = BIT_PIO0;
    wait(200);
    REG(RESETS + CLEAR) = BIT_PIO0;
    while (!(REG(RESETS + 8) & BIT_PIO0))
    {
    }
    INSTR_MEM(0) = PULL;
    INSTR_MEM(1) = instruction == OUT_EXEC ? NOP : MOV_X_OSR;
    INSTR_MEM(2) = instruction;
    INSTR_MEM(3) = MOV_ISR_NULL;
    INSTR_MEM(4) = PUSH;
    INSTR_MEM(5) = 5; // jmp 5
    SM0_CLKDIV = DIVIDER << 16;
    TXF0 = word;
    CTRL = 1;
    wait(20 * DIVIDER);
    return SM0_EXECCTRL >> 31;
}

// Cycles until (register & mask) == 0. The divider starts right before the word is written
static uint32_t time_event(volatile uint32_t *address, uint32_t mask)
{
    CTRL = 1u | 1u << 8;
    uint32_t begin = now();
    TXF0 = 5;
    for (uint32_t i = 0; i < 10000 && (*address & mask); ++i)
    {
    }
    return (now() - begin) & 0xffffff;
}

void pio_exec_measure(volatile struct pio_exec_results *r)
{
    static const uint16_t cases[6][2] = {
        {PULL, 0}, {PULL_3, 0}, {MOV_EXEC_X, PULL}, {MOV_EXEC_X, PULL_3}, {OUT_EXEC, PULL}, {OUT_EXEC, PULL_3}};

    r->cpuid = REG(0xe000ed00);
    SYST_RVR = 0xffffff;
    SYST_CVR = 0;
    SYST_CSR = 5;
    for (uint32_t i = 0; i < 6; ++i)
    {
        r->stalled[i] = stall(cases[i][0], cases[i][1]);
        r->pushed[i] = time_event(&FSTAT, 1u << 8);
        stall(cases[i][0], cases[i][1]);
        r->completed[i] = time_event(&SM0_EXECCTRL, 1u << 31);
    }
    r->overhead[0] = time_event(&FSTAT, 0);
    REG(RESETS + SET) = BIT_PIO0;
    r->done = PIO_EXEC_QUESTIONS_DONE;
}
