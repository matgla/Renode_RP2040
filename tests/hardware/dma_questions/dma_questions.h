/**
 * dma_questions.h
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define DMA_QUESTIONS_DONE 0x600dd00du
#define DMA_FLAGS 4
#define DMA_WRITES 10

struct dma_case
{
    uint32_t before; // register with the flag set
    uint32_t after;  // register after the write
};

struct dma_results
{
    uint32_t done;
    uint32_t cpuid;
    struct dma_case cases[DMA_FLAGS][DMA_WRITES];
};

extern const char *const dma_flag_names[DMA_FLAGS];
extern const char *const dma_write_names[DMA_WRITES];

void dma_measure(volatile struct dma_results *r);
