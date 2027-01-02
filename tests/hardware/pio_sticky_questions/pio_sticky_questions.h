/**
 * pio_sticky_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define PIO_STICKY_QUESTIONS_DONE 0x600dd00du

// SM0 writes 5 with OUT_STICKY, then SM1 writes 10 to the same pins. A value is PADOUT read at once, and 3000 cycles later in
// bits 16-31. field, number of words, text. The order is the one of the words in struct pio_sticky_results.
#define PIO_STICKY_RESULTS(X) \
    X(disabled, 1, "SM0 is stopped, SET PINS") \
    X(idle, 1, "SM0 runs JMP, SET PINS") \
    X(stalled, 1, "SM0 is stalled by PULL, SET PINS") \
    X(not_sticky, 1, "SM0 runs, OUT_STICKY = 0") \
    X(divider, 2, "SM0 with divider 1000: cycles until its value is back after CLKDIV_RESTART, in two places of the period") \
    X(instructions, 3, "MOV PINS, OUT PINS, side-set") \
    X(dirs, 4, "PADOE: SET, MOV, OUT PINDIRS, side-set with SIDE_PINDIR") \
    X(pins_and_dirs, 2, "SET PINS 5, SET PINDIRS 3, both changed by SM1: PADOUT, PADOE") \
    X(dirs_and_pins, 2, "SET PINDIRS 3, SET PINS 5, both changed by SM1: PADOUT, PADOE") \
    X(two_writes, 2, "SET PINS 3 to GPIO0-1 and OUT PINS 3 to GPIO4-5, cleared by SM1 / the other order") \
    X(inline_off, 3, "INLINE_OUT_EN: write 5 enabled, SM1 writes 10 / not enabled write / SM1 writes 9") \
    X(inline_set, 2, "INLINE_OUT_EN: SET PINS 5, SM1 writes 10 / a not enabled MOV PINS, SM1 writes 9") \
    X(inline_dirs, 2, "INLINE_OUT_EN: MOV PINDIRS 5, SM1 writes 10 / not enabled MOV PINDIRS, SM1 writes 9, PADOE") \
    X(cleared, 2, "OUT_STICKY is cleared, SM1 writes 10 / it is set again") \
    X(set_later, 1, "SET PINS 5 without OUT_STICKY, SM1 writes 10, then OUT_STICKY is set") \
    X(pinctrl, 2, "The base moves to GPIO8 after SET PINS 5 / SM1 writes 0 to GPIO0-3") \
    X(restart, 2, "SM_RESTART of SM0, SM1 writes 10 / CLKDIV_RESTART of SM0, SM1 writes 9") \
    X(stopped, 2, "SM0 is stopped after the write, SM1 writes 10 / SM0 runs again") \
    X(both, 2, "SM0 and SM1 are sticky: SM1 writes 10, SM0 writes 5 / the other order") \
    X(priority, 1, "SM1 is sticky with 10, SM0 is not and writes 5") \
    X(own_side_set, 2, "SM0 writes SET PINS 0, then side-set 1 of GPIO0 / then SET PINS 0 with side-set 1") \
    X(same_cycle, 2, "SM1 writes 10 in every cycle / in every second one. OR of 1 << value of 200 reads") \
    X(own_cycles, 4, "SM0 writes SET PINS 0, side-set 1 of GPIO0 in every cycle / in every second one / SET PINS 0 with side-set 1 in every / second") \
    X(memory, 1, "PULL is written to address 31, the PIO is reset: SMx_INSTR at address 31") \
    X(other_instruction, 1, "SET PINS 5, SM1 writes 10, then SM0 executes SET X")

struct pio_sticky_results
{
    uint32_t cpuid;
#define X(name, count, text) uint32_t name[count];
    PIO_STICKY_RESULTS(X)
#undef X
    uint32_t done;
};

void pio_sticky_measure(volatile struct pio_sticky_results *r);
