/**
 * irq_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures the interrupt lines, the NVIC and the NMI of RP2350. Only registers: interrupts are forced by INTF of their blocks, no
// pin is selected. Core 1 is started by the protocol of the bootrom and then executes the functions that core 0 gives it.

#include "irq_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define SET 0x2000
#define CLEAR 0x3000

#define CLOCKS 0x40010000
#define PSM_FRCE_OFF 0x40018004
#define PSM_PROC1 (1u << 24)
#define RESETS 0x40020000
#define TIMER0 0x400b0000
#define TIMER0_INTF REG(TIMER0 + 0x44)
#define BIT_TIMER0 23

#define SIO_CPUID REG(0xd0000000)
#define FIFO_ST REG(0xd0000050)
#define FIFO_WR REG(0xd0000054)
#define FIFO_RD REG(0xd0000058)
#define DOORBELL_OUT_SET 0xd0000180
#define DOORBELL_OUT_CLR 0xd0000184
#define DOORBELL_IN_SET 0xd0000188
#define DOORBELL_IN_CLR 0xd000018c

#define ICTR REG(0xe000e004)
#define ISER(n) REG(0xe000e100 + 4 * (n))
#define ICER(n) REG(0xe000e180 + 4 * (n))
#define ISPR(n) REG(0xe000e200 + 4 * (n))
#define ICPR(n) REG(0xe000e280 + 4 * (n))
#define ITNS(n) REG(0xe000e380 + 4 * (n))
#define IPR(n) REG(0xe000e400 + 4 * (n))
#define IPR_NS(n) REG(0xe002e400 + 4 * (n))
#define ICSR REG(0xe000ed04)
#define VTOR REG(0xe000ed08)
#define SHPR(n) REG(0xe000ed14 + 4 * (n))
#define STIR REG(0xe000ef00)
#define NMI_MASK(n) REG(0xe0080000 + 4 * (n))
#define SLEEPCTRL REG(0xe0080008)

#define ALL 0xffffffffu

static volatile struct irq_results *results;
static uint32_t vectors[80] __attribute__((aligned(512)));
static uint32_t core1_stack[256] __attribute__((aligned(8)));
static uint32_t (*volatile core1_task)(void);
static volatile uint32_t core1_result;
static volatile uint32_t core1_ready;
static volatile uint32_t core1_awake;

static volatile uint32_t entered[68];
static volatile uint32_t nmi_entries;
static volatile uint32_t nmi_limit;
static volatile uint32_t nmi_clears_line;
static volatile uint32_t nmi_ispr;
static volatile uint32_t nmi_icsr;
static volatile uint32_t nmi_iser;
static volatile uint32_t pending_in_handler;

static void barrier(void)
{
    __asm volatile("dsb\nisb" ::: "memory");
}

static void delay(uint32_t loops)
{
    __asm volatile("1: sub %0, #1\n"
                   "bne 1b\n" : "+l"(loops) :: "cc");
}

// ---- Handlers ----

static void nmi_handler(void)
{
    if (++nmi_entries == 1)
    {
        nmi_ispr = ISPR(0);
        nmi_icsr = ICSR;
        nmi_iser = ISER(0);
    }
    if (nmi_clears_line)
    {
        TIMER0_INTF = 0;
    }
    if (nmi_entries >= nmi_limit)
    {
        NMI_MASK(0) = 0;
        NMI_MASK(1) = 0;
    }
    barrier();
    delay(20);
}

static void handler(void)
{
    uint32_t number;
    __asm volatile("mrs %0, ipsr" : "=r"(number));
    if (number < 16)
    {
        results->fault[0] = number;
        while (1)
        {
        }
    }
    entered[number - 16]++;
    pending_in_handler = ISPR((number - 16) / 32) >> (number - 16) % 32 & 1;
    ICER((number - 16) / 32) = 1u << (number - 16) % 32;
    barrier();
}

// ---- Core 1 ----

static void core1_main(void)
{
    __asm volatile("cpsid i");
    core1_ready = 1;
    while (1)
    {
        uint32_t (*task)(void) = core1_task;
        if (task)
        {
            core1_result = task();
            barrier();
            core1_task = 0;
        }
    }
}

static uint32_t on_core1(uint32_t (*task)(void))
{
    core1_task = task;
    while (core1_task)
    {
    }
    return core1_result;
}

// After a rescue reset the bootrom stops before it has given the RCP its salts, and core 1 waits for them in the bootrom
static void prepare_rcp(void)
{
    uint32_t valid;
    REG(0xe000ed88) |= 3u << 14;
    barrier();
    __asm volatile(".cpu cortex-m33\n"
                   "mrc p7, #1, %0, c0, c0, #0\n" : "=r"(valid));
    if (valid != 0xa500a500)
    {
        __asm volatile("mcrr p7, #8, %0, %1, c0\n"
                       "mcrr p7, #8, %0, %1, c1\n"
                       "sev\n" :: "r"(0x12345678), "r"(0x9abcdef0));
    }
    __asm volatile(".cpu cortex-m0plus");
}

// Resets core 1 and starts it with the protocol of the bootrom
static void start_core1(void)
{
    const uint32_t commands[] = {0, 0, 1, (uint32_t)vectors, (uint32_t)&core1_stack[256], (uint32_t)core1_main};
    core1_ready = 0;
    core1_task = 0;
    REG(PSM_FRCE_OFF + SET) = PSM_PROC1;
    while (!(REG(PSM_FRCE_OFF) & PSM_PROC1))
    {
    }
    REG(PSM_FRCE_OFF + CLEAR) = PSM_PROC1;
    delay(50000);
    for (uint32_t i = 0; i < 6;)
    {
        if (commands[i] == 0)
        {
            while (FIFO_ST & 1)
            {
                (void)FIFO_RD;
            }
            __asm volatile("sev");
        }
        while (!(FIFO_ST & 2))
        {
        }
        FIFO_WR = commands[i];
        __asm volatile("sev");
        while (!(FIFO_ST & 1))
        {
        }
        i = FIFO_RD == commands[i] ? i + 1 : 0;
    }
    while (!core1_ready)
    {
    }
}

static uint32_t read_ispr0(void) { return ISPR(0); }
static uint32_t read_ispr1(void) { return ISPR(1); }
static uint32_t read_iser0(void) { return ISER(0); }
static uint32_t read_nmi_mask(void) { return NMI_MASK(0); }
static uint32_t read_sleepctrl(void) { return SLEEPCTRL; }

static uint32_t write_core1_masks(void)
{
    NMI_MASK(0) = 0xaa;
    SLEEPCTRL = 0;
    return NMI_MASK(0);
}

static uint32_t clear_pending(void)
{
    ICPR(0) = ALL;
    ICPR(1) = ALL;
    barrier();
    return 0;
}

static uint32_t drain_fifo(void)
{
    while (FIFO_ST & 1)
    {
        (void)FIFO_RD;
    }
    FIFO_ST = 0;
    return 0;
}

static uint32_t wait_for_event(void)
{
    // The first WFE takes the event that is already set
    __asm volatile("sev\nwfe");
    core1_awake = 1;
    barrier();
    __asm volatile("wfe");
    core1_awake = 2;
    return 0;
}

// ---- Core 0 ----

static void hold(uint32_t bit)
{
    REG(RESETS + SET) = 1u << bit;
    delay(200);
}

static void release(uint32_t bit)
{
    REG(RESETS + CLEAR) = 1u << bit;
    for (uint32_t i = 0; i < 100000 && !(REG(RESETS + 8) & (1u << bit)); ++i)
    {
    }
    delay(200);
}

static void clear_both(void)
{
    clear_pending();
    on_core1(clear_pending);
    delay(20);
}

// Pending on core 0 in bit 0, on core 1 in bit 1
static uint32_t cores_pending(uint32_t irq)
{
    uint32_t core1 = on_core1(irq < 32 ? read_ispr0 : read_ispr1);
    return (ISPR(irq / 32) >> irq % 32 & 1) | (core1 >> irq % 32 & 1) << 1;
}

static void q1_q2_registers(void)
{
    static const uint8_t priorities[] = {0, 12, 13, 15};
    for (uint32_t i = 0; i < 4; ++i)
    {
        IPR(priorities[i]) = ALL;
        results->q1_secure[i] = IPR(priorities[i]);
    }
    uint32_t itns = ITNS(0);
    ITNS(0) = 0;
    barrier();
    results->q1_nonsecure[0] = IPR_NS(0);
    ITNS(0) = 0xf;
    barrier();
    results->q1_nonsecure[1] = IPR_NS(0);
    IPR(0) = 0;
    IPR_NS(0) = ALL;
    results->q1_nonsecure[2] = IPR_NS(0);
    results->q1_nonsecure_back[0] = IPR(0);
    for (uint32_t i = 0; i < 3; ++i)
    {
        ITNS(i) = ALL;
        results->q2_itns[i] = ITNS(i);
        ITNS(i) = 0;
    }
    ITNS(0) = itns;
    for (uint32_t i = 0; i < 4; ++i)
    {
        IPR(priorities[i]) = 0;
    }
    for (uint32_t i = 1; i < 4; ++i)
    {
        uint32_t before = SHPR(i);
        SHPR(i) = ALL;
        results->q1_system[i - 1] = SHPR(i);
        SHPR(i) = before;
    }

    results->q2_ictr[0] = ICTR;
    for (uint32_t i = 0; i < 3; ++i)
    {
        ISER(i) = ALL;
        barrier();
        results->q2_iser[i] = ISER(i);
        ICER(i) = ALL;
        ISPR(i) = ALL;
        barrier();
        results->q2_ispr[i] = ISPR(i);
        ICPR(i) = ALL;
        barrier();
        results->q2_cleared[i] = ISPR(i);
    }
}

static uint32_t enter(uint32_t irq, uint32_t by_stir)
{
    entered[irq] = 0;
    ISER(irq / 32) = 1u << irq % 32;
    barrier();
    __asm volatile("cpsie i");
    if (by_stir)
    {
        STIR = irq;
    }
    else
    {
        ISPR(irq / 32) = 1u << irq % 32;
    }
    barrier();
    delay(50);
    __asm volatile("cpsid i");
    ICER(irq / 32) = 1u << irq % 32;
    return entered[irq];
}

static void q3_spare(void)
{
    static const uint8_t irqs[] = {46, 47, 48, 49, 50, 51, 14};
    for (uint32_t i = 0; i < 7; ++i)
    {
        results->q3_entered[i] = enter(irqs[i], 0);
    }
    results->q3_stir[0] = enter(46, 1);
    results->q3_stir[1] = enter(51, 1);
}

static void q4_line(void)
{
    clear_both();
    TIMER0_INTF = 1;
    delay(20);
    results->q4_force[0] = cores_pending(0);
    clear_both();
    results->q4_force[1] = cores_pending(0);
    enter(0, 0);
    results->q4_force[2] = pending_in_handler;
    TIMER0_INTF = 0;
    delay(20);
    results->q4_release[0] = cores_pending(0);
    clear_both();
    results->q4_release[1] = cores_pending(0);
    TIMER0_INTF = 1;
    delay(20);
    hold(BIT_TIMER0);
    results->q4_reset[0] = cores_pending(0);
    clear_both();
    results->q4_reset[1] = cores_pending(0);
    release(BIT_TIMER0);
    results->q4_reset[2] = cores_pending(0);
}

static void prepare_nmi(uint32_t limit, uint32_t clears_line)
{
    TIMER0_INTF = 0;
    delay(20);
    clear_pending();
    nmi_entries = 0;
    nmi_ispr = 0;
    nmi_icsr = 0;
    nmi_iser = ALL;
    nmi_limit = limit;
    nmi_clears_line = clears_line;
    barrier();
}

static void end_nmi(void)
{
    barrier();
    delay(500);
    NMI_MASK(0) = 0;
    NMI_MASK(1) = 0;
    TIMER0_INTF = 0;
    barrier();
}

static void q5_nmi(void)
{
    results->q5_mask[0] = NMI_MASK(0);
    results->q5_mask[1] = NMI_MASK(1);
    prepare_nmi(10, 0);
    NMI_MASK(0) = ALL;
    results->q5_mask[2] = NMI_MASK(0);
    NMI_MASK(1) = ALL;
    results->q5_mask[3] = NMI_MASK(1);
    end_nmi();

    prepare_nmi(3, 0);
    TIMER0_INTF = 1;
    delay(20);
    NMI_MASK(0) = 1;
    barrier();
    delay(500);
    results->q5_level[3] = ISPR(0);
    end_nmi();
    results->q5_level[0] = nmi_entries;
    results->q5_level[1] = nmi_ispr;
    results->q5_level[2] = nmi_icsr;
    results->q5_disabled[0] = nmi_iser;

    prepare_nmi(10, 1);
    NMI_MASK(0) = 1;
    barrier();
    TIMER0_INTF = 1;
    barrier();
    delay(500);
    results->q5_edge[1] = ISPR(0);
    end_nmi();
    results->q5_edge[0] = nmi_entries;

    prepare_nmi(10, 0);
    NMI_MASK(0) = 1;
    barrier();
    ISPR(0) = 1;
    end_nmi();
    results->q5_software[0] = nmi_entries;
    prepare_nmi(10, 0);
    NMI_MASK(1) = 1u << 14;
    barrier();
    ISPR(1) = 1u << 14;
    end_nmi();
    results->q5_software[1] = nmi_entries;
    prepare_nmi(10, 0);
    ISPR(1) = 1u << 14;
    end_nmi();
    results->q5_software[2] = nmi_entries;

    prepare_nmi(10, 0);
    TIMER0_INTF = 1;
    end_nmi();
    results->q5_no_mask[0] = nmi_entries;
    prepare_nmi(10, 0);
    NMI_MASK(0) = 2;
    TIMER0_INTF = 1;
    end_nmi();
    results->q5_other_bit[0] = nmi_entries;
    clear_pending();
}

static void q6_core_local(void)
{
    prepare_nmi(10, 0);
    NMI_MASK(0) = 0x55;
    results->q6_mask[0] = NMI_MASK(0);
    results->q6_mask[1] = on_core1(read_nmi_mask);
    results->q6_mask[2] = on_core1(write_core1_masks);
    results->q6_mask[3] = NMI_MASK(0);
    NMI_MASK(0) = 0;
    TIMER0_INTF = 1;
    start_core1();
    results->q6_reset[0] = on_core1(read_nmi_mask);
    results->q6_reset[1] = on_core1(read_sleepctrl);
    results->q6_line[0] = on_core1(read_ispr0);
    clear_both();
    results->q6_line[1] = on_core1(read_ispr0);
    results->q6_line[2] = on_core1(read_iser0);
    TIMER0_INTF = 0;
    delay(20);
    clear_both();
}

static void q7_sleepctrl(void)
{
    uint32_t reads[8];
    uint32_t before = SLEEPCTRL;
    results->q7_start[0] = before;
    results->q7_start[1] = on_core1(read_sleepctrl);
    SLEEPCTRL = 0;
    reads[0] = SLEEPCTRL;
    reads[1] = SLEEPCTRL;
    reads[2] = SLEEPCTRL;
    reads[3] = SLEEPCTRL;
    delay(1000);
    SLEEPCTRL = 2;
    reads[4] = SLEEPCTRL;
    reads[5] = SLEEPCTRL;
    reads[6] = SLEEPCTRL;
    reads[7] = SLEEPCTRL;
    for (uint32_t i = 0; i < 4; ++i)
    {
        results->q7_clear[i] = reads[i];
        results->q7_set[i] = reads[i + 4];
    }
    SLEEPCTRL = ALL;
    delay(1000);
    results->q7_bits[0] = SLEEPCTRL;
    SLEEPCTRL = before;
    delay(1000);
    results->q7_bits[1] = SLEEPCTRL;
}

static void q8_events(void)
{
    core1_awake = 0;
    core1_task = wait_for_event;
    while (core1_awake == 0)
    {
    }
    delay(10000);
    results->q8_events[0] = core1_awake == 2;
    FIFO_WR = 1;
    barrier();
    delay(10000);
    results->q8_events[1] = core1_awake == 2;
    __asm volatile("sev");
    delay(10000);
    results->q8_events[2] = core1_awake == 2;
    while (core1_task)
    {
        __asm volatile("sev");
    }
    on_core1(drain_fifo);
    clear_both();
}

// ---- All sources ----

#define NO_RESET 32
#define PASSWORD 0x5afe0000u

struct write
{
    uint32_t address;
    uint32_t value;
};

struct source
{
    uint32_t reset_bit;
    struct write force[6];
    struct write clear;
};

#define FORCE(bit, address, value) {bit, {{address, value}}, {address, 0}}
#define TIMER_LINES(bit, base) \
    FORCE(bit, base + 0x44, 1), FORCE(bit, base + 0x44, 2), FORCE(bit, base + 0x44, 4), FORCE(bit, base + 0x44, 8)
#define PIO_LINES(bit, base) FORCE(bit, base + 0x174, 1), FORCE(bit, base + 0x180, 1)
// SSPIMSC.TXIM: an empty FIFO is enough
#define SPI_LINE(bit, base) {bit, {{base + 4, 2}, {base + 0x14, 8}}, {base + 0x14, 0}}
// UARTIMSC.TXIM after one character in loopback, no pin is selected
#define UART_LINE(bit, base) \
    {bit, {{base + 0x24, 1}, {base + 0x2c, 0x60}, {base + 0x30, 0x381}, {base + 0x38, 0x20}, {base, 0x55}}, {base + 0x38, 0}}
// TX_EMPTY of an enabled controller
#define I2C_LINE(bit, base) {bit, {{base + 0x6c, 0}, {base + 0x30, 0x10}, {base + 0x6c, 1}}, {base + 0x30, 0}}

static const struct source sources[IRQ_SOURCE_COUNT] = {
    TIMER_LINES(23, 0x400b0000),
    TIMER_LINES(24, 0x400b8000),
    FORCE(16, 0x400a80fc, 1),
    FORCE(16, 0x400a8108, 1),
    FORCE(2, 0x50000408, 1),
    FORCE(2, 0x50000418, 1),
    FORCE(2, 0x50000428, 1),
    FORCE(2, 0x50000438, 1),
    PIO_LINES(11, 0x50200000),
    PIO_LINES(12, 0x50300000),
    PIO_LINES(13, 0x50400000),
    FORCE(6, 0x40028260, 1),
    FORCE(6, 0x400282a8, 1),
    FORCE(7, 0x40030220, 1),
    FORCE(7, 0x4003022c, 1),
    {NO_RESET, {{0xd0000054, 1}}, {0, 0}},
    {NO_RESET, {{DOORBELL_IN_SET, 1}}, {DOORBELL_IN_CLR, 1}},
    {NO_RESET, {{DOORBELL_OUT_SET, 1}}, {DOORBELL_OUT_CLR, 1}},
    FORCE(NO_RESET, 0x400100cc, 1),
    SPI_LINE(18, 0x40080000),
    SPI_LINE(19, 0x40088000),
    UART_LINE(26, 0x40070000),
    UART_LINE(27, 0x40078000),
    FORCE(0, 0x400a001c, 1),
    I2C_LINE(4, 0x40090000),
    I2C_LINE(5, 0x40098000),
    FORCE(NO_RESET, 0x4012016c, 1),
    FORCE(14, 0x40050018, 1),
    FORCE(15, 0x40058018, 1),
    {NO_RESET, {{0x401000e8, PASSWORD | 1}}, {0x401000e8, PASSWORD}},
    {NO_RESET, {{0x401000e8, PASSWORD | 2}}, {0x401000e8, PASSWORD}},
};

static uint32_t count_bits(uint32_t value)
{
    uint32_t count = 0;
    for (; value; value &= value - 1)
    {
        count++;
    }
    return count;
}

// bits 0-7: IRQ, 8-9: cores, 12-13: cores after the source was cleared and ICPR, 16-17: cores while the block is in reset and after
// ICPR, 20: pending before, 24-31: number of other lines
static uint32_t measure_source(const struct source *source)
{
    uint32_t irq = 0xff;
    if (source->reset_bit != NO_RESET)
    {
        hold(source->reset_bit);
        release(source->reset_bit);
    }
    clear_both();
    uint32_t before = ISPR(0) | ISPR(1) | on_core1(read_ispr0) | on_core1(read_ispr1);
    for (uint32_t i = 0; i < 6 && source->force[i].address; ++i)
    {
        REG(source->force[i].address) = source->force[i].value;
        delay(20);
    }
    delay(5000);
    uint32_t low = ISPR(0) | on_core1(read_ispr0);
    uint32_t high = ISPR(1) | on_core1(read_ispr1);
    for (uint32_t i = 0; i < 64; ++i)
    {
        if ((i < 32 ? low >> i : high >> (i - 32)) & 1)
        {
            irq = i;
            break;
        }
    }
    uint32_t result = irq | (before != 0) << 20;
    if (irq != 0xff)
    {
        result |= (count_bits(low) + count_bits(high) - 1) << 24 | cores_pending(irq) << 8;
        if (source->reset_bit != NO_RESET)
        {
            hold(source->reset_bit);
            clear_both();
            result |= cores_pending(irq) << 16;
            release(source->reset_bit);
        }
    }
    if (source->clear.address)
    {
        REG(source->clear.address) = source->clear.value;
    }
    else
    {
        on_core1(drain_fifo);
    }
    delay(200);
    clear_both();
    if (irq != 0xff)
    {
        result |= cores_pending(irq) << 12;
    }
    return result;
}

void irq_measure(volatile struct irq_results *r)
{
    results = r;
    uint32_t vtor = VTOR;
    __asm volatile("cpsid i");
    for (uint32_t i = 1; i < 80; ++i)
    {
        vectors[i] = (uint32_t)handler;
    }
    vectors[2] = (uint32_t)nmi_handler;
    VTOR = (uint32_t)vectors;
    barrier();
    r->cpuid = REG(0xe000ed00);

    // Clocks from the ROSC, so the PLLs can be reset. clk_peri from clk_sys, clk_adc from the ROSC: RESETS waits for them
    REG(CLOCKS + 0x3c + CLEAR) = 1;
    delay(1000);
    REG(CLOCKS + 0x30 + CLEAR) = 3;
    delay(1000);
    REG(CLOCKS + 0x48) = 1u << 11;
    REG(CLOCKS + 0x6c) = 1u << 11 | 2u << 5;
    release(BIT_TIMER0);

    prepare_rcp();
    start_core1();
    r->q3_start[0] = ISPR(0);
    r->q3_start[1] = ISPR(1);
    r->q3_start[2] = on_core1(read_ispr0);
    r->q3_start[3] = on_core1(read_ispr1);
    q7_sleepctrl();
    q1_q2_registers();
    q3_spare();
    q4_line();
    q5_nmi();
    q6_core_local();
    q8_events();
    for (uint32_t i = 0; i < IRQ_SOURCE_COUNT; ++i)
    {
        r->sources[i] = measure_source(&sources[i]);
    }

    REG(PSM_FRCE_OFF + SET) = PSM_PROC1;
    delay(1000);
    REG(PSM_FRCE_OFF + CLEAR) = PSM_PROC1;
    VTOR = vtor;
    barrier();
    r->done = IRQ_QUESTIONS_DONE;
}
