/**
 * sio_questions.h
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define SIO_QUESTIONS_DONE 0x600dd00du
#define FIFO_CASES 14
#define DIV_CASES 14

struct fifo_case
{
    uint32_t flag;      // flag set before the write, WOF (4) or ROE (8)
    uint32_t value;     // value written to FIFO_ST
    uint32_t before[2]; // two reads of FIFO_ST before the write, a read must not clear flags
    uint32_t after;     // FIFO_ST after the write
};

struct div_case
{
    uint32_t is_signed;
    uint32_t dividend;
    uint32_t divisor;
    uint32_t quotient;
    uint32_t remainder;
};

struct sio_results
{
    uint32_t cpuid;
    uint32_t fifo_depth;
    struct fifo_case fifo[FIFO_CASES];
    uint32_t div_count; // 0 on a chip without the SIO divider
    struct div_case div[DIV_CASES];
    uint32_t done;
};

void sio_measure(volatile struct sio_results *r);
