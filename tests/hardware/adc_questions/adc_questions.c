/**
 * adc_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures ADC behaviour that the datasheets do not settle: READY, DIV below 96 and with a fraction, EN and START_MANY cleared in
// a conversion, AINSEL with RROBIN, thresholds, DREQ, and the aliases of FCS and FIFO.
// clk_sys and clk_adc run from XOSC, clk_adc is divided, so the times found by polling are exact to about one cycle of clk_adc.
// No pin is driven. The same file runs on RP2040 and RP2350, with and without the SDK (with it the UART is set up again later).

#include "adc_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define REG8(address) (*(volatile uint8_t *)(address))

#define CPUID REG(0xe000ed00)
#define SYST_CSR REG(0xe000e010)
#define SYST_RVR REG(0xe000e014)
#define SYST_CVR REG(0xe000e018)

#define CS REG(adc + 0x00)
#define RESULT REG(adc + 0x04)
#define FCS REG(adc + 0x08)
#define FIFO REG(adc + 0x0c)
#define DIV REG(adc + 0x10)
#define INTR REG(adc + 0x14)
#define INTE REG(adc + 0x18)
#define INTF REG(adc + 0x1c)
#define INTS REG(adc + 0x20)

#define XOR 0x1000
#define SET 0x2000
#define CLEAR 0x3000

#define EN 1u
#define TS_EN 2u
#define ONCE 4u
#define MANY 8u
#define READY 0x100u
#define AINSEL(x) ((uint32_t)(x) << 12)
#define RROBIN(x) ((uint32_t)(x) << 16)

#define F_EN 1u
#define F_SHIFT 2u
#define F_DREQ 8u
#define F_UNDER 0x400u
#define F_LEVEL(x) (((x) >> 16) & 0xf)
#define THRESH(x) ((uint32_t)(x) << 24)

#define DMA 0x50000000u

static uint32_t is_rp2040, adc, resets, ratio, temperature;
static uint32_t buffer;

static uint32_t now(void)
{
    return 0xffffff - SYST_CVR; // The timer counts down
}

static uint32_t since(uint32_t start)
{
    return (now() - start) & 0xffffff;
}

static void until(uint32_t start, uint32_t adc_cycles)
{
    while (since(start) < adc_cycles * ratio)
    {
    }
}

static void wait(uint32_t adc_cycles)
{
    until(now(), adc_cycles);
}

static void unreset(uint32_t mask)
{
    REG(resets + CLEAR) = mask;
    while ((REG(resets + 8) & mask) != mask)
    {
    }
}

static void reset_adc(void)
{
    REG(resets + SET) = 1;
    wait(4);
    unreset(1);
}

static uint32_t ready_time(uint32_t start)
{
    while (!(CS & READY))
    {
    }
    return since(start);
}

// The ADC after a reset, enabled and ready. The FIFO is set up before a conversion starts
static void start(uint32_t cs, uint32_t fcs)
{
    REG(resets + SET) = 1u << 2; // A channel of the previous test would take the samples
    reset_adc();
    CS = EN;
    ready_time(0);
    FCS = fcs;
    CS = EN | cs;
}

static uint32_t once(void)
{
    uint32_t begin = now();
    REG(adc + SET) = ONCE;
    return ready_time(begin);
}

// n samples of the temperature sensor in the FIFO
static void samples(uint32_t n, uint32_t fcs)
{
    start(TS_EN | AINSEL(temperature), fcs | F_EN);
    while (n--)
    {
        once();
        wait(4);
    }
}

static uint32_t period(uint32_t div)
{
    uint32_t begin = 0;
    start(0, F_EN);
    DIV = div;
    REG(adc + SET) = MANY;
    for (uint32_t i = 0; i <= 64; ++i)
    {
        while (!(F_LEVEL(FCS)))
        {
        }
        if (i == 0)
        {
            begin = now();
        }
        else if (i == 64)
        {
            begin = since(begin);
        }
        (void)FIFO;
    }
    return begin;
}

static uint32_t sample_time(uint32_t begin)
{
    while (!(F_LEVEL(FCS)))
    {
    }
    return since(begin);
}

static uint32_t many_after(uint32_t delay)
{
    start(0, F_EN);
    uint32_t begin = now();
    DIV = 999u << 8;
    until(begin, delay);
    begin = now();
    REG(adc + SET) = MANY;
    return sample_time(begin);
}

static uint32_t next_input(uint32_t mask, uint32_t input)
{
    start(RROBIN(mask) | AINSEL(input), 0);
    once();
    wait(4);
    return CS;
}

static uint32_t convert(uint32_t cs)
{
    start(cs, 0);
    wait(200);
    once();
    return RESULT;
}

static uint32_t interrupt(void)
{
    const uint32_t irq = is_rp2040 ? 22 : 35;
    const uint32_t address = 4 * (irq / 32), bit = 1u << (irq % 32);
    REG(0xe000e280 + address) = bit; // An active level becomes pending again
    wait(4);
    return INTS | (REG(0xe000e200 + address) & bit ? 0x10 : 0);
}

static uint32_t dma(uint32_t words)
{
    // EN, 32-bit, one destination, CHAIN_TO itself
    const uint32_t ctrl = is_rp2040 ? 0x9u | 36u << 15 : 0x9u | 48u << 17;
    REG(resets + SET) = 1u << 2;
    wait(4);
    unreset(1u << 2);
    REG(DMA + 0x00) = adc + 0x0c;
    REG(DMA + 0x04) = (uint32_t)&buffer;
    REG(DMA + 0x08) = words;
    REG(DMA + 0x0c) = ctrl;
    wait(100);
    uint32_t left = REG(DMA + 0x08) & 0xfffffff;
    return left;
}

static uint32_t moved(uint32_t words)
{
    return (words - (REG(DMA + 0x08) & 0xfffffff)) | F_LEVEL(FCS) << 8;
}

static uint32_t alias(uint32_t offset, uint32_t value)
{
    start(0, F_EN);
    (void)FIFO;
    REG(adc + 8 + offset) = value;
    return FCS;
}

// Reads a register once, delay cycles of clk_sys after START_ONCE. Polling would be slower: every access waits for clk_adc.
// Returns the first delay with (value & mask) == expected
static uint32_t scan(uint32_t offset, uint32_t mask, uint32_t expected, uint32_t from, uint32_t cs)
{
    for (uint32_t delay = from * ratio; delay < 200 * ratio; delay += 5)
    {
        start(cs, F_EN);
        uint32_t begin = now();
        REG(adc + SET) = ONCE;
        while (since(begin) < delay)
        {
        }
        uint32_t value = REG(adc + offset);
        if ((value & mask) == expected)
        {
            return delay;
        }
    }
    return 0xffffff;
}

static void set_ratio(uint32_t value)
{
    const uint32_t clk_adc = is_rp2040 ? 0x40008060 : 0x4001006c;
    ratio = value;
    REG(clk_adc) = 0;
    for (volatile int i = 0; i < 100; ++i)
    {
    }
    REG(clk_adc + 4) = ratio << (is_rp2040 ? 8 : 16);
    REG(clk_adc) = 0x860; // XOSC, ENABLE
    for (volatile int i = 0; i < 100; ++i)
    {
    }
}

static void trace(volatile struct adc_trace *t, uint32_t cs, uint32_t div, uint32_t cycles)
{
    uint32_t last = ~0u, time;
    start(cs, F_EN);
    DIV = div;
    t->count = 0;
    uint32_t begin = now();
    REG(adc + SET) = MANY;
    while ((time = since(begin)) < cycles * ratio && t->count < ADC_TRACE_LENGTH)
    {
        uint32_t value = CS;
        value = ((value >> 8) & 1) | ((value >> 12) & 0xf) << 4 | F_LEVEL(FCS) << 8;
        if (value != last)
        {
            t->change[t->count].time = time;
            t->change[t->count].state = value;
            t->count = t->count + 1;
            last = value;
        }
    }
}

static void clocks(void)
{
    const uint32_t base = is_rp2040 ? 0x40008000 : 0x40010000;
    const uint32_t xosc = is_rp2040 ? 0x40024000 : 0x40048000;
    if (!(REG(xosc + 4) >> 31))
    {
        REG(xosc + 0x0c) = 0xc4;
        REG(xosc) = 0xfabaa0;
        while (!(REG(xosc + 4) >> 31))
        {
        }
    }
    REG(base + 0x3c + CLEAR) = 1; // clk_sys from clk_ref
    while (REG(base + 0x44) != 1)
    {
    }
    REG(base + 0x30) = 2; // clk_ref from XOSC
    while (REG(base + 0x38) != 4)
    {
    }
    set_ratio(is_rp2040 ? 3 : 15);
}

void adc_measure(volatile struct adc_results *r)
{
    uint32_t begin;
    r->done = 0;
    r->cpuid = CPUID;
    is_rp2040 = ((CPUID >> 4) & 0xfff) == 0xc60;
    adc = is_rp2040 ? 0x4004c000 : 0x400a0000;
    resets = is_rp2040 ? 0x4000c000 : 0x40020000;
    clocks();
    r->ratio = ratio;
    SYST_RVR = 0xffffff;
    SYST_CVR = 0;
    SYST_CSR = 5;

    r->package = 1;
    if (!is_rp2040)
    {
        unreset(1u << 21);
        r->package = REG(0x40000004);
    }
    temperature = r->package & 1 ? 4 : 8;

    reset_adc();
    r->reset_cs = CS;
    r->reset_fcs = FCS;
    r->reset_intr = INTR;
    CS = 0xfffff000;
    r->all_cs = CS;
    reset_adc();
    begin = now();
    CS = EN;
    r->en_time = ready_time(begin);

    REG(adc + SET) = ONCE;
    r->once_cs = CS;
    ready_time(0);
    r->once_time = once();
    r->once_time_2 = once();
    DIV = 999u << 8;
    r->once_time_div = once();

    r->p_0 = period(0);
    r->p_frac = period(128);
    r->p_1 = period(1 << 8);
    r->p_50 = period(50 << 8);
    r->p_50_5 = period(50 << 8 | 128);
    r->p_94 = period(94 << 8);
    r->p_95 = period(95 << 8);
    r->p_95_5 = period(95 << 8 | 128);
    r->p_96 = period(96 << 8);
    r->p_97 = period(97 << 8);
    r->p_100 = period(100 << 8);
    r->p_200 = period(200 << 8);
    r->p_200_5 = period(200 << 8 | 128);
    r->p_200_25 = period(200 << 8 | 64);

    r->many_300 = many_after(300);
    r->many_700 = many_after(700);
    (void)FIFO;
    wait(500);
    begin = now();
    DIV = 999u << 8;
    r->many_div = sample_time(begin);
    start(0, F_EN);
    DIV = 999u << 8;
    begin = now();
    REG(adc + SET) = MANY;
    until(begin, 500);
    r->between_cs = CS;

    start(0, F_EN);
    begin = now();
    REG(adc + SET) = ONCE;
    until(begin, 40);
    REG(adc + CLEAR) = EN;
    r->en0_cs = CS;
    wait(200);
    r->en0_later = CS;
    r->en0_level = FCS;
    REG(adc + SET) = EN;
    wait(200);
    r->en0_on_cs = CS;
    r->en0_on_level = FCS;

    start(0, F_EN);
    begin = now();
    REG(adc + SET) = MANY;
    until(begin, 40);
    REG(adc + CLEAR) = EN;
    wait(400);
    r->many0_level = FCS;
    r->many0_cs = CS;
    REG(adc + SET) = EN;
    wait(150);
    r->many0_on = FCS;

    reset_adc();
    FCS = F_EN;
    CS = ONCE;
    r->off_once_cs = CS;
    wait(200);
    r->off_once_later = CS;
    REG(adc + SET) = EN;
    wait(200);
    r->off_once_on = CS;
    r->off_once_level = FCS;

    reset_adc();
    FCS = F_EN;
    CS = EN | ONCE;
    wait(300);
    r->same_cs = CS;
    r->same_level = FCS;

    start(0, F_EN);
    begin = now();
    REG(adc + SET) = ONCE;
    until(begin, 50);
    REG(adc + SET) = ONCE;
    r->twice_time = ready_time(begin);
    wait(300);
    r->twice_level = FCS;

    start(0, F_EN);
    begin = now();
    REG(adc + SET) = MANY;
    until(begin, 40);
    REG(adc + CLEAR) = MANY;
    r->stop_cs = CS;
    r->stop_time = ready_time(begin);
    wait(300);
    r->stop_level = FCS;

    start(RROBIN(6), 0);
    REG(adc + SET) = ONCE;
    r->rr_once_before = CS;
    wait(200);
    r->rr_once_after = CS;
    r->rr_next_3 = next_input(6, 3);
    r->rr_next_2 = next_input(6, 2);
    r->rr_next_15 = next_input(6, is_rp2040 ? 7 : 15);
    r->rr_single = next_input(2, 1);

    for (uint32_t i = 0; i < 16; ++i)
    {
        (&r->in_0)[i] = is_rp2040 && i > 7 ? 0xffffffff : convert(TS_EN | AINSEL(i));
    }
    r->ts_off = convert(AINSEL(temperature));
    start(TS_EN | AINSEL(temperature), 0);
    wait(200);
    begin = now();
    REG(adc + SET) = ONCE;
    until(begin, 40);
    CS = EN | TS_EN | AINSEL(is_rp2040 ? 7 : 9);
    ready_time(0);
    r->late_ainsel = RESULT;

    start(0, F_EN);
    r->thresh0 = INTR;
    samples(8, THRESH(8));
    r->thresh8 = INTR;
    FCS = F_EN | THRESH(9);
    r->thresh9 = INTR;
    samples(8, THRESH(1));
    r->irq_none = interrupt();
    INTE = 1;
    r->irq_inte = interrupt();
    while (F_LEVEL(FCS))
    {
        (void)FIFO;
    }
    r->irq_empty = interrupt();
    INTE = 0;
    INTF = 1;
    r->irq_force = interrupt();
    INTF = 0;
    interrupt();
    samples(9, 0);
    r->over_fcs = FCS;
    while (F_LEVEL(FCS))
    {
        r->under_last = FIFO;
    }
    r->under_value = FIFO;
    r->under_fcs = FCS;
    samples(3, 0);
    FCS = 0;
    r->off_fcs = FCS;
    (void)FIFO;
    r->off_read = FCS;
    samples(2, 0);
    r->shift_plain = FIFO;
    FCS = F_EN | F_SHIFT;
    r->shift_late = FIFO;
    samples(1, F_SHIFT);
    r->shift_on = FIFO;
    samples(3, 0);
    FIFO = 0;
    r->fifo_write = FCS;
    samples(3, 0);
    REG(adc + 0x0c + SET) = 0;
    r->fifo_set = FCS;
    samples(3, 0);
    (void)REG(adc + 0x0c + SET);
    r->fifo_alias = FCS;
    samples(3, 0);
    r->fifo_byte = REG8(adc + 0x0d);
    r->fifo_byte_fcs = FCS;

    samples(4, F_DREQ | THRESH(1));
    r->dma_wait = dma(4);
    samples(4, F_DREQ | THRESH(1));
    FCS = F_DREQ | THRESH(1);
    r->dma_off = dma(4);
    samples(6, F_DREQ | THRESH(4));
    r->dma_thresh = dma(6);
    r->dma_thresh_fcs = FCS;
    samples(0, F_DREQ);
    r->dma_0 = dma(4);
    r->dma_0_fcs = FCS;
    samples(4, THRESH(1));
    r->dma_noreq = dma(4);
    REG(resets + SET) = 1u << 2;

    r->w_zero = alias(0, F_EN);
    r->w_flag = alias(0, F_EN | F_UNDER);
    r->w_set_other = alias(SET, F_SHIFT);
    r->w_xor_other = alias(XOR, F_SHIFT);
    r->w_clear_other = alias(CLEAR, F_SHIFT);
    r->w_set_flag = alias(SET, F_UNDER);
    r->w_xor_flag = alias(XOR, F_UNDER);
    r->w_clear_flag = alias(CLEAR, F_UNDER);
    start(0, F_EN);
    (void)FIFO;
    REG8(adc + 0x0b) = 5;
    r->w_byte = FCS;

    trace(&r->trace[0], RROBIN(6), 0, 450);
    trace(&r->trace[1], RROBIN(6), 199 << 8, 700);
    trace(&r->trace[2], 0, 50 << 8, 450);

    start(0, 0);
    begin = now();
    (void)CS;
    r->read_time = since(begin);
    wait(20);
    begin = now();
    CS = EN;
    (void)REG(resets); // Waits until the write has left the store buffer
    r->write_time = since(begin);
    r->see_start = scan(0, READY, 0, 0, 0);
    r->see_level = scan(8, 0xf0000, 0x10000, 20, 0);
    // The temperature is not below 256 and the result after a reset is 0
    uint32_t delay = 20 * ratio;
    for (; delay < 200 * ratio; delay += 5)
    {
        start(TS_EN | AINSEL(temperature), 0);
        begin = now();
        REG(adc + SET) = ONCE;
        while (since(begin) < delay)
        {
        }
        if (RESULT)
        {
            break;
        }
    }
    r->see_result = delay;
    r->see_ainsel = scan(0, AINSEL(15), AINSEL(1), 20, RROBIN(6));
    r->see_ready = scan(0, READY, READY, 20, 0);

    reset_adc();
    FCS = F_EN;
    DIV = 999u << 8;
    wait(300);
    begin = now();
    CS = EN | MANY;
    r->div_en0 = sample_time(begin);
    start(0, F_EN);
    DIV = 999u << 8;
    CS = EN | MANY;
    wait(300);
    begin = now();
    DIV = 999u << 8;
    r->div_same = sample_time(begin);

    // clk_sys is usually 2.6-3.1 times faster than clk_adc
    const uint32_t first = ratio;
    set_ratio(3);
    for (uint32_t i = 0; i < 6; ++i)
    {
        samples(3 + i, F_DREQ | THRESH(4));
        dma(16);
        wait(1000);
        (&r->dma_few)[i] = moved(16);
    }
    for (uint32_t i = 0; i < 3; ++i)
    {
        samples(0, F_DREQ | THRESH(i == 2 ? 4 : i));
        dma(16);
        wait(1000);
        (&r->dma_empty_0)[i] = moved(16) | (FCS & F_UNDER) << 8;
    }
    for (uint32_t i = 0; i < 13; ++i)
    {
        if (i == 0 || i == 10)
        {
            samples(0, F_DREQ | THRESH(i ? 1 : 4));
            dma(16);
        }
        once();
        wait(1000);
        (&r->dma_step_0)[i] = moved(16);
    }
    start(0, F_EN | F_DREQ | THRESH(1));
    dma(64);
    REG(adc + SET) = MANY;
    wait(64 * 96 + 200);
    r->dma_many_left = 64 - (moved(64) & 0xff);
    r->dma_many_fcs = FCS;
    REG(resets + SET) = 1u << 2;
    set_ratio(first);
    reset_adc();
    r->done = ADC_QUESTIONS_DONE;
}
