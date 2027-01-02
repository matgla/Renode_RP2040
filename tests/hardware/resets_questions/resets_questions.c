/**
 * resets_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures RESETS of RP2350: reset values, time to DONE, access to a block in reset, resets in the middle of work, and the
// watchdog with RESETS.WDSEL. Only registers. SYSCFG, JTAG and the blocks of the QSPI pins are never reset. GPIO18 is the only
// pin that is used: its output is disabled in the pad, only its pulls reach it.

#include "resets_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define REG8(address) (*(volatile uint8_t *)(address))
#define REG16(address) (*(volatile uint16_t *)(address))

#define XOR 0x1000
#define SET 0x2000
#define CLEAR 0x3000

#define RESETS 0x40020000
#define RESET REG(RESETS)
#define WDSEL REG(RESETS + 4)
#define DONE REG(RESETS + 8)
#define ALL 0x1fffffffu

#define ADC 0x400a0000
#define DMA 0x50000000
#define I2C0 0x40090000
#define IO 0x40028000
#define PADS 0x40038000
#define PIO0 0x50200000
#define PIO1 0x50300000
#define PLL_USB 0x40058000
#define PWM 0x400a8000
#define SPI0 0x40080000
#define TIMER0 0x400b0000
#define UART0 0x40070000
#define SIO 0xd0000000
#define CLOCKS 0x40010000
#define TICKS 0x40108000
#define WATCHDOG 0x400d8000

#define BIT_ADC 0
#define BIT_DMA 2
#define BIT_I2C0 4
#define BIT_IO 6
#define BIT_PADS 9
#define BIT_PIO0 11
#define BIT_PIO1 12
#define BIT_PLL_USB 15
#define BIT_PWM 16
#define BIT_SPI0 18
#define BIT_TIMER0 23
#define BIT_UART0 26
// BUSCTRL and TBMAN have a case of their own
#define HANGS (1u << 1 | 1u << 22)
// IO_QSPI, JTAG, PADS_QSPI and SYSCFG
#define NEVER (1u << 7 | 1u << 8 | 1u << 10 | 1u << 20)

#define PIN 18
#define PAD REG(PADS + 4 + 4 * PIN)
#define PIN_CTRL REG(IO + 8 * PIN + 4)
#define PIN_STATUS REG(IO + 8 * PIN)
#define OD 0x80u
#define ISO 0x100u

#define CLOCK_ENABLE (1u << 11)
#define CLK_PERI (CLOCKS + 0x48)
#define CLK_HSTX (CLOCKS + 0x54)
#define CLK_USB (CLOCKS + 0x60)
#define CLK_ADC (CLOCKS + 0x6c)

#define SYST_CSR REG(0xe000e010)
#define SYST_RVR REG(0xe000e014)
#define SYST_CVR REG(0xe000e018)
#define ISPR(irq) REG(0xe000e200 + 4 * ((irq) / 32))
#define ICPR(irq) REG(0xe000e280 + 4 * ((irq) / 32))

static volatile struct resets_results *results;
static volatile uint32_t fault;

// A fault of a probe continues after its instruction, any other one is only counted
__attribute__((used)) static void fault_handler(uint32_t *frame)
{
    extern const uint16_t probe_load[], probe_store[];
    uint32_t cfsr = REG(0xe000ed28);
    REG(0xe000ed28) = cfsr;
    fault = cfsr | 1u << 31;
    if (frame[6] == (uint32_t)probe_load || frame[6] == (uint32_t)probe_store)
    {
        frame[6] += 2;
    }
    else
    {
        results->faults[0] = cfsr;
    }
}

__attribute__((naked, used)) static void fault_entry(void)
{
    __asm volatile("mrs r0, msp\n"
                   "ldr r1, =fault_handler\n"
                   "bx r1\n"
                   ".ltorg\n");
}

__attribute__((aligned(512))) static uint32_t vectors[80];

__attribute__((noinline)) static uint32_t load(uint32_t address)
{
    register uint32_t r0 __asm("r0") = address;
    __asm volatile("dsb");
    __asm volatile(".global probe_load\n"
                   ".balign 4\n"
                   "probe_load: ldr r0, [r0]\n"
                   "dsb\n" : "+r"(r0) :: "memory");
    return r0;
}

__attribute__((noinline)) static void store(uint32_t address, uint32_t value)
{
    register uint32_t r0 __asm("r0") = address;
    register uint32_t r1 __asm("r1") = value;
    __asm volatile("dsb");
    __asm volatile(".global probe_store\n"
                   ".balign 4\n"
                   "probe_store: str r1, [r0]\n"
                   "dsb\n" :: "r"(r0), "r"(r1) : "memory");
}

static uint32_t now(void)
{
    return 0xffffff - SYST_CVR; // The timer counts down
}

static void wait(uint32_t cycles)
{
    uint32_t start = now();
    while (((now() - start) & 0xffffff) < cycles)
    {
    }
}

static void hold(uint32_t bit)
{
    REG(RESETS + SET) = 1u << bit;
    wait(200);
}

static void release(uint32_t bit)
{
    REG(RESETS + CLEAR) = 1u << bit;
    for (uint32_t i = 0; i < 10000 && !(DONE & (1u << bit)); ++i)
    {
    }
    wait(200);
}

static void pulse(uint32_t bit)
{
    hold(bit);
    release(bit);
}

static uint32_t pending(uint32_t irq)
{
    return (ISPR(irq) >> (irq % 32)) & 1;
}

static uint32_t clear_pending(uint32_t irq)
{
    ICPR(irq) = 1u << (irq % 32);
    __asm volatile("dsb");
    wait(50);
    return pending(irq);
}

static void prepare(void)
{
    extern uint32_t __stack_top;
    vectors[0] = (uint32_t)&__stack_top;
    for (uint32_t i = 1; i < 80; ++i)
    {
        vectors[i] = (uint32_t)fault_entry | 1;
    }
    REG(0xe000ed08) = (uint32_t)vectors;
    __asm volatile("dsb");
    SYST_RVR = 0xffffff;
    SYST_CVR = 0;
    SYST_CSR = 5;
}

static void clocks_on(void)
{
    REG(CLK_PERI) = CLOCK_ENABLE;              // clk_sys
    REG(CLK_HSTX) = CLOCK_ENABLE;              // clk_sys
    REG(CLK_USB) = CLOCK_ENABLE | 2u << 5;     // ROSC
    REG(CLK_ADC) = CLOCK_ENABLE | 2u << 5;     // ROSC
    wait(1000);
}

static void release_all(void)
{
    clocks_on();
    RESET = 0;
    wait(5000);
    PAD = OD | 0x40; // Output disabled, input enabled, no pulls
}

static void measure_q1(volatile struct resets_results *r)
{
    clocks_on();
    RESET = 0;
    wait(5000);
    r->q1_all_released[0] = DONE;
    r->q1_reset_read[0] = RESET;
}

static uint32_t time_release(uint32_t mask)
{
    uint32_t first, begin = now();
    __asm volatile("str %1, [%2]\n"
                   "ldr %0, [%3]\n" : "=&l"(first) : "l"(mask), "l"(RESETS + CLEAR), "l"(RESETS + 8) : "memory");
    for (uint32_t i = 0; i < 100000 && !(DONE & mask); ++i)
    {
    }
    return ((now() - begin) & 0xffffff) | ((first & mask) ? 1u << 31 : 0);
}

// blocks: the ones to reset
static void measure_q2(volatile struct resets_results *r, uint32_t blocks)
{
    time_release(1u << BIT_PWM);
    r->q2_overhead[0] = time_release(1u << BIT_PWM);
    uint32_t still_done = 0;
    for (uint32_t bit = 0; bit < 29; ++bit)
    {
        uint32_t mask = 1u << bit;
        r->step[0] = 200 + bit;
        if (!(mask & blocks))
        {
            r->q2_cycles[bit] = ~0u;
            continue;
        }
        REG(RESETS + SET) = mask;
        wait(200);
        still_done |= DONE & mask;
        r->q2_cycles[bit] = time_release(mask);
    }
    r->q2_in_reset[0] = still_done;
}

static const struct
{
    uint32_t bit, address, value;
} blocks[RESETS_BLOCKS] = {
    {BIT_ADC, ADC + 0x10, 0x1000},      // DIV
    {BIT_UART0, UART0 + 0x24, 67},      // IBRD
    {BIT_SPI0, SPI0 + 0x10, 2},         // CPSR
    {BIT_PWM, PWM + 0x10, 0x1234},      // CH0_TOP
    {BIT_TIMER0, TIMER0 + 0x40, 1},     // INTE
    {BIT_DMA, DMA + 0x0, 0x20000000},   // CH0_READ_ADDR
    {BIT_PIO0, PIO0 + 0xc8, 0x20000},   // SM0_CLKDIV
    {BIT_I2C0, I2C0 + 0x4, 0x33},       // IC_TAR
    {BIT_PLL_USB, PLL_USB + 0x8, 100},  // FBDIV
    {BIT_IO, IO + 8 * PIN + 4, 5},      // CTRL of the pin
    {BIT_PADS, PADS + 4 + 4 * PIN, OD | 0x50},
};

// One access to one block in a run: some of them stop the bus and the whole chip with it
static void measure_q3(volatile struct resets_results *r, uint32_t i, uint32_t write)
{
    volatile uint32_t *out = &r->q3[5 * i];
    uint32_t address = blocks[i].address;
    release(blocks[i].bit);
    out[0] = load(address);
    if (!write)
    {
        store(address, blocks[i].value);
        out[0] = load(address);
    }
    hold(blocks[i].bit);
    fault = 0;
    if (write)
    {
        store(address, blocks[i].value);
    }
    else
    {
        out[1] = load(address);
    }
    wait(100);
    out[4] = fault;
    if (write)
    {
        out[2] = load(address);
    }
    release(blocks[i].bit);
    out[3] = load(address);
}

static void measure_q4(volatile struct resets_results *r, uint32_t bit, uint32_t clock, uint32_t address, uint32_t value)
{
    uint32_t faults = 0;
    release(bit);
    store(address, value);
    fault = 0;
    REG(clock + CLEAR) = CLOCK_ENABLE;
    wait(1000);
    r->step[0] = 401;
    r->q4_read_stopped[0] = load(address);
    faults |= fault ? 1 : 0;
    fault = 0;
    r->step[0] = 402;
    store(address, value + 1);
    wait(100);
    r->q4_write_stopped[0] = load(address);
    faults |= fault ? 2 : 0;
    fault = 0;
    REG(clock + SET) = CLOCK_ENABLE;
    wait(1000);
    r->step[0] = 403;
    r->q4_after_clock[0] = load(address);

    REG(clock + CLEAR) = CLOCK_ENABLE;
    wait(1000);
    r->step[0] = 404;
    hold(bit);
    REG(RESETS + CLEAR) = 1u << bit;
    wait(2000);
    r->q4_done_stopped[0] = (DONE >> bit) & 1;
    r->step[0] = 405;
    fault = 0;
    r->q4_read_not_done[0] = load(address);
    faults |= fault ? 4 : 0;
    fault = 0;
    r->step[0] = 406;
    store(address, value);
    wait(100);
    r->q4_write_not_done[0] = load(address);
    faults |= fault ? 8 : 0;
    r->step[0] = 407;
    REG(clock + SET) = CLOCK_ENABLE;
    wait(2000);
    r->q4_done_clock[0] = (DONE >> bit) & 1;
    r->q4_read_done[0] = load(address);
    r->q4_faults[0] = faults;
}

// A character takes 16 * 20 * 10 = 3200 cycles
static void uart_start(uint32_t dma)
{
    REG(UART0 + 0x24) = 20;
    REG(UART0 + 0x28) = 0;
    REG(UART0 + 0x2c) = 0x70;  // 8 bits, FIFOs
    REG(UART0 + 0x48) = dma;
    REG(UART0 + 0x30) = 0x381; // Loopback, both directions
}

static void measure_q5_uart(volatile struct resets_results *r)
{
    volatile uint32_t *out = r->q5_uart;
    pulse(BIT_UART0);
    uart_start(0);
    REG(UART0 + 0x34) = 0; // Interrupts at 1/8
    REG(UART0 + 0x38) = 0x70;
    for (uint32_t i = 0; i < 16; ++i)
    {
        REG(UART0) = i;
    }
    wait(3200 * 6);
    out[0] = REG(UART0 + 0x18);
    out[1] = REG(UART0 + 0x3c);
    out[2] = REG(UART0 + 0x38);
    out[3] = pending(33);
    pulse(BIT_UART0);
    out[4] = REG(UART0 + 0x18);
    out[5] = REG(UART0 + 0x3c);
    out[6] = REG(UART0 + 0x38);
    out[7] = REG(UART0 + 0x30);
    out[8] = pending(33);
    out[9] = clear_pending(33);
    uart_start(0);
    wait(3200 * 20);
    uint32_t received = 0;
    while (!(REG(UART0 + 0x18) & 0x10))
    {
        (void)REG(UART0);
        ++received;
    }
    out[10] = received;
}

static void spi_start(void)
{
    REG(SPI0 + 0x10) = 254;
    REG(SPI0) = 7;
    REG(SPI0 + 4) = 3; // Loopback
}

static void measure_q5_spi(volatile struct resets_results *r)
{
    volatile uint32_t *out = r->q5_spi;
    pulse(BIT_SPI0);
    spi_start();
    REG(SPI0 + 0x14) = 0xf;
    for (uint32_t i = 0; i < 8; ++i)
    {
        REG(SPI0 + 8) = i;
    }
    wait(254 * 8 * 5);
    out[0] = REG(SPI0 + 0xc);
    out[1] = REG(SPI0 + 0x18);
    out[2] = REG(SPI0 + 0x14);
    out[3] = pending(31);
    pulse(BIT_SPI0);
    out[4] = REG(SPI0 + 0xc);
    out[5] = REG(SPI0 + 0x18);
    out[6] = REG(SPI0 + 0x14);
    out[7] = pending(31);
    out[8] = clear_pending(31);
    spi_start();
    wait(254 * 8 * 10);
    uint32_t received = 0;
    while (REG(SPI0 + 0xc) & 4)
    {
        (void)REG(SPI0 + 8);
        ++received;
    }
    out[9] = received;
}

static uint32_t source[4], destination[256];

static void measure_q5_dma(volatile struct resets_results *r)
{
    volatile uint32_t *out = r->q5_dma;
    pulse(BIT_DMA);
    source[0] = 0x12345678;
    for (uint32_t i = 0; i < 256; ++i)
    {
        destination[i] = 0;
    }
    REG(DMA + 0x440) = 1u << 16 | 1000; // A request in 1000 cycles
    REG(DMA + 0x404) = 1;
    REG(DMA + 0x408) = 1;               // Forced, so the line is high
    REG(DMA + 0x0) = (uint32_t)source;
    REG(DMA + 0x4) = (uint32_t)destination;
    REG(DMA + 0x8) = 200;
    REG(DMA + 0xc) = 59u << 17 | 1u << 6 | 2u << 2 | 1;
    wait(20000);
    out[0] = REG(DMA + 0x10);
    out[1] = REG(DMA + 0x8);
    out[2] = REG(DMA + 0x40c);
    out[3] = pending(10);
    pulse(BIT_DMA);
    out[4] = REG(DMA + 0x10);
    out[5] = REG(DMA + 0x8);
    out[6] = REG(DMA + 0x40c);
    out[7] = clear_pending(10);
    for (uint32_t i = 0; i < 256; ++i)
    {
        destination[i] = 0;
    }
    wait(20000);
    uint32_t written = 0;
    for (uint32_t i = 0; i < 256; ++i)
    {
        written += destination[i] != 0;
    }
    r->q5_dma_later[0] = written;
}

static void measure_q5_others(volatile struct resets_results *r)
{
    volatile uint32_t *out = r->q5_pwm;
    pulse(BIT_PWM);
    REG(PWM + 0xf8) = 1;
    REG(PWM + 0xfc) = 1;
    REG(PWM + 0x0) = 1;
    wait(5000);
    out[0] = REG(PWM + 0x8);
    out[1] = REG(PWM + 0x100);
    out[2] = pending(8);
    pulse(BIT_PWM);
    out[3] = REG(PWM + 0x8);
    out[4] = REG(PWM + 0xf0);
    out[5] = clear_pending(8);

    out = r->q5_timer;
    REG(TICKS + 0x1c) = 12;
    REG(TICKS + 0x18) = 1;
    pulse(BIT_TIMER0);
    REG(TIMER0 + 0x40) = 1;
    REG(TIMER0 + 0x44) = 1;
    REG(TIMER0 + 0x14) = 0x10000000;
    wait(200000);
    out[0] = REG(TIMER0 + 0x28);
    out[1] = REG(TIMER0 + 0x20);
    out[2] = REG(TIMER0 + 0x48);
    out[3] = pending(0);
    pulse(BIT_TIMER0);
    out[4] = REG(TIMER0 + 0x28);
    out[5] = REG(TIMER0 + 0x20);
    out[6] = REG(TIMER0 + 0x48);
    out[7] = clear_pending(0);
    REG(TICKS + 0x18) = 0;
}

static void measure_q6(volatile struct resets_results *r)
{
    pulse(BIT_DMA);
    pulse(BIT_UART0);
    uart_start(2);
    REG(DMA + 0x0) = (uint32_t)source;
    REG(DMA + 0x4) = UART0;
    REG(DMA + 0x8) = 200;
    REG(DMA + 0xc) = 28u << 17 | 1;
    wait(3200 * 5);
    r->q6_count[0] = REG(DMA + 0x8);
    REG(RESETS + SET) = 1u << BIT_UART0;
    r->q6_count[1] = REG(DMA + 0x8);
    wait(50000);
    r->q6_count[2] = REG(DMA + 0x8);
    uint32_t busy = (REG(DMA + 0x10) >> 26) & 1;
    release(BIT_UART0);
    r->q6_count[3] = REG(DMA + 0x8);
    wait(50000);
    r->q6_count[4] = REG(DMA + 0x8);
    busy |= ((REG(DMA + 0x10) >> 26) & 1) << 4;
    uart_start(2);
    wait(3200 * 5);
    r->q6_count[5] = REG(DMA + 0x8);
    busy |= ((REG(DMA + 0x10) >> 26) & 1) << 8;
    r->q6_busy[0] = busy;
    pulse(BIT_DMA);
}

// WDSEL has the same bits as RESET. A narrow write of RESET could reach JTAG or the QSPI pins
static void measure_q7(volatile struct resets_results *r)
{
    WDSEL = ~0u;
    r->q7_wdsel[0] = WDSEL;
    WDSEL = 0x10001;
    r->q7_wdsel[1] = WDSEL;
    REG(RESETS + 4 + SET) = 0x30;
    r->q7_wdsel[2] = WDSEL;
    REG(RESETS + 4 + XOR) = 0x11;
    r->q7_wdsel[3] = WDSEL;
    REG(RESETS + 4 + CLEAR) = 0x10000;
    r->q7_wdsel[4] = WDSEL;
    REG8(RESETS + 5) = 0x15;
    r->q7_wdsel[5] = WDSEL;
    WDSEL = 0;
    REG16(RESETS + 6) = 0x0a5a;
    r->q7_wdsel[6] = WDSEL;
    WDSEL = 0;
    uint32_t done = DONE;
    DONE = 0;
    r->q7_done[0] = DONE ^ done;
}

static uint32_t level(void)
{
    wait(2000);
    return (REG(SIO + 4) >> PIN) & 1;
}

static void measure_q8(volatile struct resets_results *r)
{
    const uint32_t pull_up = OD | 0x58; // IE, 4 mA, PUE
    PIN_CTRL = 0x1f;
    PAD = pull_up;
    r->q8_plain[1] = level();
    r->q8_plain[0] = PAD;
    hold(BIT_PADS);
    r->q8_plain[2] = load((uint32_t)&PAD);
    release(BIT_PADS);
    r->q8_plain[3] = PAD;

    PAD = pull_up;
    wait(2000);
    PAD = pull_up | ISO;
    r->q8_isolated[1] = level();
    r->q8_isolated[0] = PAD;
    pulse(BIT_PADS);
    uint32_t after = PAD;
    r->q8_isolated[2] = after;
    PAD = after | 0x40 | OD;
    r->q8_isolated[3] = level();
    PAD = (after | 0x40 | OD) & ~ISO;
    r->q8_isolated[4] = level();
    PAD = OD | 0x40;
}

// The bootrom sets ISO of all pads while PADS_BANK0 is in reset
static void measure_q8_in_reset(volatile struct resets_results *r)
{
    const uint32_t set = (uint32_t)&PAD + SET, clear = (uint32_t)&PAD + CLEAR;
    PAD = OD;
    hold(BIT_PADS);
    store(set, ISO);
    r->q8_in_reset[0] = load((uint32_t)&PAD);
    release(BIT_PADS);
    r->q8_in_reset[1] = PAD;
    PAD = OD | ISO;
    hold(BIT_PADS);
    store(clear, ISO);
    r->q8_in_reset[2] = load((uint32_t)&PAD);
    release(BIT_PADS);
    r->q8_in_reset[3] = PAD;
    PAD = OD | 0x40;
}

static void read_q9(volatile uint32_t *out)
{
    out[0] = PIN_CTRL;
    out[1] = PIN_STATUS;
    out[2] = (REG(IO + 0x230 + 8) >> 8) & 0xf;
    out[3] = (REG(IO + 0x248 + 8) >> 8) & 0xf;
    out[4] = (REG(SIO + 0x10) >> PIN) & 1;
    out[5] = (REG(SIO + 0x30) >> PIN) & 1;
    out[6] = pending(21);
}

static void measure_q9(volatile struct resets_results *r)
{
    PAD = OD | ISO | 0x4c; // Nothing leaves the pad
    wait(1000);
    REG(SIO + 0x18) = 1u << PIN;
    REG(SIO + 0x38) = 1u << PIN;
    PIN_CTRL = 5 | 2u << 16;
    wait(100);
    PIN_CTRL = 5 | 3u << 16; // An edge to high made by INOVER
    wait(100);
    REG(IO + 0x248 + 8) = 0xau << 8;
    wait(100);
    read_q9(r->q9_before);
    r->q9_pad[0] = PAD;
    pulse(BIT_IO);
    r->q9_pad[1] = PAD;
    read_q9(r->q9_after);
    r->q9_pending_cleared[0] = clear_pending(21);
    PIN_CTRL = 5;
    wait(100);
    r->q9_status[0] = PIN_STATUS;
    REG(SIO + 0x40) = 1u << PIN;
    REG(SIO + 0x20) = 1u << PIN;
    PIN_CTRL = 0x1f;
}

static void finish_q10(volatile struct resets_results *r, uint32_t rebooted)
{
    r->q10_rebooted[0] = rebooted;
    r->q10_resets[0] = RESET;
    r->q10_resets[1] = WDSEL;
    r->q10_resets[2] = DONE;
    r->q10_watchdog[0] = REG(WATCHDOG);
    r->q10_watchdog[1] = REG(WATCHDOG + 8);
    if (!rebooted)
    {
        r->q10_regs[0] = REG(PWM + 0x10);
        r->q10_regs[1] = REG(PWM + 0xf0);
        r->q10_regs[2] = REG(UART0 + 0x24);
        r->q10_regs[3] = REG(UART0 + 0x30);
        r->q10_regs[4] = REG(DMA + 0x0);
    }
    r->done = RESETS_QUESTIONS_DONE;
}

// SRAM and the scratch registers are kept by a reboot
__attribute__((noreturn, used)) static void rebooted_main(void)
{
    finish_q10(results, 1);
    for (;;)
    {
        __asm volatile("nop");
    }
}

static void measure_q10(volatile struct resets_results *r, uint32_t psm, uint32_t wdsel, uint32_t control, uint32_t tick)
{
    uint32_t pc = (uint32_t)rebooted_main | 1;
    REG(WATCHDOG) = 0;
    REG(WATCHDOG + 0x1c) = 0xb007c0d3;
    REG(WATCHDOG + 0x20) = pc ^ 0x4ff83f2d;
    REG(WATCHDOG + 0x24) = 0x20040000;
    REG(WATCHDOG + 0x28) = pc;
    REG(0x40018008) = psm;
    REG(0x40100030) = 0x5afe0000;
    WDSEL = wdsel;
    REG(PWM + 0x10) = 0x1234;
    REG(PWM + 0xf0) = 1;
    REG(UART0 + 0x24) = 67;
    REG(UART0 + 0x30) = 0x301;
    REG(DMA + 0x0) = 0x20000000;
    REG(TICKS + 0x30) = 0;
    REG(TICKS + 0x34) = 12;
    REG(TICKS + 0x30) = tick;
    wait(1000);
    REG(WATCHDOG + 4) = 1000;
    REG(WATCHDOG) = control;
    uint32_t done = ~0u;
    for (uint32_t i = 0; i < 20000; ++i)
    {
        done &= DONE;
    }
    wait(1000000);
    r->q10_done_early[0] = done;
    if (!tick)
    {
        uint32_t rest[3];
        uint32_t before[3] = {RESET, WDSEL, DONE};
        pulse(BIT_PWM);
        rest[0] = DONE;
        REG(TICKS + 0x30) = 1;
        wait(100000);
        rest[1] = DONE;
        pulse(BIT_PWM);
        rest[2] = DONE;
        for (uint32_t i = 0; i < 3; ++i)
        {
            r->q10_held[i] = rest[i];
        }
        finish_q10(r, 0);
        for (uint32_t i = 0; i < 3; ++i)
        {
            r->q10_resets[i] = before[i];
        }
        return;
    }
    finish_q10(r, 0);
}

struct pattern
{
    uint32_t offset, value;
};

static const struct pattern adc_pattern[] = {{0x0, 0x3000}, {0x8, 0x1}, {0x10, 0x12345}, {0x18, 1}, {0x1c, 1}};
static const struct pattern uart_pattern[] = {{0x24, 67}, {0x28, 5}, {0x2c, 0x70}, {0x30, 0x380}, {0x34, 9}, {0x38, 0x7f2}, {0x48, 7}};
static const struct pattern spi_pattern[] = {{0x0, 0x3c7}, {0x4, 5}, {0x10, 6}, {0x14, 0xf}, {0x24, 3}};
static const struct pattern pwm_pattern[] = {{0x4, 0x123}, {0x8, 0x77}, {0xc, 0x50006}, {0x10, 0x1234}, {0x0, 0x70}, {0xf8, 0xff}, {0xfc, 0xa}, {0x104, 3}, {0x108, 5}};
static const struct pattern timer_pattern[] = {{0x10, 0x10000000}, {0x1c, 0x20000000}, {0x2c, 0}, {0x30, 1}, {0x38, 1}, {0x40, 5}, {0x44, 0xa}};
static const struct pattern dma_pattern[] = {{0x0, 0x20000010}, {0x4, 0x20000020}, {0x8, 77}, {0x10, 0x35a54}, {0x40, 0x20000030},
    {0x404, 0xff}, {0x414, 0x5a}, {0x440, 0x12345}, {0x44c, 0x54321}, {0x454, 0x2a}, {0x458, 0xcafe1234}};
static const struct pattern pio_pattern[] = {{0x0, 0}, {0x38, 0x5}, {0xc8, 0x20000}, {0xcc, 0x12000}, {0xd0, 0x20000}, {0xdc, 0x14000000}, {0x170, 0xff}, {0x174, 1}};
static const struct pattern i2c_pattern[] = {{0x0, 0x67}, {0x4, 0x33}, {0x8, 0x44}, {0x14, 100}, {0x18, 200}, {0x30, 0x55}, {0x38, 3}, {0x3c, 4}, {0x88, 3}};
static const struct pattern pll_pattern[] = {{0x0, 2}, {0x8, 100}, {0xc, 0x52000}};
static const struct pattern io_pattern[] = {{8 * PIN + 4, 0x25005}, {0x248, 0x5}, {0x278, 0xa}, {0x290, 3}, {0x2c0, 1}};

static void measure_q11_block(volatile uint32_t *out, uint32_t bit, uint32_t base, const struct pattern *pattern, uint32_t count)
{
    uint32_t clean[16], changed = 0, survivors = 0, first = 0;
    pulse(bit);
    for (uint32_t i = 0; i < count; ++i)
    {
        clean[i] = REG(base + pattern[i].offset);
    }
    for (uint32_t i = 0; i < count; ++i)
    {
        REG(base + pattern[i].offset) = pattern[i].value;
    }
    wait(200);
    for (uint32_t i = 0; i < count; ++i)
    {
        changed |= (REG(base + pattern[i].offset) != clean[i] ? 1u : 0) << i;
    }
    pulse(bit);
    for (uint32_t i = 0; i < count; ++i)
    {
        if (REG(base + pattern[i].offset) != clean[i])
        {
            first = survivors ? first : pattern[i].offset;
            survivors |= 1u << i;
        }
    }
    out[0] = changed;
    out[1] = survivors;
    out[2] = first;
}

static void measure_q11(volatile struct resets_results *r)
{
    volatile uint32_t *out = r->q11;
#define BLOCK(bit, base, pattern)                                                                \
    r->step[0] = 1100 + bit;                                                                     \
    measure_q11_block(out, bit, base, pattern, sizeof(pattern) / sizeof(pattern[0]));             \
    out += 3;
    BLOCK(BIT_ADC, ADC, adc_pattern)
    BLOCK(BIT_UART0, UART0, uart_pattern)
    BLOCK(BIT_SPI0, SPI0, spi_pattern)
    BLOCK(BIT_PWM, PWM, pwm_pattern)
    BLOCK(BIT_TIMER0, TIMER0, timer_pattern)
    BLOCK(BIT_DMA, DMA, dma_pattern)
    BLOCK(BIT_PIO0, PIO0, pio_pattern)
    BLOCK(BIT_I2C0, I2C0, i2c_pattern)
    BLOCK(BIT_PLL_USB, PLL_USB, pll_pattern)
    PAD = OD | ISO;
    BLOCK(BIT_IO, IO, io_pattern)
}

// A DMA channel fills the FIFO of a stopped state machine, which drives the pin and an interrupt. Then PIO0 is reset
static void measure_q12(volatile struct resets_results *r)
{
    pulse(BIT_DMA);
    pulse(BIT_PIO0);
    PAD = OD | 0x40;
    PIN_CTRL = 6;                                      // PIO0
    REG(PIO0 + 0xdc) = 1u << 26 | (uint32_t)PIN << 5;  // SM0: one SET pin
    REG(PIO0 + 0xd8) = 0xe081;                         // set pindirs, 1
    wait(50);
    REG(PIO0 + 0xd8) = 0xe001;                         // set pins, 1
    REG(PIO0 + 0x170) = 1u << 8;
    REG(PIO0 + 0x34) = 1;                              // Flag 0
    source[0] = 0x12345678;
    REG(DMA + 0x0) = (uint32_t)source;
    REG(DMA + 0x4) = PIO0 + 0x10;
    REG(DMA + 0x8) = 200;
    REG(DMA + 0xc) = 2u << 2 | 1;                      // Words, DREQ 0 is TXF0 of PIO0
    wait(5000);
    r->q12_status[0] = PIN_STATUS;
    r->q12_pio[0] = REG(PIO0 + 0x178);
    r->q12_pio[1] = REG(PIO0 + 0x0c);
    r->q12_pio[2] = pending(15);
    r->q12_count[0] = REG(DMA + 0x8);
    REG(RESETS + SET) = 1u << BIT_PIO0;
    r->q12_count[1] = REG(DMA + 0x8);
    wait(50000);
    r->q12_count[2] = REG(DMA + 0x8);
    r->q12_status[1] = PIN_STATUS;
    uint32_t busy = (REG(DMA + 0x10) >> 26) & 1;
    release(BIT_PIO0);
    r->q12_count[3] = REG(DMA + 0x8);
    wait(50000);
    r->q12_count[4] = REG(DMA + 0x8);
    busy |= ((REG(DMA + 0x10) >> 26) & 1) << 4;
    r->q12_status[2] = PIN_STATUS;
    r->q12_pio[3] = REG(PIO0 + 0x178);
    r->q12_pio[4] = REG(PIO0 + 0x0c);
    r->q12_pio[5] = REG(PIO0 + 0x0);
    r->q12_pio[6] = clear_pending(15);
    REG(PIO0 + 0x48) = 0x80a0;                         // pull block, all the time
    REG(PIO0 + 0xcc) = 0;
    REG(PIO0 + 0x0) = 1;
    wait(50000);
    r->q12_count[5] = REG(DMA + 0x8);
    busy |= ((REG(DMA + 0x10) >> 26) & 1) << 8;
    r->q12_busy[0] = busy;
    pulse(BIT_DMA);
    pulse(BIT_PIO0);
    PIN_CTRL = 0x1f;
}

static void use_neighbour(void)
{
    REG(PIO0 + 0xd8) = 0xc01a;              // irq next set 2
    wait(100);
    REG(PIO0) = 1u << 24 | 1u << 20;        // NEXTPREV_SM_ENABLE, NEXT_PIO_MASK
    wait(100);
}

// PIO0 controls PIO1, which is in reset or not
static void measure_q13(volatile struct resets_results *r)
{
    pulse(BIT_PIO0);
    pulse(BIT_PIO1);
    use_neighbour();
    r->q13_running[0] = REG(PIO1);
    r->q13_running[1] = REG(PIO1 + 0x30);
    pulse(BIT_PIO0);
    pulse(BIT_PIO1);
    hold(BIT_PIO1);
    use_neighbour();
    r->q13_in_reset[0] = REG(PIO1);
    r->q13_in_reset[1] = REG(PIO1 + 0x30);
    release(BIT_PIO1);
    r->q13_in_reset[2] = REG(PIO1);
    r->q13_in_reset[3] = REG(PIO1 + 0x30);
    pulse(BIT_PIO0);
    pulse(BIT_PIO1);
}

// The pad is pulled up and inverted for the interrupts, so the reset of IO_BANK0 makes a rising edge. No output is enabled
static void measure_q14(volatile uint32_t *result, uint32_t enable)
{
    PAD = OD | 0x48;
    result[3] = 0;
    for (uint32_t i = 0; i < 100; ++i)
    {
        pulse(BIT_IO);
        PIN_CTRL = 1u << 28 | 1u << 16 | 0x1f;    // IRQOVER, INOVER: inverted
        wait(50);
        REG(IO + 0x238) = 0xf00;                  // Edges of GPIO18
        REG(IO + 0x250) = enable << 8;
        wait(50);
        clear_pending(21);
        result[0] = (REG(IO + 0x238) >> 8) & 0xf;
        result[1] = pending(21);
        pulse(BIT_IO);
        result[2] = (REG(IO + 0x238) >> 8) & 0xf;
        result[3] += pending(21);
    }
    clear_pending(21);
    PAD = OD | 0x40;
}

void resets_measure(volatile struct resets_results *r, uint32_t case_id)
{
    results = r;
    r->q1_reset[0] = RESET;
    r->q1_wdsel[0] = WDSEL;
    r->q1_done[0] = DONE;
    r->cpuid = REG(0xe000ed00);
    r->case_id[0] = case_id;
    prepare();
    if (case_id == 0)
    {
        measure_q1(r);
        release_all();
        measure_q7(r);
        measure_q2(r, ALL & ~NEVER & ~HANGS);
    }
    release_all();
    switch (case_id)
    {
    case 1:
        measure_q5_uart(r);
        measure_q5_spi(r);
        measure_q5_dma(r);
        measure_q5_others(r);
        r->step[0] = 600;
        measure_q6(r);
        r->step[0] = 800;
        measure_q8(r);
        measure_q8_in_reset(r);
        r->step[0] = 900;
        measure_q9(r);
        release_all();
        measure_q11(r);
        break;
    case 2:
        measure_q4(r, BIT_UART0, CLK_PERI, UART0 + 0x24, 67);
        break;
    case 3:
        measure_q4(r, BIT_SPI0, CLK_PERI, SPI0 + 0x10, 4);
        break;
    case 4:
        measure_q4(r, BIT_ADC, CLK_ADC, ADC + 0x10, 0x1000);
        break;
    case 5: // Every stage of the PSM, as the SDK: what the bootrom has released when a vector starts
        measure_q10(r, 0x01fffff3, 1u << BIT_PWM, 1u << 31, 1);
        break;
    case 6:
        measure_q10(r, 0, 1u << BIT_PWM, 1u << 31, 1);
        break;
    case 7:
        measure_q10(r, 0, 1u << BIT_PWM, 1u << 30, 1);
        break;
    case 8:
        measure_q10(r, 0, 1u << BIT_PWM, 1u << 31, 0);
        break;
    case 9:
        measure_q10(r, 0, 1u << BIT_PWM | 1u << BIT_DMA, 1u << 31, 1);
        break;
    case 10: // Only the processors, they are after RESETS
        measure_q10(r, 3u << 23, 0, 1u << 31, 1);
        break;
    case 12: // TBMAN
        measure_q2(r, 1u << 22);
        break;
    case 13: // BUSCTRL, last: the chip may need the rescue reset after it
        measure_q2(r, 1u << 1);
        break;
    case 14:
        measure_q12(r);
        break;
    case 15:
        measure_q13(r);
        break;
    case 16:
        measure_q14(r->q14_level, 2);
        measure_q14(r->q14_edge, 8);
        break;
    default: // 20 + number of the block: read, 40 + number: write
        if (case_id >= 20 && case_id < 20 + RESETS_BLOCKS)
        {
            measure_q3(r, case_id - 20, 0);
        }
        else if (case_id >= 40 && case_id < 40 + RESETS_BLOCKS)
        {
            measure_q3(r, case_id - 40, 1);
        }
        break;
    }
    r->done = RESETS_QUESTIONS_DONE;
}
