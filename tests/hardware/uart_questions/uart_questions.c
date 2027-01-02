/**
 * uart_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures UART behaviour that the datasheets do not settle, Q1-Q18 of plans/generalization/PLAN_uart.txt.
// Uses UART0 on GPIO16-19 with the outputs of the pads disabled, so nothing outside of the chip is driven. Levels are read from
// GPIOx_STATUS, inputs are set with INOVER. Most cases use the loopback, frames with errors are made by software on RX.
// The same file runs on RP2040 and RP2350, with and without the SDK.

#include "uart_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define REG8(address) (*(volatile uint8_t *)(address))

#define CPUID REG(0xe000ed00)
#define SYST_CSR REG(0xe000e010)
#define SYST_RVR REG(0xe000e014)
#define SYST_CVR REG(0xe000e018)

#define DR REG(uart + 0x00)
#define RSR REG(uart + 0x04)
#define FR REG(uart + 0x18)
#define IBRD REG(uart + 0x24)
#define FBRD REG(uart + 0x28)
#define LCR_H REG(uart + 0x2c)
#define CR REG(uart + 0x30)
#define IFLS REG(uart + 0x34)
#define IMSC REG(uart + 0x38)
#define RIS REG(uart + 0x3c)
#define ICR REG(uart + 0x44)
#define DMACR REG(uart + 0x48)

#define BUSY 0x08u
#define RXFE 0x10u
#define TXFF 0x20u

#define RXRIS 0x10u
#define TXRIS 0x20u
#define RTRIS 0x40u
#define OERIS 0x400u

#define BRK 0x01u
#define PEN 0x02u
#define EPS 0x04u
#define STP2 0x08u
#define FEN 0x10u
#define WLEN8 0x60u
#define SPS 0x80u
#define N81 (WLEN8 | FEN)

#define UARTEN 0x001u
#define LBE 0x080u
#define TXE 0x100u
#define RXE 0x200u
#define RTS 0x800u
#define RTSEN 0x4000u
#define CTSEN 0x8000u
#define RTIM 0x80000000u // Not a bit of CR: start() sets RTIM in IMSC, without it RTRIS is never set
#define ON (UARTEN | TXE | RXE)
#define LOOP (ON | LBE)

#define XOR 0x1000
#define SET 0x2000
#define CLEAR 0x3000

#define TX_PIN 16
#define RX_PIN 17
#define CTS_PIN 18
#define RTS_PIN 19
#define NO_FUNCTION 31u

#define DIVISOR 64u
#define BIT (DIVISOR * 16)

#define DMA 0x50000000
#define DMA_COUNT REG(DMA + 0x08)
#define DMA_CTRL REG(DMA + 0x0c)

static uint32_t is_rp2040, uart, resets, uart_reset, gpio, pads;
static uint32_t dma_buffer[32];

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

static void wait_bits(uint32_t bits)
{
    wait(bits * BIT);
}

static void reset(uint32_t mask)
{
    REG(resets + SET) = mask;
    wait(100);
    REG(resets + CLEAR) = mask;
    while ((REG(resets + 8) & mask) != mask)
    {
    }
}

static uint32_t pins(void)
{
    uint32_t tx = REG(gpio + 8 * TX_PIN), rts = REG(gpio + 8 * RTS_PIN);
    return ((tx >> 9) & 1) | ((tx >> 13) & 1) << 1 | ((rts >> 9) & 1) << 2 | ((rts >> 13) & 1) << 3; // OUTTOPAD, OETOPAD
}

static void input(uint32_t pin, uint32_t level)
{
    REG(gpio + 8 * pin + 4) = 2 | (2u | level) << 16; // INOVER
}

static void select_pins(uint32_t function)
{
    for (uint32_t pin = TX_PIN; pin <= RTS_PIN; ++pin)
    {
        REG(gpio + 8 * pin + 4) = function;
    }
}

// RX idles high, CTS is low (clear to send)
static void start(uint32_t lcr, uint32_t cr)
{
    input(RX_PIN, 1);
    input(CTS_PIN, 0);
    // The DMA first: a request of the UART that is sent before a reset of the DMA is lost
    reset(1u << 2);
    reset(uart_reset);
    IMSC = cr & RTIM ? RTRIS : 0;
    IBRD = DIVISOR;
    FBRD = 0;
    LCR_H = lcr;
    CR = cr & 0xffff;
    ICR = 0x7ff;
}

static uint32_t drain(volatile uint32_t *last)
{
    uint32_t count = 0, overrun = 0;
    while (!(FR & RXFE) && count < 100)
    {
        uint32_t value = DR;
        if (count < 16)
        {
            overrun |= ((value >> 11) & 1) << count;
        }
        if (last)
        {
            *last = value;
        }
        ++count;
    }
    return count | overrun << 16;
}

static uint32_t wait_idle(uint32_t begin)
{
    while ((FR & BUSY) && since(begin) < 2000 * BIT)
    {
    }
    return since(begin);
}

// Sends one character and waits until it is received in the loopback
static void send(uint32_t value)
{
    DR = value;
    wait(12 * BIT);
}

static void send_many(uint32_t count)
{
    for (uint32_t i = 0; i < count; ++i)
    {
        send(i);
    }
}

// --- Traces ---

static uint32_t state(void)
{
    return FR | RIS << 9 | pins() << 20;
}

enum trigger
{
    AT_START,
    AT_RECEIVED, // RXFE = 0
    AT_TIMEOUT,  // RTRIS = 1
};

struct action
{
    enum trigger trigger;
    uint32_t bits; // after the trigger
    void (*run)(void);
};

static void trace(volatile struct uart_trace *t, uint32_t begin, uint32_t bits, struct action first, struct action second)
{
    struct action actions[2] = {first, second};
    uint32_t last = ~0u, time, next = 0, triggered = 0, from = 0;
    t->count = 0;
    while ((time = since(begin)) < bits * BIT)
    {
        uint32_t value = state();
        if (value != last && t->count < UART_TRACE_LENGTH)
        {
            t->change[t->count].time = time;
            t->change[t->count].state = value;
            t->count = t->count + 1;
            last = value;
        }
        if (next < 2 && actions[next].run)
        {
            if (!triggered
                && (actions[next].trigger == AT_START || (actions[next].trigger == AT_RECEIVED && !(value & RXFE))
                    || (actions[next].trigger == AT_TIMEOUT && (value & (RTRIS << 9)))))
            {
                triggered = 1;
                from = actions[next].trigger == AT_START ? 0 : time;
            }
            if (triggered && time - from >= actions[next].bits * BIT)
            {
                actions[next].run();
                ++next;
                triggered = 0;
            }
        }
    }
}

static const struct action none;

static struct action act(enum trigger trigger, uint32_t bits, void (*run)(void))
{
    struct action result = {trigger, bits, run};
    return result;
}

static void trace_send(volatile struct uart_trace *t, uint32_t lcr, uint32_t cr, uint32_t count, uint32_t bits,
                       struct action first, struct action second)
{
    start(lcr, cr);
    uint32_t begin = now();
    for (uint32_t i = 0; i < count; ++i)
    {
        DR = 0x55;
    }
    trace(t, begin, bits, first, second);
}

static void do_read(void) { (void)DR; }
static void do_write(void) { DR = 0x55; }
static void do_icr(void) { ICR = 0x7ff; }
static void do_disable(void) { CR = LOOP & ~UARTEN; }
static void do_txe_off(void) { CR = LOOP & ~TXE; }
static void do_break(void) { LCR_H = N81 | BRK; }
static void do_break_end(void) { LCR_H = N81; }
static void do_timeout_on(void) { IMSC = RTRIS; }
static void do_slow(void)
{
    IBRD = 2 * DIVISOR;
    LCR_H = N81;
}
static void do_rx_high(void) { input(RX_PIN, 1); }
static void do_cts_high(void) { input(CTS_PIN, 1); }
static void do_cts_low(void) { input(CTS_PIN, 0); }

// --- Software transmitter ---

static uint32_t line_time; // start of the present bit

static void line(uint32_t level, uint32_t cycles)
{
    input(RX_PIN, level);
    while (since(line_time) < cycles)
    {
    }
    line_time += cycles;
}

// bits are sent from the lowest one, with the start and stop bits
static void frame_bits(uint32_t bits, uint32_t count)
{
    line_time = now();
    for (uint32_t i = 0; i < count; ++i)
    {
        line((bits >> i) & 1, BIT);
    }
    line(1, 3 * BIT);
}

static void frame(uint32_t value, uint32_t stop)
{
    frame_bits(value << 1 | stop << 9, 10);
}

static void send_break(uint32_t tenths)
{
    line_time = now();
    line(0, tenths * BIT / 10);
    line(1, 3 * BIT);
}

// CR is changed in the 4th data bit
static void frame_with_change(uint32_t value, uint32_t cr)
{
    uint32_t bits = value << 1 | 1u << 9;
    line_time = now();
    for (uint32_t i = 0; i < 10; ++i)
    {
        if (i == 4)
        {
            input(RX_PIN, (bits >> i) & 1);
            wait(BIT / 4);
            CR = cr;
        }
        line((bits >> i) & 1, BIT);
    }
    line(1, 14 * BIT);
}

// --- DMA ---

static uint32_t dma_treq(uint32_t receive)
{
    return (is_rp2040 ? 20 : 28) + receive;
}

static void dma_start(uint32_t from, uint32_t to, uint32_t count, uint32_t receive)
{
    REG(DMA + 0x00) = from;
    REG(DMA + 0x04) = to;
    DMA_COUNT = count;
    DMA_CTRL = dma_treq(receive) << (is_rp2040 ? 15 : 17) | 1; // Bytes, chained to channel 0 (itself), EN
}

static uint32_t dma_moved(uint32_t count)
{
    return count - DMA_COUNT;
}

static uint32_t dma_send(uint32_t lcr, uint32_t cr, uint32_t dmacr)
{
    start(lcr, cr);
    DMACR = dmacr;
    dma_start((uint32_t)dma_buffer, uart, 100, 0);
    wait_bits(20);
    return dma_moved(100);
}

static uint32_t dma_receive(void)
{
    dma_start(uart, (uint32_t)dma_buffer, 100, 1);
    wait_bits(20);
    return dma_moved(100);
}

// --- Questions ---

static uint32_t count_until_full(uint32_t lcr, uint32_t cr, uint32_t gap)
{
    uint32_t count = 0;
    start(lcr, cr);
    while (!(FR & TXFF) && count < 50)
    {
        DR = 0;
        ++count;
        wait(gap);
    }
    return count;
}

static uint32_t send_time(uint32_t count)
{
    uint32_t begin = now();
    for (uint32_t i = 0; i < count; ++i)
    {
        DR = 0x55;
    }
    return wait_idle(begin);
}

static void no_pins_and_reset(volatile struct uart_results *r)
{
    select_pins(NO_FUNCTION);
    reset(uart_reset);
    r->reset_fr[0] = FR;
    r->reset_ris[0] = RIS;
    r->reset_cr[0] = CR;
    r->reset_ibrd[0] = IBRD | FBRD << 16;
    r->reset_lcr[0] = LCR_H | IFLS << 8 | DMACR << 16;
    r->reset_dr[0] = DR;
    IMSC = 0xffffffff;
    r->reset_imsc[0] = IMSC;
    IMSC = 0;
    IBRD = DIVISOR;
    LCR_H = N81;
    CR = ON;
    wait_bits(100);
    r->nopin_fr[0] = FR;
    r->nopin_ris[0] = RIS;
    r->nopin_dr[0] = DR;
    r->nopin_drained[0] = drain(0);
    select_pins(2);
}

static void transmitter(volatile struct uart_results *r)
{
    static const uint8_t formats[6] = {
        WLEN8 | FEN, 0x40 | PEN | EPS | STP2 | FEN, FEN, WLEN8 | PEN | FEN, 0x20 | STP2 | FEN, WLEN8 | PEN | SPS | FEN,
    };
    start(N81, TXE | RXE);
    DR = 0x55;
    r->off_fr[0] = FR;
    wait_bits(100);
    r->off_later_fr[0] = FR;
    CR = ON;
    r->off_on_fr[0] = FR;
    wait_bits(100);
    r->off_end_fr[0] = FR;
    start(N81, UARTEN | RXE);
    DR = 0x55;
    wait_bits(100);
    r->txe_fr[0] = FR;
    start(N81, ON);
    DR = 0x55;
    r->on_fr[0] = FR;

    r->full_on[0] = count_until_full(N81, ON, 0);
    r->full_off[0] = count_until_full(N81, TXE | RXE, 0);
    r->full_on_fen0[0] = count_until_full(WLEN8, ON, BIT);
    r->full_off_fen0[0] = count_until_full(WLEN8, TXE | RXE, BIT);

    for (uint32_t i = 0; i < 6; ++i)
    {
        start(formats[i], ON);
        r->time_1[i] = send_time(1);
        wait_bits(3);
        r->time_2[i] = send_time(2);
        wait_bits(3);
        r->time_32[i] = send_time(32);
    }

    start(N81, TXE | RXE);
    for (uint32_t i = 0; i < 34; ++i)
    {
        DR = i;
    }
    r->full_fr[0] = FR;
    CR = LOOP;
    wait_bits(400);
    r->full_last[0] = 0xffffffff;
    r->full_received[0] = drain(&r->full_last[0]);
}

static void wait_ris(uint32_t mask)
{
    uint32_t begin = now();
    while (!(RIS & mask) && since(begin) < 1000 * BIT)
    {
    }
}

static void transmit_interrupt(volatile struct uart_results *r)
{
    reset(uart_reset);
    IBRD = DIVISOR;
    LCR_H = N81;
    r->tx_ris_fen[0] = RIS;
    CR = ON;
    r->tx_ris_en[0] = RIS;

    for (uint32_t i = 0; i < 8; ++i)
    {
        uint32_t writes = 0, clear = 0xff;
        start(N81, ON);
        IFLS = i;
        while (!(FR & TXFF))
        {
            DR = 0x55;
        }
        ICR = 0x7ff;
        wait_ris(TXRIS);
        // A character lasts 10 bits, so nothing leaves the FIFO in this loop
        while (!(FR & TXFF) && writes < 40)
        {
            DR = 0x55;
            ++writes;
            if (clear == 0xff && !(RIS & TXRIS))
            {
                clear = writes;
            }
        }
        r->tx_level[i] = writes > 32 ? 0xff : 32 - writes; // 33: the FIFO ran empty without TXRIS
        r->tx_clear_level[i] = clear == 0xff || writes > 32 ? 0xff : 32 - writes + clear;
    }

    start(N81, ON);
    for (uint32_t i = 0; i < 20; ++i)
    {
        DR = 0x55;
    }
    wait_ris(TXRIS);
    ICR = TXRIS;
    r->tx_icr[0] = RIS;
    wait_bits(300);
    r->tx_icr_later[0] = RIS;
    DR = 0x55;
    wait_bits(20);
    r->tx_icr_next[0] = RIS;

    start(WLEN8, ON);
    DR = 0x55;
    wait_bits(20);
    r->tx_fen0_1[0] = RIS;
    ICR = TXRIS;
    r->tx_fen0_icr[0] = RIS;
    DR = 0x55;
    wait_bits(3);
    r->tx_fen0_2[0] = RIS;
    ICR = TXRIS;
    DR = 0x55;
    wait_bits(1);
    r->tx_fen0_3[0] = RIS;
    wait_bits(100);
    r->tx_fen0_4[0] = RIS;

    start(N81, TXE | RXE);
    for (uint32_t i = 0; i < 10; ++i)
    {
        DR = 0x55;
    }
    IFLS = 2 << 3;
    wait_bits(1);
    uint32_t low = RIS;
    IFLS = 2 << 3 | 2;
    wait_bits(1);
    r->tx_ifls_ris[0] = low << 16 | RIS;
}

static void receive_interrupt(volatile struct uart_results *r)
{
    for (uint32_t i = 0; i < 8; ++i)
    {
        uint32_t count = 0;
        start(N81, LOOP);
        IFLS = i << 3;
        while (!(RIS & RXRIS) && count < 32)
        {
            send(count++);
        }
        r->rx_level[i] = RIS & RXRIS ? count : 0xff;
        while ((RIS & RXRIS) && count)
        {
            (void)DR;
            wait(100);
            --count;
        }
        r->rx_clear_level[i] = count;
    }

    start(N81, LOOP);
    send_many(16);
    ICR = RXRIS;
    r->rx_icr[0] = RIS;
    send(0);
    r->rx_icr_next[0] = RIS;
    (void)DR;
    (void)DR;
    send(0);
    r->rx_icr_cross[0] = RIS;

    start(WLEN8, LOOP);
    send(0);
    r->rx_fen0[0] = RIS;
    ICR = RXRIS;
    r->rx_fen0_icr[0] = RIS;
    (void)DR;
    send(0);
    r->rx_fen0_read[0] = RIS;

    start(N81, LOOP);
    send_many(5);
    IFLS = 2;
    wait_bits(1);
    uint32_t low = RIS;
    IFLS = 2 << 3 | 2;
    wait_bits(1);
    r->rx_ifls_ris[0] = low << 16 | RIS;
}

static uint32_t overrun(uint32_t lcr)
{
    uint32_t count = 0;
    start(lcr, LOOP);
    while (!(RIS & OERIS) && count < 50)
    {
        send(count++);
    }
    return count;
}

static void overruns(volatile struct uart_results *r)
{
    r->over_count[0] = overrun(N81);
    r->over_rsr[0] = RSR;
    r->over_drained[0] = drain(&r->over_last[0]);
    r->over_rsr_read[0] = RSR;
    send(0x5a);
    r->over_next[0] = DR;
    r->over_rsr_next[0] = RSR;
    r->over_ris[0] = RIS;
    send(0x5b);
    r->over_next2[0] = DR;
    r->over_rsr_next2[0] = RSR;

    overrun(N81);
    (void)DR;
    send(0x5a);
    r->over_room[0] = RSR;
    drain(&r->over_room_last[0]);

    overrun(N81);
    RSR = 0;
    r->over_ecr[0] = RSR;
    r->over_ecr_ris[0] = RIS;
    r->over_ecr_drained[0] = drain(0);
    send(0x5a);
    r->over_ecr_next[0] = DR;

    r->over_fen0_count[0] = overrun(WLEN8);
    r->over_fen0_dr[0] = DR;
}

static void two_characters(void)
{
    start(N81, LOOP);
    send(0x11);
    send(0x22);
}

static void aliases(volatile struct uart_results *r)
{
    for (uint32_t i = 0; i < 3; ++i)
    {
        uint32_t alias = XOR * (i + 1);
        // TXE = 0: a written character waits in the TX FIFO
        two_characters();
        CR = LOOP & ~TXE;
        REG(uart + alias) = 0x05;
        r->alias_left[i] = drain(0);
        CR = LOOP;
        wait_bits(30);
        r->alias_value[i] = 0xffffffff;
        r->alias_sent[i] = drain(&r->alias_value[i]);

        start(N81, LOOP);
        send_many(16);
        wait_bits(40);
        REG(uart + 0x44 + alias) = RXRIS;
        r->alias_icr[i] = RIS;

        overrun(N81);
        REG(uart + 0x04 + alias) = 0;
        r->alias_rsr[i] = RSR;
    }
    two_characters();
    (void)REG(uart + SET);
    r->alias_read[0] = drain(0);
    two_characters();
    uint32_t value = REG8(uart + 1);
    r->byte_read[0] = value | drain(0) << 16;
}

static void baud(volatile struct uart_results *r)
{
    start(N81, ON);
    IBRD = 2 * DIVISOR;
    r->baud_ibrd[0] = send_time(1);
    r->baud_ibrd_read[0] = IBRD;
    LCR_H = N81;
    r->baud_ibrd_lcr[0] = send_time(1);

    start(N81, ON);
    r->baud_plain[0] = send_time(30);
    FBRD = 32;
    r->baud_fbrd[0] = send_time(30);
    LCR_H = N81;
    r->baud_fbrd_lcr[0] = send_time(30);

    start(N81, ON);
    IBRD = 2 * DIVISOR;
    FBRD = 0;
    r->baud_both_same[0] = send_time(30);
    FBRD = 32;
    r->baud_both[0] = send_time(30);
    start(N81, ON);
    FBRD = 32;
    IBRD = 2 * DIVISOR;
    r->baud_both_reversed[0] = send_time(30);

    start(N81, ON);
    uint32_t begin = now();
    DR = 0x55;
    wait_bits(3);
    IBRD = 2 * DIVISOR;
    LCR_H = N81;
    r->baud_middle[0] = wait_idle(begin);

    start(N81, ON);
    IBRD = 0;
    LCR_H = N81;
    DR = 0x55;
    wait_bits(1000);
    r->baud_0_fr[0] = FR;
    IBRD = DIVISOR;
    LCR_H = N81;
    wait_bits(100);
    r->baud_0_later[0] = FR;
    start(N81, ON);
    IBRD = 0;
    FBRD = 32;
    LCR_H = N81;
    DR = 0x55;
    wait_bits(1000);
    r->baud_0_frac[0] = FR;
}

static void disabled(volatile struct uart_results *r)
{
    static const uint32_t masks[2] = {UARTEN, TXE}, rx_masks[2] = {UARTEN, RXE};
    for (uint32_t i = 0; i < 2; ++i)
    {
        start(N81, LOOP);
        DR = 0x5a;
        DR = 0x3c;
        DR = 0x96;
        wait_bits(3);
        CR = LOOP & ~masks[i];
        wait_bits(100);
        r->stop_fr[i] = FR;
        r->stop_last[i] = 0xffffffff;
        r->stop_rx[i] = drain(&r->stop_last[i]);
        CR = LOOP;
        wait_bits(100);
        r->stop_rx_2[i] = drain(&r->stop_last[i]);

        start(N81, ON & ~rx_masks[i]);
        frame(0xa5, 1);
        CR = ON;
        wait_bits(3);
        r->off_rx[i] = drain(0);

        start(N81, ON);
        frame_with_change(0xa5, ON & ~rx_masks[i]);
        CR = ON;
        r->cut_dr[i] = 0xffffffff;
        r->cut_rx[i] = drain(&r->cut_dr[i]);

        start(N81, ON & ~rx_masks[i]);
        frame_with_change(0xff, ON);
        r->late_rx[i] = drain(0);
    }

    start(N81, TXE | RXE);
    DR = 1;
    DR = 2;
    DR = 3;
    r->fen_tx_before[0] = FR;
    LCR_H = WLEN8;
    r->fen_tx_off[0] = FR;
    LCR_H = N81;
    r->fen_tx_on[0] = FR;

    start(N81, LOOP);
    send_many(3);
    LCR_H = WLEN8;
    r->fen_rx_off[0] = FR;
    LCR_H = N81;
    r->fen_rx_on[0] = FR;
    r->fen_rx_drained[0] = drain(0);

    start(N81, LOOP);
    send_many(3);
    CR = LOOP & ~UARTEN;
    wait_bits(20);
    CR = LOOP;
    r->kept_rx[0] = drain(0);
}

static void errors(volatile struct uart_results *r)
{
    static const uint32_t breaks[4] = {93, 103, 300, 1000};
    start(N81, ON);
    frame(0xa5, 1);
    r->good_ris[0] = RIS;
    r->good_dr[0] = DR;

    start(N81, ON);
    frame(0xa5, 0);
    r->fe_ris[0] = RIS;
    r->fe_rsr_before[0] = RSR;
    r->fe_dr[0] = DR;
    r->fe_rsr_after[0] = RSR;
    wait_bits(12);
    r->fe_left[0] = drain(0);

    start(N81 | STP2, ON);
    frame_bits(0xa5u << 1 | 1u << 9, 11);
    wait_bits(12);
    r->fe2_dr[0] = DR;

    start(N81 | PEN | EPS, ON);
    frame_bits(0xa5u << 1 | 1u << 9 | 1u << 10, 11); // 0xa5 has an even number of ones
    r->pe_ris[0] = RIS;
    r->pe_dr[0] = DR;

    for (uint32_t i = 0; i < 4; ++i)
    {
        start(N81, ON);
        send_break(breaks[i]);
        wait_bits(12);
        r->break_ris[i] = RIS;
        r->break_dr[i] = DR;
        r->break_left[i] = drain(0);
    }
    frame(0xa5, 1);
    r->break_next[0] = DR;
    start(N81 | PEN, ON);
    send_break(300);
    r->break_odd[0] = DR;

    start(N81, ON);
    frame(0x11, 1);
    frame(0xa2, 0);
    wait_bits(12);
    frame(0x33, 1);
    r->rsr_good[0] = RSR;
    for (uint32_t i = 0; i < 3; ++i)
    {
        uint32_t value = DR;
        r->rsr_steps[i] = value << 16 | RSR;
    }

    for (uint32_t i = 0; i < 4; ++i)
    {
        start(FEN | i << 5, LOOP);
        send(0xff);
        r->wlen_dr[i] = DR;
    }
    start(N81, LOOP);
    send(0x5a);
    (void)DR;
    r->empty_dr[0] = DR;
}

static void loopback_and_pins(volatile struct uart_results *r)
{
    static const uint32_t outputs[5] = {0, 0x400, 0x800, 0x1000, 0x2000};
    for (uint32_t i = 0; i < 5; ++i)
    {
        start(N81, LOOP | outputs[i]);
        wait_bits(1);
        r->loop_fr[i] = FR;
        r->loop_pins[i] = pins();
    }
    start(N81, LOOP);
    frame(0xa5, 1);
    r->loop_outside[0] = drain(0);

    REG(resets + SET) = uart_reset;
    wait_bits(1);
    r->pins_reset[0] = pins();
    start(N81, TXE | RXE);
    wait_bits(1);
    r->pins_off[0] = pins();
    CR = ON;
    wait_bits(1);
    r->pins_on[0] = pins();
    CR = ON | RTS;
    wait_bits(1);
    r->pins_rts[0] = pins();
    CR = TXE | RXE | RTS;
    wait_bits(1);
    r->pins_rts_off[0] = pins();
    start(N81 | BRK, TXE | RXE);
    wait_bits(20);
    r->pins_brk_off[0] = pins();
    start(N81 | BRK, UARTEN | RXE);
    wait_bits(20);
    r->pins_brk_txe[0] = pins();
}

static void flow_control(volatile struct uart_results *r)
{
    for (uint32_t i = 0; i < 8; ++i)
    {
        uint32_t count = 0;
        start(N81, ON | RTSEN);
        IFLS = i << 3;
        while (!(pins() & 4) && count < 33)
        {
            frame(count++, 1);
        }
        r->rts_high[i] = count;
        while ((pins() & 4) && count)
        {
            (void)DR;
            wait(100);
            --count;
        }
        r->rts_low[i] = count;
    }
    start(WLEN8, ON | RTSEN);
    wait_bits(1);
    uint32_t value = pins();
    frame(0, 1);
    value |= pins() << 8;
    (void)DR;
    wait(100);
    r->rts_fen0[0] = value | pins() << 16;
    start(N81, ON | RTSEN | RTS);
    wait_bits(1);
    value = pins();
    for (uint32_t i = 0; i < 16; ++i)
    {
        frame(i, 1);
    }
    r->rts_manual[0] = value | pins() << 8;

    for (uint32_t i = 0; i < 2; ++i)
    {
        start(N81, ON);
        input(CTS_PIN, !i);
        wait_bits(1);
        ICR = 0x7ff;
        input(CTS_PIN, i);
        wait_bits(1);
        r->cts_fr[i] = FR;
        r->cts_ris[i] = RIS;
    }
    start(N81, ON | CTSEN);
    input(CTS_PIN, 1);
    wait_bits(1);
    DR = 0x55;
    wait_bits(100);
    r->cts_wait_fr[0] = FR;
}

static void good_error_good(uint32_t dmacr)
{
    start(N81, ON);
    DMACR = dmacr;
    frame(0x11, 1);
    frame(0xa2, 0);
    wait_bits(12);
    frame(0x33, 1);
}

static void dma(volatile struct uart_results *r)
{
    r->dreq_tx_off[0] = dma_send(N81, TXE | RXE, 2);
    r->dreq_tx_off_fr[0] = FR;
    r->dreq_tx_fen0[0] = dma_send(WLEN8, TXE | RXE, 2);
    r->dreq_tx_disabled[0] = dma_send(N81, ON, 0);

    r->dreq_tx_hold[0] = dma_send(N81, UARTEN | RXE, 2);
    r->dreq_tx_hold_fr[0] = FR;
    r->dreq_tx_hold_fen0[0] = dma_send(WLEN8, UARTEN | RXE, 2);

    start(N81, ON);
    DMACR = 2;
    dma_start((uint32_t)dma_buffer, (uint32_t)&dma_buffer[1], 100000, 0);
    wait_bits(100);
    r->dreq_tx_sram[0] = dma_moved(100000);

    start(N81, LOOP);
    DMACR = 2;
    uint32_t begin = now();
    dma_start((uint32_t)dma_buffer, uart, 100, 0);
    wait(BIT);
    r->dreq_tx_time[0] = wait_idle(begin);
    r->dreq_tx_received[0] = RIS << 16 | DMA_COUNT;

    start(N81, LOOP);
    send_many(3);
    DMACR = 1;
    r->dreq_rx[0] = dma_receive();

    start(N81, LOOP);
    DMACR = 1;
    send_many(3);
    wait_bits(50);
    r->dreq_rx_early[0] = dma_receive();
    send_many(3);
    r->dreq_rx_early_more[0] = dma_moved(100);

    start(N81, LOOP);
    send_many(3);
    dma_receive();
    DMACR = 1;
    wait_bits(20);
    r->dreq_rx_late[0] = dma_moved(100);

    start(N81, LOOP);
    send_many(3);
    CR = LOOP & ~UARTEN;
    DMACR = 1;
    r->dreq_rx_off[0] = dma_receive();

    start(N81, LOOP);
    send_many(3);
    r->dreq_rx_disabled[0] = dma_receive();

    start(WLEN8, LOOP);
    send_many(1);
    DMACR = 1;
    r->dreq_rx_fen0[0] = dma_receive();

    good_error_good(1);
    r->dreq_err_off[0] = dma_receive();
    good_error_good(5);
    r->dreq_err_on[0] = dma_receive();
    ICR = 0x7ff;
    wait_bits(20);
    r->dreq_err_icr[0] = dma_moved(100);
    // The channel waits before the characters come
    start(N81, ON);
    DMACR = 5;
    dma_receive();
    frame(0x11, 1);
    frame(0xa2, 0);
    wait_bits(12);
    frame(0x33, 1);
    r->dreq_err_first[0] = dma_moved(100);
    ICR = 0x7ff;
    wait_bits(20);
    r->dreq_err_first_icr[0] = dma_moved(100);
    reset(1u << 2);
}

static void traces(volatile struct uart_trace *t)
{
    uint32_t begin;
    trace_send(&t[0], N81, LOOP, 1, 60, none, none);
    trace_send(&t[1], N81, LOOP, 3, 80, none, none);
    trace_send(&t[2], N81 | STP2, LOOP, 1, 60, none, none);

    start(N81, TXE | RXE | LBE);
    DR = 0x55;
    wait_bits(5);
    begin = now();
    CR = LOOP;
    trace(&t[3], begin, 20, none, none);

    trace_send(&t[4], N81, LOOP | RTIM, 2, 100, act(AT_RECEIVED, 16, do_read), none);
    trace_send(&t[5], N81, LOOP | RTIM, 2, 120, act(AT_TIMEOUT, 0, do_read), none);
    trace_send(&t[6], N81, LOOP | RTIM, 1, 100, act(AT_TIMEOUT, 0, do_read), none);
    trace_send(&t[7], N81, LOOP | RTIM, 1, 120, act(AT_TIMEOUT, 0, do_icr), none);
    trace_send(&t[8], N81, LOOP | RTIM, 1, 100, act(AT_RECEIVED, 20, do_write), none);
    trace_send(&t[9], N81, LOOP | RTIM, 1, 100, act(AT_RECEIVED, 16, do_icr), none);
    trace_send(&t[10], WLEN8, LOOP | RTIM, 1, 100, none, none);
    trace_send(&t[11], N81, LOOP | RTIM, 1, 100, act(AT_RECEIVED, 16, do_disable), none);

    start(N81, LOOP);
    send_many(32);
    begin = now();
    DR = 0x55;
    trace(&t[12], begin, 20, none, none);

    trace_send(&t[13], N81, LOOP, 3, 60, act(AT_START, 3, do_disable), none);
    trace_send(&t[14], N81, LOOP, 3, 60, act(AT_START, 3, do_txe_off), none);

    start(N81, ON);
    begin = now();
    input(RX_PIN, 0);
    trace(&t[15], begin, 150, act(AT_START, 100, do_rx_high), none);

    start(N81, ON);
    wait_bits(2);
    begin = now();
    do_break();
    trace(&t[16], begin, 40, act(AT_START, 20, do_break_end), none);
    trace_send(&t[17], N81, ON, 2, 60, act(AT_START, 3, do_break), act(AT_START, 40, do_break_end));
    start(N81, ON);
    begin = now();
    do_break();
    trace(&t[18], begin, 60, act(AT_START, 3, do_write), act(AT_START, 30, do_break_end));

    start(N81, ON | CTSEN);
    do_cts_high();
    wait_bits(1);
    ICR = 0x7ff;
    DR = 0x55;
    wait_bits(20);
    begin = now();
    do_cts_low();
    trace(&t[19], begin, 20, none, none);
    trace_send(&t[20], N81, ON | CTSEN, 2, 80, act(AT_START, 3, do_cts_high), act(AT_START, 40, do_cts_low));
    // TX toggles would fill the trace: 0xff has only the start bit
    start(N81, ON);
    begin = now();
    for (uint32_t i = 0; i < 20; ++i)
    {
        DR = 0xff;
    }
    trace(&t[21], begin, 220, none, none);

    trace_send(&t[22], N81, LOOP, 1, 110, act(AT_RECEIVED, 60, do_timeout_on), none);
    trace_send(&t[23], N81, ON, 2, 60, act(AT_START, 3, do_slow), none);
}

void uart_measure(volatile struct uart_results *r)
{
    r->done = 0;
    r->cpuid = CPUID;
    is_rp2040 = ((CPUID >> 4) & 0xfff) == 0xc60;
    uart = is_rp2040 ? 0x40034000 : 0x40070000;
    resets = is_rp2040 ? 0x4000c000 : 0x40020000;
    uart_reset = is_rp2040 ? 1u << 22 : 1u << 26;
    gpio = is_rp2040 ? 0x40014000 : 0x40028000;
    pads = is_rp2040 ? 0x4001c000 : 0x40038000;
    r->bit_period = BIT;

    SYST_RVR = 0xffffff;
    SYST_CVR = 0;
    SYST_CSR = 5;
    REG((is_rp2040 ? 0x40008048 : 0x40010048)) = 0x800; // clk_peri from clk_sys
    uint32_t pin_resets = is_rp2040 ? 1u << 5 | 1u << 8 : 1u << 6 | 1u << 9;
    REG(resets + CLEAR) = pin_resets;
    while ((REG(resets + 8) & pin_resets) != pin_resets)
    {
    }
    for (uint32_t pin = TX_PIN; pin <= RTS_PIN; ++pin)
    {
        REG(pads + 4 + 4 * pin) = 0xc0; // OD, IE
    }

    no_pins_and_reset(r);
    transmitter(r);
    transmit_interrupt(r);
    receive_interrupt(r);
    overruns(r);
    aliases(r);
    baud(r);
    disabled(r);
    errors(r);
    loopback_and_pins(r);
    flow_control(r);
    dma(r);
    traces(r->trace);

    REG(resets + SET) = uart_reset;
    select_pins(NO_FUNCTION);
    r->done = UART_QUESTIONS_DONE;
}
