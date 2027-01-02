/**
 * pio_exec_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define PIO_EXEC_QUESTIONS_DONE 0x600dd00du

// field, number of words, text. The order is the one of the words in struct pio_exec_results.
#define PIO_EXEC_RESULTS(X)                                                                             \
    X(stalled, 6, "EXEC_STALLED before the word: PULL, PULL [3], MOV EXEC, MOV EXEC [3], OUT EXEC, OUT EXEC [3]") \
    X(pushed, 6, "cycles from the word to the PUSH two instructions later, the same order")             \
    X(completed, 6, "cycles from the word until EXEC_STALLED is 0, the same order")                     \
    X(overhead, 1, "cycles of the loop when there is nothing to wait for")

struct pio_exec_results
{
    uint32_t cpuid;
#define X(name, count, text) uint32_t name[count];
    PIO_EXEC_RESULTS(X)
#undef X
    uint32_t done;
};

void pio_exec_measure(volatile struct pio_exec_results *r);
