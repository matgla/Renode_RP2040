/**
 * pio_questions.h
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define PIO_QUESTIONS_DONE 0x600dd00du
#define PIO_DISTANCES 8

struct pio_results
{
    uint32_t cpuid;
    // Index 0: input synchronizer enabled, 1: bypassed.
    // rise: pin set to 1 and read n + 1 cycles later. Bit n is the value that was read. fall: the same for 0
    uint32_t rise[2];
    uint32_t fall[2];
    uint32_t timeouts; // reads that gave no result, has to be 0
    uint32_t done;
};

void pio_measure(volatile struct pio_results *r);
