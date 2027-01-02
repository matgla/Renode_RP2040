/**
 * dma_bus_questions.c
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

// Questions about the DMA that the datasheets leave open: clocks of a transfer, order of the channels with HIGH_PRIORITY, FIFO_LEVELS,
// and what is left in the registers after a bus error.
//
// The DMA takes the times itself: a channel copies the counter of a PWM slice, which counts clk_sys. The processor sleeps meanwhile,
// so it does not use the bus. No wires and no pins are needed. Uses only registers, and SRAM that the program does not use.

#include "dma_bus_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define XOR 0x1000u
#define SET 0x2000u
#define CLEAR 0x3000u

#if defined(PICO_RP2350) || defined(CHIP_RP2350)
#define RESETS 0x40020000u
#define RESET_SPI0 (1u << 18)
#define RESET_MASK (1u << 2 | 1u << 11 | 1u << 16 | 1u << 23 | 1u << 26) // DMA, PIO0, PWM, TIMER0, UART0
#define PWM 0x400a8000u
#define TIMER_RAW 0x400b0028u
#define UART_FLAGS 0x40070018u
#define IO_STATUS 0x40028000u
#define SPI0 0x40080000u
#define DMA_COMMON 0x450u
#define INCR_WRITE (1u << 6)
#define CHAIN 13
#define TREQ 17
#define BUSY (1u << 26)
#define SCRATCH 0x20080000u
#define SRAM_END 0x20082000u
#define OTHER_BANKS 0x20060000u
#else
#define RESETS 0x4000c000u
#define RESET_SPI0 (1u << 16)
#define RESET_MASK (1u << 2 | 1u << 10 | 1u << 14 | 1u << 21 | 1u << 22)
#define PWM 0x40050000u
#define TIMER_RAW 0x40054028u
#define UART_FLAGS 0x40034018u
#define IO_STATUS 0x40014000u
#define SPI0 0x4003c000u
#define DMA_COMMON 0x430u
#define INCR_WRITE (1u << 5)
#define CHAIN 11
#define TREQ 15
#define BUSY (1u << 24)
#define SCRATCH 0x20040000u
#define SRAM_END 0x20042000u
#define OTHER_BANKS 0x20030000u
#endif

#define DMA 0x50000000u
#define READ_ADDR(n) REG(DMA + 0x40u * (n) + 0x00u)
#define WRITE_ADDR(n) REG(DMA + 0x40u * (n) + 0x04u)
#define COUNT(n) REG(DMA + 0x40u * (n) + 0x08u)
#define CTRL_TRIG(n) REG(DMA + 0x40u * (n) + 0x0cu)
#define CTRL(n) REG(DMA + 0x40u * (n) + 0x10u)
#define INTR REG(DMA + 0x400u)
#define TRIGGER REG(DMA + DMA_COMMON)
#define SNIFF_DATA (DMA + DMA_COMMON + 0x08u)
#define FIFO_LEVELS (DMA + DMA_COMMON + 0x10u)
#define CHAN_ABORT REG(DMA + DMA_COMMON + 0x14u)
#define N_CHANNELS (DMA + DMA_COMMON + 0x18u)
#define ENABLE 1u
#define HIGH_PRIORITY (1u << 1)
#define WORD (2u << 2)
#define INCR_READ (1u << 4)
#define COPY (INCR_READ | INCR_WRITE)
#define ERRORS (3u << 29)

#define PIO0 0x50200000u
#define PWM_COUNTER (PWM + 0x08u) // Slice 0
#define PWM_COMPARE (PWM + 0x20u) // Slice 1, not running
#define ROM 0x00000000u

#define SOURCE 0x20010000u
#define DESTINATION 0x20018000u
#define STAMPS 0x20020000u
#define RESULTS 0x20024000u // Number of results, then pointer to the name and value of each

#define SYST_CSR REG(0xe000e010u)
#define SYST_RVR REG(0xe000e014u)
#define SYST_CVR REG(0xe000e018u)
#define ICSR REG(0xe000ed04u)
#define PENDSTCLR (1u << 25)
#define PENDSTSET (1u << 26)

#define ELEMENTS(array) (sizeof(array) / sizeof((array)[0]))

typedef void (*report_t)(const char *name, uint32_t value);

// Interrupts are masked during the measurements, so the results are reported after all of them
static void keep(const char *name, uint32_t value)
{
    uint32_t count = REG(RESULTS);
    REG(RESULTS + 4u + 8u * count) = (uint32_t)(uintptr_t)name;
    REG(RESULTS + 8u + 8u * count) = value;
    REG(RESULTS) = count + 1u;
}

// 12000 clocks are more than any question needs. The interrupt is pending but masked, it only ends the sleep
static void rest(void)
{
    SYST_RVR = 12000u;
    SYST_CVR = 0;
    ICSR = PENDSTCLR;
    SYST_CSR = 7;
    while ((ICSR & PENDSTSET) == 0)
    {
        __asm volatile("wfi");
    }
    SYST_CSR = 4;
    ICSR = PENDSTCLR;
}

static void setup(uint32_t n, uint32_t from, uint32_t to, uint32_t count, uint32_t control, uint32_t next)
{
    READ_ADDR(n) = from;
    WRITE_ADDR(n) = to;
    COUNT(n) = count;
    CTRL(n) = control | ENABLE | next << CHAIN | 0x3fu << TREQ;
}

// Clocks from the time read before the transfers to the one read after them
static uint32_t clocks(uint32_t from, uint32_t to, uint32_t control, uint32_t count)
{
    setup(0, PWM_COUNTER, STAMPS, 1, WORD, 1);
    setup(1, from, to, count, control, 2);
    setup(2, PWM_COUNTER, STAMPS + 4u, 1, WORD, 2);
    TRIGGER = 1;
    rest();
    return (REG(STAMPS + 4u) - REG(STAMPS)) & 0xffffu;
}

// 15:0 clocks of 64 transfers with the start and the end, 31:16 clocks of 256 more transfers
static uint32_t speed(uint32_t from, uint32_t to, uint32_t control)
{
    uint32_t few = clocks(from, to, control, 64);
    return (clocks(from, to, control, 320) - few) << 16 | few;
}

static void speed_questions(report_t out)
{
    out("speed_ram_to_ram", speed(SOURCE, DESTINATION, WORD | COPY));
    out("speed_ram_to_next_bank", speed(SOURCE, DESTINATION + 4u, WORD | COPY));
    out("speed_ram_to_second_bank", speed(SOURCE, DESTINATION + 8u, WORD | COPY));
    out("speed_ram_to_third_bank", speed(SOURCE, DESTINATION + 12u, WORD | COPY));
    out("speed_ram_to_other_banks", speed(SOURCE, OTHER_BANKS, WORD | COPY));
    out("speed_ram_to_scratch", speed(SOURCE, SCRATCH, WORD | COPY));
    out("speed_scratch_to_scratch", speed(SCRATCH, SCRATCH + 0x800u, WORD | COPY));
    out("speed_ram_bytes", speed(SOURCE, DESTINATION, COPY));
    out("speed_ram_halfwords", speed(SOURCE, DESTINATION, 1u << 2 | COPY));
    out("speed_ram_fill", speed(SOURCE, DESTINATION, WORD | INCR_WRITE));
    out("speed_rom_to_ram", speed(ROM, DESTINATION, WORD | COPY));
    out("speed_pwm_to_ram", speed(PWM_COUNTER, DESTINATION, WORD | INCR_WRITE));
    out("speed_ram_to_pwm", speed(SOURCE, PWM_COMPARE, WORD | INCR_READ));
    out("speed_pwm_to_pwm", speed(PWM_COUNTER, PWM_COMPARE, WORD));
    out("speed_uart_to_ram", speed(UART_FLAGS, DESTINATION, WORD | INCR_WRITE));
    out("speed_timer_to_ram", speed(TIMER_RAW, DESTINATION, WORD | INCR_WRITE));
    out("speed_io_to_ram", speed(IO_STATUS, DESTINATION, WORD | INCR_WRITE));
    out("speed_pio_to_ram", speed(PIO0 + 4u, DESTINATION, WORD | INCR_WRITE));
    out("speed_ram_to_pio", speed(SCRATCH, PIO0 + 0x34u, WORD));
    out("speed_dma_to_ram", speed(N_CHANNELS, DESTINATION, WORD | INCR_WRITE));
    out("speed_ram_to_dma", speed(SOURCE, SNIFF_DATA, WORD | INCR_READ));
}

// Channels 0-3 copy the counter at the same time. The times tell the order of the reads
static void order_questions(report_t out)
{
    static const uint8_t high[] = {0x0, 0x1, 0x4, 0x3, 0x9, 0x7, 0xf};
    static const char *const names[][4] = {
        {"order_0000_first", "order_0000_second", "order_0000_last", "order_0000_clocks"},
        {"order_0001_first", "order_0001_second", "order_0001_last", "order_0001_clocks"},
        {"order_0100_first", "order_0100_second", "order_0100_last", "order_0100_clocks"},
        {"order_0011_first", "order_0011_second", "order_0011_last", "order_0011_clocks"},
        {"order_1001_first", "order_1001_second", "order_1001_last", "order_1001_clocks"},
        {"order_0111_first", "order_0111_second", "order_0111_last", "order_0111_clocks"},
        {"order_1111_first", "order_1111_second", "order_1111_last", "order_1111_clocks"},
    };
    for (uint32_t i = 0; i < ELEMENTS(high); ++i)
    {
        for (uint32_t n = 0; n < 4u; ++n)
        {
            setup(n, PWM_COUNTER, STAMPS + 0x100u * n, 32, WORD | INCR_WRITE | ((high[i] >> n & 1u) != 0 ? HIGH_PRIORITY : 0), n);
        }
        TRIGGER = 0xf;
        rest();

        uint32_t next[4];
        uint32_t order[3];
        for (uint32_t n = 0; n < 4u; ++n)
        {
            next[n] = 0;
            order[n % 3u] = 0;
        }
        uint32_t start = REG(STAMPS);
        for (uint32_t n = 1; n < 4u; ++n)
        {
            uint32_t first = REG(STAMPS + 0x100u * n);
            start = ((first - start) & 0x8000u) != 0 ? first : start;
        }
        uint32_t last = 0;
        uint32_t shortest = 0xffffu;
        uint32_t longest = 0;
        for (uint32_t position = 0; position < 128u; ++position)
        {
            uint32_t selected = 0;
            uint32_t time = 0x10000u;
            for (uint32_t n = 0; n < 4u; ++n)
            {
                if (next[n] < 32u)
                {
                    uint32_t stamp = (REG(STAMPS + 0x100u * n + 4u * next[n]) - start) & 0xffffu;
                    if (stamp < time)
                    {
                        time = stamp;
                        selected = n;
                    }
                }
            }
            ++next[selected];
            // The first read is in the upper bits
            uint32_t group = position < 32u ? position / 16u : 2u;
            if (position < 32u || position >= 112u)
            {
                order[group] = order[group] << 2 | selected;
            }
            if (position != 0)
            {
                shortest = time - last < shortest ? time - last : shortest;
                longest = time - last > longest ? time - last : longest;
            }
            last = time;
        }
        out(names[i][0], order[0]);
        out(names[i][1], order[1]);
        out(names[i][2], order[2]);
        out(names[i][3], longest << 24 | shortest << 16 | last);
    }
}

// Channel 0 copies 64 words, channels 1-3 copy 200. What have they done when channel 0 is ready?
static void share_questions(report_t out)
{
    static const uint8_t high[] = {0x0, 0x1, 0x3, 0x2, 0xe};
    static const char *const names[] = {"share_0000", "share_0001", "share_0011", "share_0010", "share_1110"};
    for (uint32_t i = 0; i < ELEMENTS(high); ++i)
    {
        for (uint32_t n = 0; n < 4u; ++n)
        {
            setup(n, SOURCE + 0x1000u * n, DESTINATION + 0x1000u * n + 4u, n == 0 ? 64 : 200,
                WORD | COPY | ((high[i] >> n & 1u) != 0 ? HIGH_PRIORITY : 0), n == 0 ? 4 : n);
        }
        for (uint32_t n = 1; n < 4u; ++n)
        {
            setup(3u + n, DMA + 0x40u * n + 0x08u, STAMPS + 4u * n, 1, WORD | HIGH_PRIORITY, n == 3u ? 6 : 4u + n);
        }
        TRIGGER = 0xf;
        rest();
        out(names[i], (200u - REG(STAMPS + 4u)) << 16 | (200u - REG(STAMPS + 8u)) << 8 | (200u - REG(STAMPS + 12u)));
    }
}

// Channel 0 copies FIFO_LEVELS while channel 1 works
static void level_questions(report_t out)
{
    static const char *const names[][3] = {
        {"levels_alone_low", "levels_alone_high", "levels_alone_values"},
        {"levels_ram_low", "levels_ram_high", "levels_ram_values"},
        {"levels_to_pwm_low", "levels_to_pwm_high", "levels_to_pwm_values"},
        {"levels_from_pwm_low", "levels_from_pwm_high", "levels_from_pwm_values"},
        {"levels_pwm_to_pwm_low", "levels_pwm_to_pwm_high", "levels_pwm_to_pwm_values"},
    };
    static const uint32_t from[] = {0, SOURCE, SOURCE, PWM_COUNTER, PWM_COUNTER};
    static const uint32_t to[] = {0, DESTINATION, PWM_COMPARE, DESTINATION, PWM_COMPARE};
    static const uint32_t step[] = {0, COPY, INCR_READ, INCR_WRITE, 0};
    out("levels_idle", REG(FIFO_LEVELS));
    for (uint32_t i = 0; i < ELEMENTS(from); ++i)
    {
        setup(0, FIFO_LEVELS, STAMPS, 48, WORD | INCR_WRITE, 0);
        setup(1, from[i], to[i], 400, WORD | step[i], 1);
        TRIGGER = i == 0 ? 1 : 3;
        rest();
        uint32_t low = 0xffffffu;
        uint32_t high = 0;
        uint32_t values = 0;
        for (uint32_t n = 0; n < 48u; ++n)
        {
            uint32_t value = REG(STAMPS + 4u * n);
            for (uint32_t shift = 0; shift < 24u; shift += 8u)
            {
                uint32_t mask = 0xffu << shift;
                low = (value & mask) < (low & mask) ? (low & ~mask) | (value & mask) : low;
                high = (value & mask) > (high & mask) ? (high & ~mask) | (value & mask) : high;
            }
            // Two of them in a row: read, write and data level
            if (n >= 20u && n < 22u)
            {
                values = values << 12 | (value >> 16 & 0xfu) << 8 | (value >> 8 & 0xfu) << 4 | (value & 0xfu);
            }
        }
        out(names[i][0], low);
        out(names[i][1], high);
        out(names[i][2], values);
    }
}

// 31:29 error bits of CTRL, 27 BUSY, 26 INTR, 25 the next channel has started,
// 23:16 and 15:8 words that the read and the write address have moved, 7:0 transfers left
static uint32_t result(uint32_t from, uint32_t to)
{
    uint32_t control = CTRL(0);
    return (control & 7u << 29) | ((control & BUSY) != 0 ? 1u << 27 : 0) | (INTR & 1u) << 26 | (REG(STAMPS) != 0 ? 1u << 25 : 0)
        | ((READ_ADDR(0) - from) >> 2 & 0xffu) << 16 | ((WRITE_ADDR(0) - to) >> 2 & 0xffu) << 8 | (COUNT(0) & 0xffu);
}

static uint32_t transfer(uint32_t from, uint32_t to)
{
    INTR = 0xffffu;
    REG(STAMPS) = 0;
    REG(STAMPS + 4u) = 1;
    setup(0, from, to, 8, WORD | COPY, 1);
    setup(1, STAMPS + 4u, STAMPS, 1, WORD, 1);
    TRIGGER = 1;
    rest();
    return result(from, to);
}

static void clear_errors(void)
{
    CTRL(0) = CTRL(0) | ERRORS;
    CHAN_ABORT = 1;
    rest();
}

static uint32_t count_words(uint32_t address, uint32_t value)
{
    uint32_t count = 0;
    for (uint32_t i = 0; i < 8u; ++i)
    {
        count += REG(address + 4u * i) == value + i ? 1u : 0;
    }
    return count;
}

typedef struct
{
    const char *name;
    uint32_t address;
} place_t;

static void error_questions(report_t out)
{
    static const place_t reads[] = {
        {"read_sram", SOURCE},
        {"read_rom", ROM},
        {"read_sram_end", SRAM_END},
        {"read_sram_end_4", SRAM_END - 4u},
        {"read_sram_end_12", SRAM_END - 12u},
        {"read_sram_end_20", SRAM_END - 20u},
        {"read_30000000", 0x30000000u},
        {"read_60000000", 0x60000000u},
        {"read_sio", 0xd0000000u},
        {"read_ppb", 0xe000e010u},
        {"read_50800000", 0x50800000u},
        {"read_5ff00000", 0x5ff00000u},
        {"read_40200000", 0x40200000u},
        {"read_4ff00000", 0x4ff00000u},
#if defined(PICO_RP2350) || defined(CHIP_RP2350)
        {"read_rom_end", 0x00008000u},
        {"read_40110000", 0x40110000u},
        {"read_40118000", 0x40118000u},
        {"read_40128000", 0x40128000u},
        {"read_40150000", 0x40150000u},
        {"read_40168000", 0x40168000u},
        {"read_powman", 0x40100000u},
        {"read_accessctrl", 0x40060000u},
        {"read_bootram", 0x400e0000u},
        {"read_d0020000", 0xd0020000u},
#else
        {"read_rom_end", 0x00004000u},
        {"read_40070000", 0x40070000u},
        {"read_50500000", 0x50500000u},
#endif
    };
    static const place_t writes[] = {
        {"write_sram", DESTINATION},
        {"write_rom", ROM},
        {"write_sram_end", SRAM_END},
        {"write_sram_end_4", SRAM_END - 4u},
        {"write_sram_end_12", SRAM_END - 12u},
        {"write_sram_end_20", SRAM_END - 20u},
        {"write_30000000", 0x30000000u},
        {"write_60000000", 0x60000000u},
        {"write_50800000", 0x50800000u},
        {"write_40200000", 0x40200000u},
    };
    for (uint32_t i = 0; i < ELEMENTS(reads); ++i)
    {
        out(reads[i].name, transfer(reads[i].address, DESTINATION));
        clear_errors();
    }
    for (uint32_t i = 0; i < 64u; ++i)
    {
        REG(SOURCE + 0x100u + 4u * i) = 0;
    }
    for (uint32_t i = 0; i < ELEMENTS(writes); ++i)
    {
        out(writes[i].name, transfer(SOURCE + 0x100u, writes[i].address));
        clear_errors();
    }
    out("both_sram_end", transfer(SRAM_END, SRAM_END));
    clear_errors();

    // How many of the words before the bad address arrive
    for (uint32_t i = 0; i < 5u; ++i)
    {
        REG(SRAM_END - 20u + 4u * i) = 0x100u + i;
    }
    for (uint32_t i = 0; i < 8u; ++i)
    {
        REG(DESTINATION + 4u * i) = 0;
    }
    transfer(SRAM_END - 20u, DESTINATION);
    out("words_before_read_error", count_words(DESTINATION, 0x100u));

    // A start without and with clearing the flags
    REG(STAMPS) = 0;
    setup(0, SOURCE, DESTINATION, 8, WORD | COPY, 1);
    out("error_kept_by_setup", CTRL(0) & 7u << 29);
    INTR = 0xffffu;
    TRIGGER = 1;
    rest();
    out("start_with_error", result(SOURCE, DESTINATION));
    CTRL(0) = CTRL(0) | ERRORS;
    rest();
    out("cleared", result(SOURCE, DESTINATION));
    TRIGGER = 1;
    rest();
    out("start_after_clear", result(SOURCE, DESTINATION));
    clear_errors();

    for (uint32_t i = 0; i < 8u; ++i)
    {
        REG(SOURCE + 4u * i) = 0x200u + i;
        REG(SRAM_END - 32u + 4u * i) = 0;
    }
    transfer(SOURCE, SRAM_END - 20u);
    out("words_before_write_error", count_words(SRAM_END - 20u, 0x200u));
    clear_errors();

    // A peripheral in reset
    uint32_t working = REG(RESETS) & RESET_SPI0;
    REG(RESETS + SET) = RESET_SPI0;
    out("read_in_reset", transfer(SPI0, DESTINATION));
    clear_errors();
    out("write_in_reset", transfer(SOURCE + 0x100u, SPI0));
    clear_errors();
    if (working == 0)
    {
        REG(RESETS + CLEAR) = RESET_SPI0;
    }
}

void dma_bus_measure(void (*report)(const char *name, uint32_t value))
{
    uint32_t masked;
    __asm volatile("mrs %0, primask\n cpsid i" : "=r"(masked));
    REG(RESETS + SET) = 1u << 2;
    REG(RESETS + CLEAR) = RESET_MASK;
    while ((~REG(RESETS + 8u) & RESET_MASK) != 0)
    {
    }
    // Slice 0 counts clk_sys
    REG(PWM + 0x04u) = 1u << 4;
    REG(PWM + 0x10u) = 0xffffu;
    REG(PWM) = 1;
    for (uint32_t i = 0; i < 0x1000u; ++i)
    {
        REG(SOURCE + 4u * i) = i;
    }
    for (uint32_t i = 0; i < 0x400u; ++i)
    {
        REG(SCRATCH + 4u * i) = 0;
    }

    REG(RESULTS) = 0;
    speed_questions(keep);
    order_questions(keep);
    share_questions(keep);
    level_questions(keep);

    // The stack of the SDK begins at the end of the SRAM
    for (uint32_t i = 0; i < 8u; ++i)
    {
        REG(STAMPS + 0x1000u + 4u * i) = REG(SRAM_END - 32u + 4u * i);
    }
    error_questions(keep);
    for (uint32_t i = 0; i < 8u; ++i)
    {
        REG(SRAM_END - 32u + 4u * i) = REG(STAMPS + 0x1000u + 4u * i);
    }

    REG(PWM) = 0;
    if (masked == 0)
    {
        __asm volatile("cpsie i");
    }
    for (uint32_t i = 0; i < REG(RESULTS); ++i)
    {
        report((const char *)(uintptr_t)REG(RESULTS + 4u + 8u * i), REG(RESULTS + 8u + 8u * i));
    }
}
