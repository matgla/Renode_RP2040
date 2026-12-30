/**
 * sio_questions.c
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures SIO behaviour that the datasheets do not settle:
//   - what clears WOF and ROE in FIFO_ST: a write of any value or only of 1,
//   - RP2040 divider: result of a division by zero and of 0x80000000 / -1.
// Uses only registers, so the same file runs on RP2040 and RP2350, with and without the SDK.

#include "sio_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define CPUID REG(0xe000ed00)
#define FIFO_ST REG(0xd0000050)
#define FIFO_WR REG(0xd0000054)
#define FIFO_RD REG(0xd0000058)
#define DIV_UDIVIDEND REG(0xd0000060)
#define DIV_UDIVISOR REG(0xd0000064)
#define DIV_SDIVIDEND REG(0xd0000068)
#define DIV_SDIVISOR REG(0xd000006c)
#define DIV_QUOTIENT REG(0xd0000070)
#define DIV_REMAINDER REG(0xd0000074)
#define DIV_CSR REG(0xd0000078)

#define ST_VLD 1u
#define ST_RDY 2u
#define ST_WOF 4u
#define ST_ROE 8u

static const uint32_t fifo_values[FIFO_CASES / 2] = {0x0, 0x1, 0x2, 0x4, 0x8, 0x10, 0xfffffff0};

static const uint32_t div_inputs[DIV_CASES][3] = {
    {0, 100, 7}, // control, result is known
    {0, 10, 0},          {0, 0, 0},           {0, 0x80000000, 0},  {0, 0xffffffff, 0},
    {1, (uint32_t)-100, 7}, // control
    {1, 10, 0},          {1, (uint32_t)-10, 0}, {1, 0, 0},
    {1, 0x7fffffff, 0},  {1, 0x80000000, 0},  {1, 0xffffffff, 0},
    {1, 0x80000000, 0xffffffff},
    {0, 0x80000000, 0xffffffff},
};

static void measure_fifo_case(volatile struct fifo_case *c, uint32_t flag, uint32_t value)
{
    FIFO_ST = 0xff;
    if (flag == ST_ROE)
    {
        (void)FIFO_RD; // the FIFO is empty
    }
    else
    {
        FIFO_WR = 0; // the FIFO is full
    }
    c->flag = flag;
    c->value = value;
    c->before[0] = FIFO_ST;
    c->before[1] = FIFO_ST;
    FIFO_ST = value;
    c->after = FIFO_ST;
}

static void measure_fifo(volatile struct sio_results *r)
{
    uint32_t n = FIFO_CASES / 2;

    while (FIFO_ST & ST_VLD)
    {
        (void)FIFO_RD;
    }
    for (uint32_t i = 0; i < n; ++i)
    {
        measure_fifo_case(&r->fifo[i], ST_ROE, fifo_values[i]);
    }

    r->fifo_depth = 0;
    while ((FIFO_ST & ST_RDY) && r->fifo_depth < 64)
    {
        FIFO_WR = 0;
        r->fifo_depth++;
    }
    for (uint32_t i = 0; i < n; ++i)
    {
        measure_fifo_case(&r->fifo[n + i], ST_WOF, fifo_values[i]);
    }
    FIFO_ST = 0xff;
}

static void divide(uint32_t is_signed, uint32_t dividend, uint32_t divisor)
{
    if (is_signed)
    {
        DIV_SDIVIDEND = dividend;
        DIV_SDIVISOR = divisor;
    }
    else
    {
        DIV_UDIVIDEND = dividend;
        DIV_UDIVISOR = divisor;
    }
    // A division takes 8 cycles
    for (volatile int i = 0; i < 16; ++i)
    {
    }
    while (!(DIV_CSR & 1))
    {
    }
}

static void measure_divider(volatile struct sio_results *r)
{
    for (uint32_t i = 0; i < DIV_CASES; ++i)
    {
        // 1000003 / 1000 = 1000 r 3: shows if the previous result stays
        divide(0, 1000003, 1000);
        (void)DIV_REMAINDER;
        (void)DIV_QUOTIENT;

        divide(div_inputs[i][0], div_inputs[i][1], div_inputs[i][2]);
        r->div[i].is_signed = div_inputs[i][0];
        r->div[i].dividend = div_inputs[i][1];
        r->div[i].divisor = div_inputs[i][2];
        r->div[i].remainder = DIV_REMAINDER;
        r->div[i].quotient = DIV_QUOTIENT;
        r->div_count = i + 1;
    }
}

void sio_measure(volatile struct sio_results *r)
{
    // Only RP2040 has the divider. Its cores are Cortex-M0+, those of RP2350 are Cortex-M33
    uint32_t is_rp2040 = ((CPUID >> 4) & 0xfff) == 0xc60;
    // PSM FRCE_OFF, bit PROC1
    uint32_t frce_off = is_rp2040 ? 0x40010004 : 0x40018004;
    uint32_t proc1 = is_rp2040 ? 1u << 16 : 1u << 24;

    r->done = 0;
    r->div_count = 0;
    r->cpuid = CPUID;

    // Core 1 waits in the boot ROM and empties its FIFO, which must stay full here
    REG(frce_off + 0x2000) = proc1;
    // The limit is for Renode, which has no PSM of RP2350
    for (volatile int i = 0; i < 1000 && !(REG(frce_off) & proc1); ++i)
    {
    }
    measure_fifo(r);
    REG(frce_off + 0x3000) = proc1;

    if (is_rp2040)
    {
        measure_divider(r);
    }
    r->done = SIO_QUESTIONS_DONE;
}
