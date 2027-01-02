/**
 * spi_questions.c
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures SPI behaviour that the datasheets do not settle: gaps between frames, the receive timeout, SSE cleared in a frame,
// CPSR = 0, idle levels, narrow writes and aliases of DR, the slave mode, and TI/Microwire formats.
// Uses SPI0 on GPIO16-19 with the pads isolated and their outputs disabled, so nothing outside of the chip is driven. Levels are
// read from GPIOx_STATUS, inputs of the slave are set with INOVER. The same file runs on RP2040 and RP2350, with and without the SDK.

#include "spi_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define REG8(address) (*(volatile uint8_t *)(address))

#define CPUID REG(0xe000ed00)
#define SYST_CSR REG(0xe000e010)
#define SYST_RVR REG(0xe000e014)
#define SYST_CVR REG(0xe000e018)

#define CR0 REG(spi + 0x00)
#define CR1 REG(spi + 0x04)
#define DR REG(spi + 0x08)
#define SR REG(spi + 0x0c)
#define CPSR REG(spi + 0x10)
#define RIS REG(spi + 0x18)
#define ICR REG(spi + 0x20)
#define DMACR REG(spi + 0x24)

#define LBM 1u
#define SSE 2u
#define MS 4u
#define SOD 8u
#define SPO 0x40u
#define SPH 0x80u
#define RNE 4u
#define BSY 0x10u

#define XOR 0x1000
#define SET 0x2000
#define CLEAR 0x3000

#define RX_PIN 16
#define CS_PIN 17
#define SCK_PIN 18
#define TX_PIN 19

#define PRESCALE 254u
#define SCR 3u
#define BIT_PERIOD (PRESCALE * (SCR + 1))

static uint32_t is_rp2040, spi, resets, spi_reset, gpio, pads;

static uint32_t now(void)
{
    return 0xffffff - SYST_CVR; // The timer counts down
}

static uint32_t since(uint32_t start)
{
    return (now() - start) & 0xffffff;
}

static void wait(uint32_t cycles)
{
    uint32_t start = now();
    while (since(start) < cycles)
    {
    }
}

static void unreset(uint32_t mask)
{
    REG(resets + CLEAR) = mask;
    while ((REG(resets + 8) & mask) != mask)
    {
    }
}

static uint32_t status(uint32_t pin)
{
    return REG(gpio + 8 * pin);
}

static uint32_t pins(void)
{
    uint32_t cs = status(CS_PIN), sck = status(SCK_PIN), tx = status(TX_PIN);
    return ((cs >> 9) & 1) | ((sck >> 9) & 1) << 1 | ((tx >> 9) & 1) << 2 // OUTTOPAD
        | ((cs >> 13) & 1) << 4 | ((sck >> 13) & 1) << 5 | ((tx >> 13) & 1) << 6; // OETOPAD
}

static void input(uint32_t pin, uint32_t level)
{
    REG(gpio + 8 * pin + 4) = 1 | ((2u | level) << 16); // INOVER
}

static void start(uint32_t cr0, uint32_t cr1)
{
    REG(resets + SET) = spi_reset;
    wait(100);
    unreset(spi_reset);
    for (uint32_t pin = RX_PIN; pin <= TX_PIN; ++pin)
    {
        REG(gpio + 8 * pin + 4) = 1;
    }
    CPSR = PRESCALE;
    CR0 = cr0 | SCR << 8;
    CR1 = cr1;
}

static uint32_t drain(volatile uint32_t *last)
{
    uint32_t count = 0;
    while (SR & RNE)
    {
        uint32_t value = DR;
        if (last)
        {
            *last = value;
        }
        ++count;
    }
    return count;
}

static uint32_t state(void)
{
    uint32_t levels = pins();
    return (levels & 7) | (levels >> 6) << 3 | SR << 4 | RIS << 12;
}

// action is called once, action_time cycles after the end of the last frame
static void trace(volatile struct spi_trace *t, uint32_t cycles, uint32_t action_time, void (*action)(void))
{
    uint32_t begin = now(), last = ~0u, idle_from = 0, idle = 0, time;
    t->count = 0;
    while ((time = since(begin)) < cycles)
    {
        uint32_t value = state();
        if (value != last && t->count < SPI_TRACE_LENGTH)
        {
            t->change[t->count].time = time;
            t->change[t->count].state = value;
            t->count = t->count + 1;
            last = value;
        }
        if (!idle && !(value & (BSY << 4)))
        {
            idle = 1;
            idle_from = time;
        }
        if (idle && action && time - idle_from >= action_time)
        {
            action();
            action = 0;
        }
    }
}

static void trace_frames(volatile struct spi_trace *t, uint32_t cr0, uint32_t frames)
{
    start(cr0, LBM);
    for (uint32_t i = 0; i < frames; ++i)
    {
        DR = i & 1 ? 0x5 : 0xa;
    }
    CR1 = LBM | SSE;
    trace(t, 70 * BIT_PERIOD, 0, 0);
}

// TI and Microwire master with RX forced high. The trace shows the control/sync and data
// phases without driving anything outside of the chip; drain reads the received words.
static uint32_t format_frames(uint32_t cr0, uint32_t frames, volatile struct spi_trace *t, uint32_t *last)
{
    if (last)
    {
        *last = ~0u;
    }
    start(cr0, 0);
    input(RX_PIN, 1);
    for (uint32_t i = 0; i < frames; ++i)
    {
        DR = i & 1 ? 0x5 : 0xa;
    }
    CR1 = SSE;
    trace(t, 100 * BIT_PERIOD, 0, 0);
    return drain(last);
}

static void read_word(void)
{
    (void)DR;
}

static void clear_timeout(void)
{
    ICR = 2;
}

static void write_cr0(void)
{
    CR0 = CR0;
}

static uint32_t loopback(uint32_t cr0, uint32_t value)
{
    uint32_t received = 0xffffffff;
    start(cr0, LBM | SSE);
    DR = value;
    wait(40 * BIT_PERIOD);
    drain(&received);
    return received;
}

static uint32_t busy_time(uint32_t prescale)
{
    start(15, LBM);
    CPSR = prescale;
    for (uint32_t i = 0; i < 8; ++i)
    {
        DR = i;
    }
    uint32_t begin = now();
    CR1 = LBM | SSE;
    while (SR & BSY)
    {
    }
    return since(begin);
}

static void two_words(void)
{
    start(7, LBM | SSE);
    DR = 0x11;
    DR = 0x22;
    wait(40 * BIT_PERIOD);
}

static uint32_t overrun(void)
{
    start(3, LBM | SSE);
    for (uint32_t i = 0; i < 9; ++i)
    {
        while (!(SR & 2))
        {
        }
        DR = i;
    }
    wait(80 * BIT_PERIOD);
    return RIS;
}

// The master of the slave. Returns the bits sampled from TX
static uint32_t clock_bits(uint32_t value, uint32_t bits, uint32_t phase)
{
    uint32_t received = 0;
    for (uint32_t i = 0; i < bits; ++i)
    {
        uint32_t bit = (value >> (7 - i)) & 1;
        if (phase)
        {
            input(SCK_PIN, 1);
        }
        input(RX_PIN, bit);
        wait(BIT_PERIOD / 2);
        received = received << 1 | ((status(TX_PIN) >> 9) & 1);
        input(SCK_PIN, !phase);
        wait(BIT_PERIOD / 2);
        if (!phase)
        {
            input(SCK_PIN, 0);
        }
    }
    return received;
}

static void select_slave(uint32_t selected)
{
    input(CS_PIN, !selected);
    wait(BIT_PERIOD);
}

static void slave(uint32_t cr0)
{
    start(cr0 | 7, 0);
    input(SCK_PIN, 0);
    input(RX_PIN, 0);
    select_slave(0);
    CR1 = MS;
    CR1 = MS | SSE;
    wait(BIT_PERIOD);
}

static void slave_frames(uint32_t phase, uint32_t held, volatile uint32_t *result)
{
    uint32_t sent;
    slave(phase ? SPH : 0);
    DR = 0x96;
    DR = 0x69;
    wait(BIT_PERIOD);
    select_slave(1);
    sent = clock_bits(0xa5, 8, phase) << 8;
    if (!held)
    {
        wait(BIT_PERIOD);
        select_slave(0);
        select_slave(1);
    }
    sent |= clock_bits(0x3c, 8, phase);
    wait(BIT_PERIOD);
    select_slave(0);
    result[1] = result[2] = 0xffffffff;
    result[0] = 0;
    while (SR & RNE)
    {
        uint32_t value = DR;
        if (result[0] < 2)
        {
            result[1 + result[0]] = value;
        }
        result[0] = result[0] + 1;
    }
    result[3] = sent;
}

// Is a word taken from the TX FIFO when CSn goes low, before the first clock?
static void slave_pick(uint32_t phase, volatile uint32_t *result)
{
    for (uint32_t bits = 0; bits <= 4; bits += 4)
    {
        slave(phase ? SPH : 0);
        DR = 0x96;
        DR = 0x69;
        for (uint32_t i = 0; i < 6; ++i)
        {
            DR = 0;
        }
        wait(BIT_PERIOD);
        uint32_t full = SR;
        select_slave(1);
        uint32_t low = SR;
        clock_bits(0, bits, phase);
        select_slave(0);
        uint32_t high = SR;
        select_slave(1);
        uint32_t sent = clock_bits(0xa5, 8, phase);
        wait(BIT_PERIOD);
        if (bits)
        {
            result[5] = sent;
        }
        else
        {
            result[0] = full;
            result[1] = low;
            result[2] = high;
            result[3] = sent;
            result[4] = SR;
        }
        select_slave(0);
    }
}

// A TI slave sees one FSS/SCK pulse before the data bits. clock_bits with phase = 1
// drives the data phase: RX is changed before the rising edge and TX is sampled after it.
static uint32_t ti_slave(uint32_t cr0, int write_tx, volatile uint32_t *idle, volatile uint32_t *oe,
                         volatile uint32_t *rx_count, volatile uint32_t *rx)
{
    *rx = ~0u;
    start(cr0, 0);
    input(SCK_PIN, 0);
    input(RX_PIN, 0);
    input(CS_PIN, 0);
    CR1 = MS;
    CR1 = MS | SSE;
    wait(BIT_PERIOD);
    *idle = pins();
    if (write_tx)
    {
        DR = 0x96;
    }
    wait(BIT_PERIOD);
    input(CS_PIN, 1);
    input(SCK_PIN, 1);
    wait(BIT_PERIOD / 2);
    input(SCK_PIN, 0);
    wait(BIT_PERIOD / 2);
    input(CS_PIN, 0);
    wait(BIT_PERIOD / 2);
    *oe = pins();
    uint32_t sent = clock_bits(0xa5, 8, 1);
    wait(BIT_PERIOD);
    *rx_count = drain(rx);
    return sent;
}

static uint32_t tx_state(void)
{
    uint32_t value = pins();
    return ((value >> 2) & 1) | ((value >> 6) & 1) << 1;
}

// TX of a TI slave around the last bit, one hex digit for each step. With frames = 2 the FSS
// pulse of the next frame is high during the last bit, as the master sends it.
static uint32_t ti_slave_last_bit(uint32_t first, uint32_t second, uint32_t frames)
{
    start(7 | 1u << 4, 0);
    input(SCK_PIN, 0);
    input(RX_PIN, 0);
    input(CS_PIN, 0);
    CR1 = MS;
    CR1 = MS | SSE;
    wait(BIT_PERIOD);
    DR = first;
    if (frames == 2)
    {
        DR = second;
    }
    wait(BIT_PERIOD);
    input(CS_PIN, 1);
    input(SCK_PIN, 1);
    wait(BIT_PERIOD / 2);
    input(SCK_PIN, 0);
    wait(BIT_PERIOD / 2);
    input(CS_PIN, 0);
    (void)clock_bits(0, 7, 1);
    input(CS_PIN, frames == 2);
    input(SCK_PIN, 1);
    wait(BIT_PERIOD / 2);
    uint32_t result = tx_state() << 12;
    input(SCK_PIN, 0);
    wait(BIT_PERIOD / 2);
    result |= tx_state() << 8;
    if (frames == 2)
    {
        input(CS_PIN, 0);
        input(SCK_PIN, 1);
        wait(BIT_PERIOD / 2);
        result |= tx_state() << 4;
        input(SCK_PIN, 0);
        wait(BIT_PERIOD / 2);
        result |= tx_state();
    }
    else
    {
        wait(BIT_PERIOD);
        result |= tx_state() << 4;
    }
    return result;
}

// Microwire slave: receive 8 control bits, insert one wait clock, then send the TX word.
static uint32_t mwire_slave(uint32_t cr0, volatile uint32_t *control_oe, volatile uint32_t *data_oe,
                            volatile uint32_t *rx_count, volatile uint32_t *rx)
{
    *rx = ~0u;
    start(cr0, 0);
    input(SCK_PIN, 0);
    input(RX_PIN, 0);
    input(CS_PIN, 1);
    CR1 = MS;
    CR1 = MS | SSE;
    wait(BIT_PERIOD);
    DR = 0x96;
    wait(BIT_PERIOD);
    select_slave(1);
    // Control RX is sampled on the rising edge, so phase = 0 changes it before that edge.
    // During data, phase = 1 samples TX after the rising edge that the slave uses to drive it.
    (void)clock_bits(0xa5, 8, 0);
    *control_oe = pins();
    input(SCK_PIN, 1);
    wait(BIT_PERIOD / 2);
    input(SCK_PIN, 0);
    wait(BIT_PERIOD / 2);
    *data_oe = pins();
    uint32_t sent = clock_bits(0, 8, 1);
    wait(BIT_PERIOD);
    select_slave(0);
    *rx_count = drain(rx);
    return sent;
}

void spi_measure(volatile struct spi_results *r)
{
    r->done = 0;
    r->cpuid = CPUID;
    is_rp2040 = ((CPUID >> 4) & 0xfff) == 0xc60;
    spi = is_rp2040 ? 0x4003c000 : 0x40080000;
    resets = is_rp2040 ? 0x4000c000 : 0x40020000;
    spi_reset = is_rp2040 ? 1u << 16 : 1u << 18;
    gpio = is_rp2040 ? 0x40014000 : 0x40028000;
    pads = is_rp2040 ? 0x4001c000 : 0x40038000;
    r->bit_period = BIT_PERIOD;

    SYST_RVR = 0xffffff;
    SYST_CVR = 0;
    SYST_CSR = 5;
    REG((is_rp2040 ? 0x40008048 : 0x40010048)) = 0x800; // clk_peri from clk_sys
    unreset(is_rp2040 ? 1u << 5 | 1u << 8 : 1u << 6 | 1u << 9);
    for (uint32_t pin = RX_PIN; pin <= TX_PIN; ++pin)
    {
        REG(pads + 4 + 4 * pin) = is_rp2040 ? 0xc0 : 0x1c0; // ISO, OD, IE
    }

    REG(resets + SET) = spi_reset;
    wait(100);
    unreset(spi_reset);
    r->reset_cr0 = CR0;
    r->reset_cpsr = CPSR;
    r->reset_sr_ris = SR | RIS << 8;
    CR0 = 0;
    r->cr0_dss = CR0;
    CPSR = 0xff;
    r->cpsr_odd = CPSR;
    DMACR = 0xffffffff;
    r->dmacr = DMACR;

    start(7, 0);
    wait(BIT_PERIOD);
    r->idle_reset = pins();
    CR1 = SSE;
    wait(4 * BIT_PERIOD);
    r->idle_sse = pins();
    start(7 | SPO, 0);
    wait(4 * BIT_PERIOD);
    r->idle_spo_off = pins();
    CR1 = SSE;
    wait(4 * BIT_PERIOD);
    r->idle_spo_on = pins();

    start(7, LBM);
    DR = 0xa5;
    r->off_sr = SR;
    wait(100 * BIT_PERIOD);
    r->off_later_sr = SR;
    CR1 = LBM | SSE;
    wait(100 * BIT_PERIOD);
    r->off_on_sr = SR;

    start(7, LBM);
    CPSR = 0;
    CR1 = LBM | SSE;
    DR = 0xa5;
    wait(1u << 20);
    r->cpsr0_sr = SR;
    CPSR = PRESCALE;
    wait(100 * BIT_PERIOD);
    r->cpsr0_later_sr = SR;

    r->cpsr0_busy = busy_time(0);
    r->cpsr2_busy = busy_time(2);
    r->cpsr254_busy = busy_time(254);

    start(7, LBM | SSE);
    DR = 0x5a;
    DR = 0x3c;
    DR = 0x96;
    wait(4 * BIT_PERIOD);
    CR1 = LBM;
    wait(100 * BIT_PERIOD);
    r->stop_sr = SR;
    r->stop_last = 0xffffffff;
    r->stop_rx_1 = drain(&r->stop_last);
    CR1 = LBM | SSE;
    wait(100 * BIT_PERIOD);
    r->stop_on_sr = SR;
    r->stop_rx_2 = drain(&r->stop_last);

    start(7, LBM | SSE);
    DR = 0xa5;
    wait(40 * BIT_PERIOD);
    CR1 = LBM;
    wait(BIT_PERIOD);
    r->kept_rx = SR;

    start(15, LBM | SSE);
    REG8(spi + 8) = 0xa5;
    wait(40 * BIT_PERIOD);
    r->byte_low = DR;
    REG8(spi + 9) = 0xa5;
    wait(40 * BIT_PERIOD);
    r->byte_high = DR;
    r->high_bits = loopback(7, 0xff3c);
    start(15, LBM | SSE);
    DR = 0x1234;
    wait(40 * BIT_PERIOD);
    r->byte_read = REG8(spi + 9);
    r->byte_read_sr = SR;

    // SSE = 0: a word written by an alias is not sent, only RX is counted
    two_words();
    CR1 = LBM;
    REG(spi + 8 + SET) = 0;
    r->alias_set = drain(0);
    two_words();
    CR1 = LBM;
    REG(spi + 8 + XOR) = 0;
    r->alias_xor = drain(0);
    two_words();
    CR1 = LBM;
    REG(spi + 8 + CLEAR) = 0;
    r->alias_clear = drain(0);
    two_words();
    (void)REG(spi + 8 + SET);
    r->alias_read = drain(0);

    r->over_ris = overrun();
    REG(spi + 0x20 + SET) = 1;
    r->over_set = RIS;
    overrun();
    REG(spi + 0x20 + XOR) = 1;
    r->over_xor = RIS;
    overrun();
    REG(spi + 0x20 + CLEAR) = 1;
    r->over_clear = RIS;
    overrun();
    ICR = 1;
    r->over_write = RIS;

    slave(SPH);
    r->slave_oe_high = pins();
    select_slave(1);
    r->slave_oe_low = pins();
    CR1 = MS;
    CR1 = MS | SOD;
    CR1 = MS | SOD | SSE;
    wait(BIT_PERIOD);
    r->slave_oe_sod = pins();
    slave_frames(0, 1, &r->slave0_held);
    slave_frames(0, 0, &r->slave0_pulsed);
    slave_frames(1, 1, &r->slave1_held);
    slave(SPH);
    DR = 0x96;
    wait(BIT_PERIOD);
    select_slave(1);
    r->slave_empty_tx = clock_bits(0xa5, 8, 1);
    r->slave_empty_next = clock_bits(0x3c, 8, 1);
    slave(SPH);
    select_slave(1);
    clock_bits(0xf0, 4, 1);
    select_slave(0);
    r->slave_cut = drain(0);
    select_slave(1);
    clock_bits(0xa5, 8, 1);
    wait(BIT_PERIOD);
    select_slave(0);
    r->slave_cut_value = 0xffffffff;
    r->slave_cut_next = drain(&r->slave_cut_value);
    slave_pick(0, &r->pick0_full);
    slave_pick(1, &r->pick1_full);

    {
        uint32_t rx, count, idle, oe;
        r->ti_slave_sent = ti_slave(7 | 1u << 4, 1, &idle, &oe, &count, &rx);
        r->ti_slave_idle = idle;
        r->ti_slave_oe = oe;
        r->ti_slave_rx_count = count;
        r->ti_slave_rx = rx;
        uint32_t empty_sent = ti_slave(7 | 1u << 4, 0, &idle, &oe, &count, &rx);
        r->ti_slave_empty_sent = empty_sent;
        r->mwire_slave_sent = mwire_slave(7 | 2u << 4, &r->mwire_slave_control_oe,
                                          &r->mwire_slave_data_oe, &r->mwire_slave_rx_count,
                                          &r->mwire_slave_rx);
        r->ti_slave_end = ti_slave_last_bit(0x01, 0, 1);
        r->ti_slave_back10 = ti_slave_last_bit(0x01, 0x00, 2);
        r->ti_slave_back01 = ti_slave_last_bit(0x00, 0x80, 2);
    }

    trace_frames(&r->trace[0], 3, 1);
    trace_frames(&r->trace[1], 3 | SPH, 1);
    trace_frames(&r->trace[2], 3 | SPO, 1);
    trace_frames(&r->trace[3], 3 | SPO | SPH, 1);
    trace_frames(&r->trace[4], 3, 3);
    trace_frames(&r->trace[5], 3 | SPH, 3);

    start(3 | 4u << 8, LBM); // SCR = 7
    DR = 0xa;
    CR1 = LBM | SSE;
    trace(&r->trace[6], 140 * BIT_PERIOD, 0, 0);

    start(3, LBM | SSE);
    DR = 0xa;
    DR = 0x5;
    DR = 0xa;
    trace(&r->trace[7], 100 * BIT_PERIOD, 16 * BIT_PERIOD, read_word);
    trace(&r->trace[8], 80 * BIT_PERIOD, 0, read_word);
    trace(&r->trace[9], 80 * BIT_PERIOD, 0, clear_timeout);

    start(3, LBM | SSE);
    DR = 0xa;
    trace(&r->trace[10], 80 * BIT_PERIOD, 6 * BIT_PERIOD, write_cr0);

    start(7, LBM);
    DR = 0xa5;
    CR1 = LBM | SSE;
    trace(&r->trace[11], 70 * BIT_PERIOD, 0, 0);

    for (uint32_t i = 0; i < 2; ++i)
    {
        start(3, LBM | SSE);
        DR = 0xa;
        trace(&r->trace[12 + i], 90 * BIT_PERIOD, (i ? 16 : 40) * BIT_PERIOD, read_word);
    }

    uint32_t last = ~0u;
    r->ti_rx_count = format_frames(7 | 1u << 4, 1, &r->trace[14], &last);
    r->ti_rx = last;
    (void)format_frames(7 | 1u << 4 | SPO, 1, &r->trace[15], &last);
    (void)format_frames(7 | 1u << 4 | SPH, 1, &r->trace[16], &last);
    r->ti_rx_phase_count = format_frames(7 | 1u << 4 | SPO | SPH, 1, &r->trace[17], &last);
    r->ti_rx_phase = last;
    (void)format_frames(7 | 1u << 4, 3, &r->trace[18], &last);
    (void)format_frames(7 | 1u << 4 | SPO | SPH, 3, &r->trace[19], &last);
    r->mwire_rx_count = format_frames(7 | 2u << 4, 1, &r->trace[20], &last);
    r->mwire_rx = last;
    r->mwire_back_rx_count = format_frames(7 | 2u << 4, 3, &r->trace[21], &last);
    r->mwire_rx16_count = format_frames(15 | 2u << 4, 1, &r->trace[22], &last);
    r->mwire_rx16 = last;
    (void)format_frames(7 | 2u << 4 | SPO | SPH, 1, &r->trace[23], &last);
    (void)format_frames(7 | 1u << 4, 2, &r->trace[24], &last);

    REG(resets + SET) = spi_reset;
    r->done = SPI_QUESTIONS_DONE;
}
