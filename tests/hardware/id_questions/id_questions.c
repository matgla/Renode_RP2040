/**
 * id_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Measures the identification commands of the flash, the OTP rows of the chip ID and the
// registers of the timer that timer_questions does not cover. RP2350 only. The flash gets only
// commands that read, no pins are driven except the ones of the flash.

#include "id_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define HALF(address) (*(volatile uint16_t *)(address))

#define CPUID REG(0xe000ed00)
#define NVIC_ICER REG(0xe000e180)

#define RESETS 0x40020000u
#define RESET_TIMERS (3u << 23)

#define TIMER 0x400b0000u
#define TIMEHW REG(TIMER + 0x00)
#define TIMELW REG(TIMER + 0x04)
#define TIMEHR REG(TIMER + 0x08)
#define TIMELR REG(TIMER + 0x0c)
#define ALARM(n) REG(TIMER + 0x10 + 4 * (n))
#define ARMED REG(TIMER + 0x20)
#define TIMERAWH REG(TIMER + 0x24)
#define TIMERAWL REG(TIMER + 0x28)
#define DBGPAUSE REG(TIMER + 0x2c)
#define PAUSE REG(TIMER + 0x30)
#define LOCKED REG(TIMER + 0x34)
#define SOURCE REG(TIMER + 0x38)
#define INTR REG(TIMER + 0x3c)
#define INTE REG(TIMER + 0x40)
#define INTF REG(TIMER + 0x44)
#define INTS REG(TIMER + 0x48)
#define TIMER1_RAWL REG(0x400b8028)

#define TICKS_TIMER0 0x40108018u
#define TICKS_TIMER1 0x40108024u
#define CLK_SYS_DIV REG(0x40010040)

#define QMI 0x400d0000u
#define DIRECT_CSR REG(QMI + 0x00)
#define DIRECT_TX REG(QMI + 0x04)
#define DIRECT_RX REG(QMI + 0x08)
#define CSR_EN (1u << 0)
#define CSR_BUSY (1u << 1)
#define CSR_CS0 (1u << 2)
#define CSR_RXEMPTY (1u << 16)
#define CSR_CLKDIV (0xffu << 22)

#define OTP_DATA 0x40130000u
#define OTP_DATA_RAW 0x40134000u
#define OTP_DATA_GUARDED 0x40138000u
#define OTP_DATA_RAW_GUARDED 0x4013c000u

#define SET 0x2000
#define CLEAR 0x3000

#define ROM_CODE(a, b) ((a) | ((b) << 8))
#define ROM_ARM_SECURE 4u

typedef void *(*rom_lookup_fn)(uint32_t code, uint32_t mask);
typedef void (*rom_void_fn)(void);
typedef int (*rom_get_sys_info_fn)(uint32_t *out, uint32_t words, uint32_t flags);

static void *rom_function(char a, char b)
{
    // The address is a constant near 0, hide it from the warnings about null pointers
    uint32_t pointer = 0x16;
    __asm volatile("" : "+r"(pointer));
    rom_lookup_fn lookup = (rom_lookup_fn)(uintptr_t)HALF(pointer);
    return lookup(ROM_CODE(a, b), ROM_ARM_SECURE);
}

// The bootrom functions check RCP canaries. A rescue reset stops the bootrom before it enables
// the coprocessor and writes its salt, so do it here. Encoded by hand, the file is built for ARMv6-M.
static void enable_rcp(void)
{
    REG(0xe000ed88) |= 3u << 14; // CPACR, CP7
    uint32_t status;
    __asm volatile("dsb\nisb\n"
                   ".hword 0xee30, 0xf710\n" // mrc p7, #1, APSR_nzcv, c0, c0, #0: N = salt is valid
                   "mrs %0, apsr\n"
                   : "=r"(status) : : "cc");
    if (!(status >> 31))
    {
        __asm volatile("movs r0, #0x5a\n"
                       ".hword 0xec40, 0x0780\n" // mcrr p7, #8, r0, r0, c0
                       ".hword 0xec40, 0x0781\n" // mcrr p7, #8, r0, r0, c1
                       : : : "r0");
    }
}

static void wait_nop(uint32_t loops)
{
    while (loops--)
    {
        __asm volatile("nop");
    }
}

// TIMER1 is the reference, it is never paused
static void wait_ticks(uint32_t ticks)
{
    uint32_t start = TIMER1_RAWL;
    for (uint32_t i = 0; i < 20000000 && TIMER1_RAWL - start < ticks; ++i)
    {
    }
}

static uint8_t flash_byte(uint8_t data)
{
    DIRECT_TX = data;
    while (DIRECT_CSR & CSR_RXEMPTY)
    {
    }
    return (uint8_t)DIRECT_RX;
}

static void flash_command(uint8_t opcode, uint32_t address, int header, volatile uint32_t *out, int words);

// Repeats a command until two answers in a row are equal. Returns the number of different answers.
static uint32_t flash_read(uint8_t opcode, uint32_t address, int header, volatile uint32_t *out, int words)
{
    static volatile uint32_t again[SFDP_WORDS];
    uint32_t different = 0;
    flash_command(opcode, address, header, out, words);
    for (int i = 0; i < 50; ++i)
    {
        int equal = 1;
        flash_command(opcode, address, header, again, words);
        for (int n = 0; n < words; ++n)
        {
            equal &= again[n] == out[n];
            out[n] = again[n];
        }
        if (equal)
        {
            break;
        }
        ++different;
    }
    return different;
}

// Sends a command with `header` bytes (the opcode, the address and the dummy bytes), then reads
static void flash_command(uint8_t opcode, uint32_t address, int header, volatile uint32_t *out, int words)
{
    DIRECT_CSR |= CSR_CS0;
    flash_byte(opcode);
    for (int i = 1; i < header; ++i)
    {
        flash_byte(i <= 3 ? (uint8_t)(address >> (8 * (3 - i))) : 0);
    }
    for (int i = 0; i < words; ++i)
    {
        uint32_t word = 0;
        for (int n = 0; n < 4; ++n)
        {
            word |= (uint32_t)flash_byte(0) << (8 * n);
        }
        out[i] = word;
    }
    while (DIRECT_CSR & CSR_BUSY)
    {
    }
    DIRECT_CSR &= ~CSR_CS0;
    wait_nop(20);
}

// The boards of the rig (Pimoroni Pico Plus 2) have a PSRAM on the bus of the flash, with its chip
// select on GPIO47. The pull-down after a reset selects it and both chips answer. Pull it up, the
// output stays disabled.
static void deselect_psram(void)
{
    const uint32_t pads_bank0 = 1u << 9;
    REG(RESETS + CLEAR) = pads_bank0;
    while (!(REG(RESETS + 8) & pads_bank0))
    {
    }
    REG(0x40038000u + 4 + 4 * 47) = (1u << 7) | (1u << 3); // OD and PUE, ISO cleared
    wait_nop(1000);
}

static void measure_flash(volatile struct id_results *r)
{
    rom_void_fn connect = (rom_void_fn)rom_function('I', 'F');
    rom_void_fn exit_xip = (rom_void_fn)rom_function('E', 'X');
    rom_void_fn flush = (rom_void_fn)rom_function('F', 'C');
    void *info = rom_function('G', 'S');
    void *xip_mode = rom_function('X', 'M');
    r->rom_functions = (connect != 0) | ((exit_xip != 0) << 1) | ((info != 0) << 2) | ((flush != 0) << 3) |
                       ((xip_mode != 0) << 4);
    if (!connect || !exit_xip || !flush)
    {
        return;
    }

    deselect_psram();
    // As flash_do_cmd of pico-sdk
    connect();
    exit_xip();
    uint32_t csr = DIRECT_CSR;
    DIRECT_CSR = (csr & ~CSR_CLKDIV) | (30u << 22) | CSR_EN;

    uint32_t different = 0;
    different += flash_read(0x9f, 0, 1, &r->jedec, 1);
    different += flash_read(0x4b, 0, 5, &r->uid0, 6);
    different += flash_read(0x5a, 0, 5, r->sfdp, SFDP_WORDS);
    different += flash_read(0x05, 0, 1, &r->sr1, 1);
    different += flash_read(0x35, 0, 1, &r->sr2, 1);
    different += flash_read(0x15, 0, 1, &r->sr3, 1);
    different += flash_read(0x90, 0, 4, &r->id90, 1);
    different += flash_read(0x90, 1, 4, &r->id90_1, 1);
    different += flash_read(0xab, 0, 4, &r->idab, 1);

    r->flash_different = different;
    DIRECT_CSR = csr;
    flush();
}

static void measure_otp(volatile struct id_results *r)
{
    rom_get_sys_info_fn get_sys_info = (rom_get_sys_info_fn)rom_function('G', 'S');
    uint32_t info[9]; // no initializer, there is no memset here
    info[0] = info[1] = info[2] = info[3] = 0;
    if (get_sys_info)
    {
        r->sys_info_rc = (uint32_t)get_sys_info(info, 9, 1);
    }
    r->sys_info0 = info[0];
    r->sys_info1 = info[1];
    r->sys_info2 = info[2];
    r->sys_info3 = info[3];

    r->otp_ecc0 = REG(OTP_DATA);
    r->otp_ecc1 = REG(OTP_DATA + 4);
    r->otp_half1 = HALF(OTP_DATA + 2);
    r->otp_guarded0 = REG(OTP_DATA_GUARDED);
    r->otp_raw0 = REG(OTP_DATA_RAW);
    r->otp_raw1 = REG(OTP_DATA_RAW + 4);
    r->otp_raw2 = REG(OTP_DATA_RAW + 8);
    r->otp_raw3 = REG(OTP_DATA_RAW + 12);
    r->otp_raw_guarded0 = REG(OTP_DATA_RAW_GUARDED);

    // The random number is private, do not store it
    uint32_t nonzero = 0;
    for (int i = 0; i < 8; ++i)
    {
        nonzero |= (uint32_t)((REG(OTP_DATA_RAW + 4 * (4 + i)) & 0xffff) != 0) << i;
    }
    r->randid_nonzero = nonzero;
}

static void reset_timers(void)
{
    REG(RESETS + SET) = RESET_TIMERS;
    wait_nop(20);
    REG(RESETS + CLEAR) = RESET_TIMERS;
    while ((REG(RESETS + 8) & RESET_TIMERS) != RESET_TIMERS)
    {
    }
}

static void set_counter(uint32_t high, uint32_t low)
{
    TIMELW = low;
    TIMEHW = high;
}

static void measure_latch(volatile struct id_results *r)
{
    reset_timers();
    set_counter(5, 0xfffffff0);
    r->latch_low = TIMELR;
    wait_ticks(200);
    r->latch_high = TIMEHR;
    r->latch_high_again = TIMEHR;
    r->latch_raw_high = TIMERAWH;

    reset_timers();
    set_counter(5, 0);
    r->latch_never = TIMEHR;

    reset_timers();
    set_counter(5, 0xfffffff0);
    (void)TIMELR;
    wait_ticks(200);
    (void)TIMELR;
    r->latch_second = TIMEHR;

    reset_timers();
    set_counter(5, 0);
    (void)TIMELR;
    set_counter(9, 0);
    r->latch_written = TIMEHR;

    reset_timers();
    set_counter(5, 0);
    (void)TIMELR;
    reset_timers();
    r->latch_reset = TIMEHR;

    reset_timers();
    PAUSE = 1;
    set_counter(7, 0);
    (void)TIMELR;
    r->latch_paused = TIMEHR;
}

static void measure_pause(volatile struct id_results *r)
{
    reset_timers();
    r->pause_reset = PAUSE;
    PAUSE = 1;
    uint32_t start = TIMERAWL;
    wait_ticks(200);
    r->pause_delta = TIMERAWL - start;
    r->pause_low_equal = TIMELR == TIMERAWL;

    reset_timers();
    ALARM(0) = TIMERAWL + 50;
    PAUSE = 1;
    wait_ticks(200);
    r->pause_intr = INTR;
    r->pause_armed = ARMED;
    INTF = 2;
    r->pause_intf_ints = INTS;
    PAUSE = 0;
    wait_ticks(200);
    r->pause_intr_after = INTR;
    r->pause_armed_after = ARMED;

    reset_timers();
    PAUSE = 1;
    ALARM(0) = TIMERAWL + 50;
    PAUSE = 0;
    wait_ticks(200);
    r->pause_arm_intr = INTR;

    reset_timers();
    PAUSE = 1;
    ALARM(0) = 0x5000;
    set_counter(0, 0x5000);
    wait_ticks(20);
    r->pause_write_match = INTR;
    PAUSE = 0;
    wait_ticks(20);
    r->pause_write_match_after = INTR;

    reset_timers();
    PAUSE = 0xffffffff;
    r->pause_all_ones = PAUSE;

    reset_timers();
    r->dbgpause_reset = DBGPAUSE;
    DBGPAUSE = 0;
    r->dbgpause_zero = DBGPAUSE;
    DBGPAUSE = 0xffffffff;
    r->dbgpause_ones = DBGPAUSE;
}

// An alarm in the far future and some values that a locked timer should keep
static void lock_timer(void)
{
    reset_timers();
    ALARM(2) = TIMERAWL + 100;
    wait_ticks(300);
    set_counter(5, 0);
    ALARM(0) = 0x40000000;
    INTE = 1;
    INTF = 2;
    LOCKED = 1;
}

static void measure_lock(volatile struct id_results *r)
{
    reset_timers();
    r->locked_reset = LOCKED;

    lock_timer();
    r->locked_read = LOCKED;
    set_counter(9, 0);
    r->locked_time_high = TIMERAWH;
    ALARM(0) = 0x50000000;
    r->locked_alarm = ALARM(0);
    ALARM(1) = 0x50000000;
    r->locked_alarm1_armed = ARMED;

    lock_timer();
    ARMED = 1;
    r->locked_armed = ARMED;
    PAUSE = 1;
    r->locked_pause = PAUSE;
    DBGPAUSE = 0;
    r->locked_dbgpause = DBGPAUSE;
    SOURCE = 1;
    r->locked_source = SOURCE;

    lock_timer();
    INTE = 5;
    r->locked_inte = INTE;
    INTF = 8;
    r->locked_intf = INTF;
    r->locked_intr_before = INTR;
    INTR = 4;
    r->locked_intr = INTR;

    lock_timer();
    REG(TIMER + 0x40 + SET) = 4;
    r->locked_inte_set = INTE;
    REG(TIMER + 0x30 + SET) = 1;
    r->locked_pause_set = PAUSE;

    lock_timer();
    LOCKED = 0;
    r->locked_zero = LOCKED;
    REG(TIMER + 0x34 + CLEAR) = 1;
    r->locked_clear = LOCKED;
    (void)TIMELR;
    r->locked_latch = TIMEHR;

    reset_timers();
    ALARM(0) = TIMERAWL + 100;
    LOCKED = 1;
    wait_ticks(300);
    r->locked_fires = INTR;

    reset_timers();
    r->locked_after_reset = LOCKED;
    PAUSE = 1;
    r->locked_write_after_reset = PAUSE;
}

static uint32_t ratio(void)
{
    uint32_t start = TIMERAWL;
    uint32_t start1 = TIMER1_RAWL;
    wait_ticks(20000);
    uint32_t end = TIMERAWL;
    uint32_t end1 = TIMER1_RAWL;
    return (end - start) * 100 / (end1 - start1);
}

static void measure_source(volatile struct id_results *r)
{
    reset_timers();
    r->source_reset = SOURCE;
    SOURCE = 0xffffffff;
    r->source_ones = SOURCE;

    reset_timers();
    SOURCE = 1;
    r->source_ratio = ratio();
    uint32_t div = CLK_SYS_DIV;
    CLK_SYS_DIV = 2u << 16;
    wait_nop(20);
    r->source_ratio_div2 = ratio();
    CLK_SYS_DIV = div;
    wait_nop(20);
    SOURCE = 0;
    r->source_ratio_tick = ratio();

    reset_timers();
    REG(TICKS_TIMER0) = 0;
    wait_nop(1000);
    SOURCE = 1;
    uint32_t start = TIMERAWL;
    wait_ticks(200);
    r->source_no_tick = TIMERAWL != start;
    REG(TICKS_TIMER0) = 1;

    reset_timers();
    wait_ticks(200);
    PAUSE = 1;
    start = TIMERAWL;
    SOURCE = 1;
    SOURCE = 0;
    wait_ticks(20);
    r->source_back_jump = TIMERAWL - start;

    reset_timers();
    ALARM(0) = TIMERAWL + 20000;
    SOURCE = 1;
    wait_ticks(3000);
    r->source_alarm_fast = INTR;

    reset_timers();
    SOURCE = 1;
    PAUSE = 1;
    start = TIMERAWL;
    wait_ticks(200);
    r->source_pause = TIMERAWL - start;
}

void id_measure(volatile struct id_results *r)
{
    r->done = 0;
    r->cpuid = CPUID;
    NVIC_ICER = 0xff; // the interrupts of both timers

    // After a rescue reset the bootrom has not started the tick generators
    REG(TICKS_TIMER0) = 0;
    REG(TICKS_TIMER1) = 0;
    REG(TICKS_TIMER0 + 4) = 12;
    REG(TICKS_TIMER1 + 4) = 12;
    REG(TICKS_TIMER0) = 1;
    REG(TICKS_TIMER1) = 1;

    measure_latch(r);
    measure_pause(r);
    measure_lock(r);
    measure_source(r);
    enable_rcp();
    measure_otp(r);
    measure_flash(r);

    // measure.sh reads the counter of TIMER0 with the debugger now
    reset_timers();
    r->done = ID_QUESTIONS_DONE;
}
