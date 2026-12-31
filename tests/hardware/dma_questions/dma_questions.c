/**
 * dma_questions.c
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures what the XOR, SET and CLEAR aliases do to the write-one-to-clear flags of the DMA:
// INTR, INTS0, READ_ERROR and WRITE_ERROR of a channel.
// Uses only registers, so the same file runs on RP2040 and RP2350, with and without the SDK.

#include "dma_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define XOR 0x1000u
#define SET 0x2000u
#define CLEAR 0x3000u

#define CPUID REG(0xe000ed00)
#define DMA 0x50000000u
#define CH0_READ_ADDR REG(DMA + 0x00)
#define CH0_WRITE_ADDR REG(DMA + 0x04)
#define CH0_TRANS_COUNT REG(DMA + 0x08)
#define CH0_CTRL_TRIG REG(DMA + 0x0c)
#define CH0_AL1_CTRL (DMA + 0x10)
#define INTR (DMA + 0x400)
#define INTE0 REG(DMA + 0x404)
#define INTS0 (DMA + 0x40c)

#define AHB_ERROR (1u << 31)
#define READ_ERROR (1u << 30)
#define WRITE_ERROR (1u << 29)
#define NO_MEMORY 0x30000000u // a bus error on both chips

const char *const dma_flag_names[DMA_FLAGS] = {"INTR", "INTS0", "READ_ERROR", "WRITE_ERROR"};

const char *const dma_write_names[DMA_WRITES] = {
    "write 0",   "write flag", "XOR   flag", "SET   flag",
    "CLEAR flag", "XOR   other", "SET   other", "CLEAR other",
    "write bit 31", "write rest",
};

static uint32_t source, destination;

// One word without a request. Ends with the interrupt flag, or with an error flag
static void run_channel(uint32_t from, uint32_t to, uint32_t ctrl)
{
    // The channel is stopped here. All flags are cleared by plain writes
    REG(CH0_AL1_CTRL) = READ_ERROR | WRITE_ERROR;
    REG(INTR) = 0xffff;
    INTE0 = 1;
    CH0_READ_ADDR = from;
    CH0_WRITE_ADDR = to;
    CH0_TRANS_COUNT = 1;
    CH0_CTRL_TRIG = ctrl;
    for (volatile int i = 0; i < 100; ++i)
    {
    }
}

static void do_write(uint32_t reg, uint32_t kind, uint32_t flag, uint32_t other)
{
    switch (kind)
    {
    case 0: REG(reg) = 0; break;
    case 1: REG(reg) = flag; break;
    case 2: REG(reg + XOR) = flag; break;
    case 3: REG(reg + SET) = flag; break;
    case 4: REG(reg + CLEAR) = flag; break;
    case 5: REG(reg + XOR) = other; break;
    case 6: REG(reg + SET) = other; break;
    case 7: REG(reg + CLEAR) = other; break;
    case 8: REG(reg) = AHB_ERROR; break;
    // The register as it is, only the flag and AHB_ERROR are 0
    case 9: REG(reg) = REG(reg) & ~(flag | AHB_ERROR); break;
    }
}

void dma_measure(volatile struct dma_results *r)
{
    // The cores of RP2040 are Cortex-M0+, those of RP2350 are Cortex-M33
    const uint32_t is_rp2040 = ((CPUID >> 4) & 0xfff) == 0xc60;
    const uint32_t resets = is_rp2040 ? 0x4000c000 : 0x40020000;
    // EN, 32-bit, TREQ_SEL = 0x3f, CHAIN_TO = 0 (none)
    const uint32_t ctrl = is_rp2040 ? 0x1f8009 : 0x7e0009;
    const uint32_t sniff_en = is_rp2040 ? 1u << 23 : 1u << 25;

    const uint32_t regs[DMA_FLAGS] = {INTR, INTS0, CH0_AL1_CTRL, CH0_AL1_CTRL};
    const uint32_t flags[DMA_FLAGS] = {1, 1, READ_ERROR, WRITE_ERROR};
    // Another bit: channel 5, or SNIFF_EN, which does nothing without SNIFF_CTRL
    const uint32_t others[DMA_FLAGS] = {1u << 5, 1u << 5, sniff_en, sniff_en};

    r->done = 0;
    r->cpuid = CPUID;
    REG(resets + SET) = 1u << 2;
    REG(resets + CLEAR) = 1u << 2;
    while (!(REG(resets + 8) & (1u << 2)))
    {
    }

    for (uint32_t f = 0; f < DMA_FLAGS; ++f)
    {
        for (uint32_t w = 0; w < DMA_WRITES; ++w)
        {
            run_channel(f == 2 ? NO_MEMORY : (uint32_t)&source, f == 3 ? NO_MEMORY : (uint32_t)&destination, ctrl);
            r->cases[f][w].before = REG(regs[f]);
            do_write(regs[f], w, flags[f], others[f]);
            r->cases[f][w].after = REG(regs[f]);
        }
    }
    r->done = DMA_QUESTIONS_DONE;
}
