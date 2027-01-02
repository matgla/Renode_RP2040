/**
 * pio_sticky_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// What OUT_STICKY of EXECCTRL does: two state machines of PIO0 write the same pins. Only the registers PADOUT and PADOE are
// read, no pin has the function of the PIO, so nothing is driven.

#include "pio_sticky_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define RESETS 0x40020000
#define SET 0x2000
#define CLEAR 0x3000
#define BIT_PIO0 (1u << 11)
#define PIO0 0x50200000
#define CTRL REG(PIO0 + 0x00)
#define TXF(sm) REG(PIO0 + 0x10 + 4 * (sm))
#define PADOUT REG(PIO0 + 0x3c)
#define PADOE REG(PIO0 + 0x40)
#define INSTR_MEM(n) REG(PIO0 + 0x48 + 4 * (n))
#define CLKDIV(sm) REG(PIO0 + 0xc8 + 0x18 * (sm))
#define EXECCTRL(sm) REG(PIO0 + 0xcc + 0x18 * (sm))
#define SHIFTCTRL(sm) REG(PIO0 + 0xd0 + 0x18 * (sm))
#define INSTR(sm) REG(PIO0 + 0xd8 + 0x18 * (sm))
#define PINCTRL(sm) REG(PIO0 + 0xdc + 0x18 * (sm))

#define SYST_CSR REG(0xe000e010)
#define SYST_RVR REG(0xe000e014)
#define SYST_CVR REG(0xe000e018)

#define STICKY (1u << 17)
#define INLINE_EN (1u << 18 | 31u << 19) // Bit 31 of the data
#define SIDE_PINDIR (1u << 29)
#define WRAP (31u << 12)

#define SET_PINS(v) (0xe000u | (v))
#define SET_X(v) (0xe020u | (v))
#define SET_DIRS(v) (0xe080u | (v))
#define PULL 0x80a0u
#define MOV_PINS_X 0xa001u
#define MOV_DIRS_X 0xa061u
#define MOV_X_OSR 0xa027u
#define OUT_PINS_32 0x6000u
#define OUT_DIRS_32 0x6080u
#define NOP 0xa042u
#define JMP(n) (n)

// 4 pins from GPIO0 for SET and OUT
#define PINS (4u << 26 | 4u << 20)
#define SIDE_1 (1u << 29)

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

static void run(uint32_t sm, uint32_t instruction)
{
    INSTR(sm) = instruction;
    wait(100);
}

// Puts a word in X and in the OSR
static void load(uint32_t sm, uint32_t value)
{
    TXF(sm) = value;
    run(sm, PULL);
    run(sm, MOV_X_OSR);
}

static uint32_t both_reads(volatile uint32_t *reg)
{
    uint32_t first = *reg;
    wait(3000);
    return first | *reg << 16;
}

// SM1 writes, the result is read at once and later
static uint32_t other(uint32_t instruction, volatile uint32_t *reg)
{
    INSTR(1) = instruction;
    return both_reads(reg);
}

// Both state machines have the same pins, SM0 is sticky. The enabled ones execute JMP 0
static void start(uint32_t enabled)
{
    REG(RESETS + SET) = BIT_PIO0;
    wait(200);
    REG(RESETS + CLEAR) = BIT_PIO0;
    while (!(REG(RESETS + 8) & BIT_PIO0))
    {
    }
    for (uint32_t i = 0; i < 2; ++i)
    {
        PINCTRL(i) = PINS;
    }
    INSTR_MEM(0) = JMP(0); // A reset of the PIO does not clear the instructions
    EXECCTRL(0) = WRAP | STICKY;
    CTRL = enabled;
    wait(100);
}

static uint32_t time_back(uint32_t phase)
{
    start(0);
    CLKDIV(0) = 1000u << 16;
    CTRL = 1;
    wait(3000);
    run(0, SET_PINS(5));
    wait(3000);
    CTRL = 1u | 1u << 8;
    wait(phase);
    uint32_t begin = now();
    INSTR(1) = SET_PINS(10);
    __asm volatile("dsb");
    for (uint32_t i = 0; i < 10000 && PADOUT != 5; ++i)
    {
    }
    return (now() - begin) & 0xffffff;
}

static uint32_t sample(void)
{
    uint32_t seen = 0;
    for (uint32_t i = 0; i < 200; ++i)
    {
        seen |= 1u << PADOUT;
        for (uint32_t j = i % 7; j; --j)
        {
            __asm volatile("nop");
        }
    }
    return seen;
}

// SM0 alone: a loop of two instructions with an optional side-set of GPIO0
static uint32_t own_values(uint32_t first, uint32_t second)
{
    start(0);
    INSTR_MEM(1) = first;
    INSTR_MEM(2) = second;
    PINCTRL(0) = PINS | 2u << 29;
    EXECCTRL(0) = STICKY | 1u << 30 | 2u << 12 | 1u << 7;
    run(0, SET_PINS(0));
    INSTR(0) = JMP(1);
    wait(100);
    CTRL = 1;
    wait(100);
    return sample();
}

static uint32_t values(uint32_t second)
{
    start(0);
    INSTR_MEM(1) = SET_PINS(10);
    INSTR_MEM(2) = second;
    EXECCTRL(1) = 2u << 12 | 1u << 7;
    INSTR(1) = JMP(1);
    wait(100);
    CTRL = 3;
    run(0, SET_PINS(5));
    return sample();
}

void pio_sticky_measure(volatile struct pio_sticky_results *r)
{
    r->cpuid = REG(0xe000ed00);
    SYST_RVR = 0xffffff;
    SYST_CVR = 0;
    SYST_CSR = 5;

    start(0);
    run(0, SET_PINS(5));
    r->disabled[0] = other(SET_PINS(10), &PADOUT);
    start(1);
    run(0, SET_PINS(5));
    r->idle[0] = other(SET_PINS(10), &PADOUT);
    start(0);
    INSTR_MEM(0) = PULL;
    CTRL = 1;
    run(0, SET_PINS(5));
    r->stalled[0] = other(SET_PINS(10), &PADOUT);
    start(1);
    EXECCTRL(0) = WRAP;
    run(0, SET_PINS(5));
    r->not_sticky[0] = other(SET_PINS(10), &PADOUT);
    r->divider[0] = time_back(100);
    r->divider[1] = time_back(600);

    start(1);
    load(0, 5);
    run(0, MOV_PINS_X);
    r->instructions[0] = other(SET_PINS(10), &PADOUT);
    start(1);
    load(0, 5);
    run(0, OUT_PINS_32);
    r->instructions[1] = other(SET_PINS(10), &PADOUT);
    start(1);
    PINCTRL(0) = PINS | SIDE_1;
    run(0, NOP | 1u << 12);
    r->instructions[2] = other(SET_PINS(10), &PADOUT);

    start(1);
    run(0, SET_DIRS(5));
    r->dirs[0] = other(SET_DIRS(10), &PADOE);
    start(1);
    load(0, 5);
    run(0, MOV_DIRS_X);
    r->dirs[1] = other(SET_DIRS(10), &PADOE);
    start(1);
    load(0, 5);
    run(0, OUT_DIRS_32);
    r->dirs[2] = other(SET_DIRS(10), &PADOE);
    start(1);
    PINCTRL(0) = PINS | SIDE_1;
    EXECCTRL(0) = WRAP | STICKY | SIDE_PINDIR;
    run(0, NOP | 1u << 12);
    r->dirs[3] = other(SET_DIRS(10), &PADOE);

    start(1);
    run(0, SET_PINS(5));
    run(0, SET_DIRS(3));
    r->pins_and_dirs[0] = other(SET_PINS(10), &PADOUT);
    r->pins_and_dirs[1] = other(SET_DIRS(12), &PADOE);
    start(1);
    run(0, SET_DIRS(3));
    run(0, SET_PINS(5));
    r->dirs_and_pins[0] = other(SET_PINS(10), &PADOUT);
    r->dirs_and_pins[1] = other(SET_DIRS(12), &PADOE);

    for (uint32_t i = 0; i < 2; ++i)
    {
        start(1);
        PINCTRL(0) = 2u << 26 | 2u << 20 | 4;
        PINCTRL(1) = 8u << 20;
        load(0, 3);
        run(0, i ? MOV_PINS_X : SET_PINS(3));
        run(0, i ? SET_PINS(3) : MOV_PINS_X);
        load(1, 0);
        r->two_writes[i] = other(MOV_PINS_X, &PADOUT);
    }

    start(1);
    EXECCTRL(0) = WRAP | STICKY | INLINE_EN;
    load(0, 1u << 31 | 5);
    run(0, MOV_PINS_X);
    r->inline_off[0] = other(SET_PINS(10), &PADOUT);
    load(0, 3);
    INSTR(0) = MOV_PINS_X;
    r->inline_off[1] = both_reads(&PADOUT);
    r->inline_off[2] = other(SET_PINS(9), &PADOUT);
    start(1);
    EXECCTRL(0) = WRAP | STICKY | INLINE_EN;
    load(0, 3);
    run(0, SET_PINS(5));
    r->inline_set[0] = other(SET_PINS(10), &PADOUT);
    run(0, MOV_PINS_X);
    r->inline_set[1] = other(SET_PINS(9), &PADOUT);
    start(1);
    EXECCTRL(0) = WRAP | STICKY | INLINE_EN;
    load(0, 1u << 31 | 5);
    run(0, MOV_DIRS_X);
    r->inline_dirs[0] = other(SET_DIRS(10), &PADOE);
    load(0, 3);
    run(0, MOV_DIRS_X);
    r->inline_dirs[1] = other(SET_DIRS(9), &PADOE);

    start(1);
    run(0, SET_PINS(5));
    EXECCTRL(0) = WRAP;
    r->cleared[0] = other(SET_PINS(10), &PADOUT);
    EXECCTRL(0) = WRAP | STICKY;
    r->cleared[1] = both_reads(&PADOUT);
    start(1);
    EXECCTRL(0) = WRAP;
    run(0, SET_PINS(5));
    run(1, SET_PINS(10));
    EXECCTRL(0) = WRAP | STICKY;
    r->set_later[0] = both_reads(&PADOUT);

    start(1);
    run(0, SET_PINS(5));
    PINCTRL(0) = PINS | 8u << 5 | 8;
    r->pinctrl[0] = both_reads(&PADOUT);
    r->pinctrl[1] = other(SET_PINS(0), &PADOUT);

    start(1);
    run(0, SET_PINS(5));
    CTRL = 1u | 1u << 4;
    wait(100);
    r->restart[0] = other(SET_PINS(10), &PADOUT);
    start(1);
    run(0, SET_PINS(5));
    CTRL = 1u | 1u << 8;
    wait(100);
    r->restart[1] = other(SET_PINS(9), &PADOUT);

    start(1);
    run(0, SET_PINS(5));
    CTRL = 0;
    wait(100);
    r->stopped[0] = other(SET_PINS(10), &PADOUT);
    CTRL = 1;
    r->stopped[1] = both_reads(&PADOUT);

    for (uint32_t i = 0; i < 2; ++i)
    {
        start(3);
        EXECCTRL(1) = WRAP | STICKY;
        run(!i, SET_PINS(i ? 5 : 10));
        INSTR(i) = SET_PINS(i ? 10 : 5);
        r->both[i] = both_reads(&PADOUT);
    }
    start(3);
    EXECCTRL(0) = WRAP;
    EXECCTRL(1) = WRAP | STICKY;
    run(1, SET_PINS(10));
    INSTR(0) = SET_PINS(5);
    r->priority[0] = both_reads(&PADOUT);

    start(1);
    PINCTRL(0) = PINS | SIDE_1;
    run(0, SET_PINS(0));
    INSTR(0) = NOP | 1u << 12;
    r->own_side_set[0] = both_reads(&PADOUT);
    INSTR(0) = SET_PINS(0) | 1u << 12;
    r->own_side_set[1] = both_reads(&PADOUT);

    r->same_cycle[0] = values(SET_PINS(10));
    r->same_cycle[1] = values(NOP);

    const uint32_t side = 3u << 11;
    r->own_cycles[0] = own_values(NOP | side, NOP | side);
    r->own_cycles[1] = own_values(NOP | side, NOP);
    r->own_cycles[2] = own_values(SET_PINS(0) | side, SET_PINS(0) | side);
    r->own_cycles[3] = own_values(SET_PINS(0) | side, NOP);

    start(0);
    INSTR_MEM(31) = PULL;
    start(0);
    run(0, JMP(31));
    r->memory[0] = INSTR(0);

    start(1);
    run(0, SET_PINS(5));
    run(1, SET_PINS(10));
    INSTR(0) = SET_X(1);
    r->other_instruction[0] = both_reads(&PADOUT);

    REG(RESETS + SET) = BIT_PIO0;
    r->done = PIO_STICKY_QUESTIONS_DONE;
}
