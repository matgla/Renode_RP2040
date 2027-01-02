/**
 * pio_rp2350_questions.c
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

// Questions about the PIO of RP2350 that its register descriptions leave open: when the blocks see flags of each other, what
// happens to the RX FIFO used as registers, and to the shift counters.
//
// The blocks measure each other, no wires are needed. GPIO2-5 and GPIO18-21 are driven, nothing should be connected to them.
// Uses only registers. Programs of up to three blocks are started by one write to CTRL, an instruction in cycle 0 is the one
// executed first. "action" below is executed in cycle 16.

#include "pio_rp2350_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define PIO(block, offset) REG(0x50200000u + 0x100000u * (block) + (offset))
#define CTRL 0x000u
#define FSTAT 0x004u
#define FDEBUG 0x008u
#define FLEVEL 0x00cu
#define TXF0 0x010u
#define RXF0 0x020u
#define IRQ 0x030u
#define IRQ_FORCE 0x034u
#define INPUT_SYNC_BYPASS 0x038u
#define DBG_PADOUT 0x03cu
#define DBG_PADOE 0x040u
#define DBG_CFGINFO 0x044u
#define INSTR_MEM(n) (0x048u + 4u * (n))
#define SM(n, offset) (0x0c8u + 0x18u * (n) + (offset))
#define CLKDIV 0x00u
#define EXECCTRL 0x04u
#define SHIFTCTRL 0x08u
#define ADDR 0x0cu
#define INSTR 0x10u
#define PINCTRL 0x14u
#define PUTGET(n) (0x128u + 4u * (n))
#define GPIOBASE 0x168u
#define INTR 0x16cu
#define IRQ0_INTE 0x170u
#define IRQ0_INTS 0x178u

#define FJOIN_RX (1u << 31)
#define FJOIN_RX_PUT (1u << 15)
#define FJOIN_RX_GET (1u << 14)
#define STATUS_IRQ (2u << 5)
#define STATUS_PREV 0x08u // not the same numbers as in IRQ and WAIT
#define STATUS_NEXT 0x10u

#define DELAY(n) ((n) << 8)
#define NOP 0xa042u
#define JMP(a) (a)
#define PUSH 0x8020u
#define PUSH_NOBLOCK 0x8000u
#define PUSH_IFFULL_NOBLOCK 0x8040u
#define PULL 0x80a0u
#define PULL_NOBLOCK 0x8080u
#define SET_PINS(v) (0xe000u | (v))
#define SET_PINDIRS(v) (0xe080u | (v))
#define SET_X(v) (0xe020u | (v))
#define SET_Y(v) (0xe040u | (v))
#define MOV_ISR_X 0xa0c1u
#define MOV_ISR_PINS 0xa0c0u
#define MOV_ISR_OSR 0xa0c7u
#define MOV_ISR_STATUS 0xa0c5u
#define MOV_PINDIRS_X 0xa061u
#define MOV_PINS_X 0xa001u
#define OUT_PINDIRS(n) (0x6080u | (n))
#define OUT_PINS(n) (0x6000u | (n))
#define OUT_X(n) (0x6020u | ((n) & 31u))
#define OUT_NULL(n) (0x6060u | ((n) & 31u))
#define IN_PINS(n) (0x4000u | (n))
#define IN_Y(n) (0x4040u | (n))
#define JMP_NOT_OSRE(a) (0x00e0u | (a))
#define MOV_RXFIFO0_ISR 0x8018u
#define MOV_OSR_RXFIFO0 0x8098u
#define IRQ_SET(f) (0xc000u | (f))
#define IRQ_WAIT_REL(f) (0xc030u | (f))
#define IRQ_WAIT(f) (0xc020u | (f))
#define IRQ_CLEAR(f) (0xc040u | (f))
#define WAIT1_GPIO(n) (0x2080u | (n))
#define WAIT1_PIN(n) (0x20a0u | (n))
#define WAIT1_IRQ(f) (0x20c0u | (f))
#define WAIT1_JMPPIN(n) (0x20e0u | (n))
#define PREV 0x08u
#define NEXT 0x18u
#define FLAG 3u

#define PIN 2u
#define ACTOR 0u    // addresses of the programs
#define OBSERVER 8u
#define SAMPLER 24u

static void settle(void)
{
    for (volatile uint32_t i = 0; i < 100u; ++i)
    {
    }
}

static void connect_pin(uint32_t pin, uint32_t block)
{
    REG(0x40038004u + 4u * pin) = 0x56u; // input enabled, pull down, not isolated
    REG(0x40028004u + 8u * pin) = 6u + block;
}

static void reset_blocks(void)
{
    const uint32_t bits = 7u << 11;
    REG(0x40022000u) = bits;
    REG(0x40023000u) = bits;
    while ((REG(0x40020008u) & bits) != bits)
    {
    }
    for (uint32_t pin = 2; pin < 6; ++pin)
    {
        connect_pin(pin, 0);
        connect_pin(pin + 16, 0);
    }
}

// Executes an instruction in a stopped state machine
static void execute(uint32_t block, uint32_t sm, uint32_t instruction)
{
    PIO(block, SM(sm, INSTR)) = instruction;
    settle();
}

static void setup(uint32_t block, uint32_t sm, uint32_t start, uint32_t pinctrl)
{
    PIO(block, SM(sm, CLKDIV)) = 1u << 16;
    PIO(block, SM(sm, PINCTRL)) = pinctrl;
    execute(block, sm, JMP(start));
}

// Starts the state machines of the masks at the same time, restarts their clock dividers
static void start(uint32_t pio0, uint32_t pio1, uint32_t pio2)
{
    PIO(1, CTRL) = 5u << 24 | pio2 << 20 | pio0 << 16 | pio1 << 8 | pio1;
    settle();
    settle();
}

// ---- Flags ----

// Executes action in state machine 0 of one block in cycle 16 and reads STATUS in state machine 1 of a block (the same or
// another one) in cycle 14 to 21. Bit n is the value read in cycle 14 + n
static uint32_t flag_seen(uint32_t actor, uint32_t action, uint32_t observer, uint32_t status, uint32_t before)
{
    uint32_t seen = 0;
    for (uint32_t i = 0; i < 8; ++i)
    {
        reset_blocks();
        for (uint32_t block = 0; block < 3; ++block)
        {
            PIO(block, IRQ_FORCE) = before << FLAG;
        }
        PIO(actor, INSTR_MEM(ACTOR)) = NOP | DELAY(15);
        PIO(actor, INSTR_MEM(ACTOR + 1)) = action;
        PIO(actor, INSTR_MEM(ACTOR + 2)) = JMP(ACTOR + 2);
        PIO(observer, INSTR_MEM(OBSERVER)) = NOP | DELAY(13 + i);
        PIO(observer, INSTR_MEM(OBSERVER + 1)) = MOV_ISR_STATUS;
        PIO(observer, INSTR_MEM(OBSERVER + 2)) = PUSH;
        PIO(observer, INSTR_MEM(OBSERVER + 3)) = JMP(OBSERVER + 3);
        PIO(observer, SM(1, EXECCTRL)) = 31u << 12 | STATUS_IRQ | status | FLAG;
        setup(actor, 0, ACTOR, 0);
        setup(observer, 1, OBSERVER, 0);
        uint32_t masks[3] = {0, 0, 0};
        masks[actor] |= 1u;
        masks[observer] |= 2u;
        start(masks[0], masks[1], masks[2]);
        seen |= (PIO(observer, RXF0 + 4) & 1u) << i;
    }
    return seen;
}

// first in cycle 16, second in cycle 13 to 19. Bit n is the flag of block 1 after second was executed in cycle 13 + n
static uint32_t flag_conflict(uint32_t actor, uint32_t first, uint32_t second, uint32_t before)
{
    uint32_t result = 0;
    for (uint32_t i = 0; i < 7; ++i)
    {
        reset_blocks();
        PIO(1, IRQ_FORCE) = before << FLAG;
        PIO(actor, INSTR_MEM(ACTOR)) = NOP | DELAY(15);
        PIO(actor, INSTR_MEM(ACTOR + 1)) = first;
        PIO(actor, INSTR_MEM(ACTOR + 2)) = JMP(ACTOR + 2);
        PIO(1, INSTR_MEM(OBSERVER)) = NOP | DELAY(12 + i);
        PIO(1, INSTR_MEM(OBSERVER + 1)) = second;
        PIO(1, INSTR_MEM(OBSERVER + 2)) = JMP(OBSERVER + 2);
        setup(actor, 0, ACTOR, 0);
        setup(1, 1, OBSERVER, 0);
        start(actor == 0, actor == 1 ? 3u : 2u, actor == 2);
        result |= (PIO(1, IRQ) >> FLAG & 1u) << i;
    }
    return result;
}

// ---- Pins ----

// State machine 3 of block 2 samples GPIO2-5 in 64 cycles, the first time in cycle 18
static void prepare_sampler(void)
{
    PIO(2, INSTR_MEM(SAMPLER)) = NOP | DELAY(17);
    PIO(2, INSTR_MEM(SAMPLER + 1)) = IN_PINS(4);
    PIO(2, SM(3, SHIFTCTRL)) = FJOIN_RX | 1u << 16; // autopush of 32 bits, shifts left
    PIO(2, SM(3, EXECCTRL)) = (SAMPLER + 1) << 12 | (SAMPLER + 1) << 7;
    setup(2, 3, SAMPLER, PIN << 15);
}

// Number of the first sample in which GPIO2, 3 and 4 are high, a byte for each. 0xff: never
static uint32_t edges(void)
{
    uint32_t result = 0x00ffffffu;
    for (uint32_t i = 0; i < 64; i += 8)
    {
        uint32_t word = PIO(2, RXF0 + 12);
        for (uint32_t j = 0; j < 8; ++j)
        {
            uint32_t sample = word >> (28 - 4 * j);
            for (uint32_t pin = 0; pin < 3; ++pin)
            {
                if ((sample >> pin & 1u) != 0 && (result >> 8 * pin & 0xffu) == 0xffu)
                {
                    result = (result & ~(0xffu << 8 * pin)) | (i + j) << 8 * pin;
                }
            }
        }
    }
    return result;
}

// Each block sets its own pin in cycle 16
static uint32_t start_edges(void)
{
    reset_blocks();
    for (uint32_t block = 0; block < 3; ++block)
    {
        connect_pin(PIN + block, block);
        PIO(block, INSTR_MEM(ACTOR)) = NOP | DELAY(15);
        PIO(block, INSTR_MEM(ACTOR + 1)) = SET_PINS(1);
        PIO(block, INSTR_MEM(ACTOR + 2)) = JMP(ACTOR + 2);
        setup(block, 0, ACTOR, 1u << 26 | (PIN + block) << 5);
        execute(block, 0, SET_PINDIRS(1));
    }
    prepare_sampler();
    start(1, 1, 9);
    return edges();
}

// GPIO2 is set together with action in cycle 16, GPIO3 by the instruction after wait
static uint32_t wait_edges(uint32_t actor, uint32_t action, uint32_t observer, uint32_t wait, uint32_t jmp_pin, uint32_t bypass)
{
    reset_blocks();
    connect_pin(PIN, actor);
    connect_pin(PIN + 1, observer);
    PIO(actor, INSTR_MEM(ACTOR)) = NOP | DELAY(15);
    PIO(actor, INSTR_MEM(ACTOR + 1)) = action | 1u << 12; // side-set of one pin
    PIO(actor, INSTR_MEM(ACTOR + 2)) = JMP(ACTOR + 2) | 1u << 12;
    PIO(observer, INSTR_MEM(OBSERVER)) = wait;
    PIO(observer, INSTR_MEM(OBSERVER + 1)) = SET_PINS(1);
    PIO(observer, INSTR_MEM(OBSERVER + 2)) = JMP(OBSERVER + 2);
    PIO(observer, INPUT_SYNC_BYPASS) = bypass << PIN;
    PIO(observer, SM(1, EXECCTRL)) = 31u << 12 | jmp_pin << 24;
    setup(actor, 0, ACTOR, 1u << 29 | PIN << 10 | 1u << 26 | PIN << 5);
    setup(observer, 1, OBSERVER, 1u << 26 | (PIN + 1) << 5 | PIN << 15);
    execute(actor, 0, SET_PINDIRS(1));
    execute(actor, 0, JMP(ACTOR));
    execute(observer, 1, SET_PINDIRS(1));
    prepare_sampler();
    uint32_t masks[3] = {0, 0, 8};
    masks[actor] |= 1u;
    masks[observer] |= 2u;
    start(masks[0], masks[1], masks[2]);
    return edges() & 0xffffu;
}

// ---- FIFOs and shift registers ----

static uint32_t osr_count(uint32_t shiftctrl)
{
    for (uint32_t threshold = 1; threshold <= 32; ++threshold)
    {
        PIO(0, SM(0, SHIFTCTRL)) = shiftctrl | (threshold & 31u) << 25;
        execute(0, 0, JMP(0));
        execute(0, 0, JMP_NOT_OSRE(5));
        if (PIO(0, SM(0, ADDR)) == 5u)
        {
            return threshold - 1;
        }
    }
    return 32;
}

// The ISR is pushed in the end, its value is stored
static uint32_t isr_count(uint32_t *value)
{
    for (uint32_t threshold = 32; threshold > 0; --threshold)
    {
        PIO(0, SM(0, SHIFTCTRL)) = (threshold & 31u) << 20;
        execute(0, 0, PUSH_IFFULL_NOBLOCK);
        if ((PIO(0, FLEVEL) >> 4 & 0xfu) != 0)
        {
            *value = PIO(0, RXF0);
            return threshold;
        }
    }
    *value = 0;
    return 0;
}

// Lowest bytes of the entries
static uint32_t read_entries(void)
{
    PIO(0, SM(0, SHIFTCTRL)) = FJOIN_RX_PUT;
    return (PIO(0, PUTGET(0)) & 0xffu) | (PIO(0, PUTGET(1)) & 0xffu) << 8 | (PIO(0, PUTGET(2)) & 0xffu) << 16 | PIO(0, PUTGET(3)) << 24;
}

static void write_entries(uint32_t bytes)
{
    PIO(0, SM(0, SHIFTCTRL)) = FJOIN_RX_GET;
    for (uint32_t i = 0; i < 4; ++i)
    {
        PIO(0, PUTGET(i)) = bytes >> 8 * i & 0xffu;
    }
}

static void push_value(uint32_t value)
{
    execute(0, 0, SET_X(value));
    execute(0, 0, MOV_ISR_X);
    execute(0, 0, PUSH);
}

// PUSH while the RX FIFO is used as registers, and which entries the FIFO uses
static void storage_questions(void (*report)(const char *, uint32_t))
{
    static const uint32_t modes[3] = {FJOIN_RX_PUT, FJOIN_RX_GET, FJOIN_RX_PUT | FJOIN_RX_GET};
    static const char *const names[3][4] = {
        {"push_in_put_flevel", "push_in_put_state", "push_in_put_entries", "push_in_put_rxf"},
        {"push_in_get_flevel", "push_in_get_state", "push_in_get_entries", "push_in_get_rxf"},
        {"push_in_both_flevel", "push_in_both_state", "push_in_both_entries", "push_in_both_rxf"}};
    for (uint32_t i = 0; i < 3; ++i)
    {
        uint32_t levels = 0;
        reset_blocks();
        write_entries(0x44332211u);
        execute(0, 0, SET_Y(1));
        PIO(0, SM(0, SHIFTCTRL)) = modes[i];
        PIO(0, FDEBUG) = 0xffffffffu;
        for (uint32_t j = 0; j < 6; ++j)
        {
            push_value(j + 1);
            levels |= (PIO(0, FLEVEL) >> 4 & 15u) << 4 * j;
        }
        report(names[i][0], levels);
        // Stalled, FSTAT of the RX FIFO (full, empty), INTR (not empty), RXSTALL
        report(names[i][1], PIO(0, SM(0, EXECCTRL)) >> 31 | (PIO(0, FSTAT) & 1u) << 4 | (PIO(0, FSTAT) >> 8 & 1u) << 8
            | (PIO(0, INTR) & 1u) << 12 | (PIO(0, FDEBUG) & 1u) << 16);
        PIO(0, CTRL) = 1u << 4;
        report(names[i][3], PIO(0, RXF0));
        report(names[i][2], read_entries());
    }

    // The FIFO wraps: 6 words pushed, 3 of them read in between
    reset_blocks();
    write_entries(0x44332211u);
    PIO(0, SM(0, SHIFTCTRL)) = 0;
    for (uint32_t i = 1; i < 7; ++i)
    {
        push_value(i);
        if (i > 2 && i < 6)
        {
            (void)PIO(0, RXF0);
        }
    }
    report("entries_after_wrap", read_entries());
    // And the next word after a flush
    PIO(0, SM(0, SHIFTCTRL)) = 0;
    push_value(9);
    report("entries_after_flush", read_entries());
    // FIFO of 8 words
    PIO(0, SM(0, SHIFTCTRL)) = FJOIN_RX;
    for (uint32_t i = 1; i < 7; ++i)
    {
        push_value(16 + i);
    }
    report("entries_after_joined_rx", read_entries());
    write_entries(0x44332211u);
    PIO(0, SM(0, SHIFTCTRL)) = 1u << 30;
    for (uint32_t i = 1; i < 7; ++i)
    {
        PIO(0, TXF0) = 0x50u + i;
    }
    report("entries_after_joined_tx", read_entries());
    // With FJOIN_RX_GET the address does not select the entry which the processor reads
    for (uint32_t i = 0; i < 2; ++i)
    {
        uint32_t result = 0;
        write_entries(0x44332211u);
        execute(0, 0, SET_Y(i * 2));
        for (uint32_t j = 0; j < 4; ++j)
        {
            result |= (PIO(0, PUTGET(j)) & 0xffu) << 8 * j;
        }
        report(i == 0 ? "cpu_read_in_get_y_0" : "cpu_read_in_get_y_2", result);
    }
    // Y is 2, the last instruction names entry 3
    execute(0, 0, MOV_OSR_RXFIFO0 | 3u);
    report("cpu_read_in_get_after_mov_3", PIO(0, PUTGET(0)) & 0xffu);
    // The state machine reads entry 2 into the OSR, writes 9 to entry 1, then pushes what it has read
    static const uint32_t all_modes[4] = {0, FJOIN_RX_PUT, FJOIN_RX_GET, FJOIN_RX_PUT | FJOIN_RX_GET};
    static const char *const read_names[4] = {"sm_read_in_normal", "sm_read_in_put", "sm_read_in_get", "sm_read_in_both"};
    static const char *const write_names[4] = {"sm_write_in_normal", "sm_write_in_put", "sm_write_in_get", "sm_write_in_both"};
    for (uint32_t i = 0; i < 4; ++i)
    {
        reset_blocks();
        write_entries(0x44332211u);
        PIO(0, SM(0, SHIFTCTRL)) = 0;
        PIO(0, TXF0) = 0x77u;
        execute(0, 0, PULL_NOBLOCK);
        PIO(0, SM(0, SHIFTCTRL)) = all_modes[i];
        execute(0, 0, MOV_OSR_RXFIFO0 | 2u);
        execute(0, 0, SET_X(9));
        execute(0, 0, MOV_ISR_X);
        execute(0, 0, MOV_RXFIFO0_ISR | 1u);
        report(write_names[i], read_entries());
        PIO(0, SM(0, SHIFTCTRL)) = 0;
        execute(0, 0, MOV_ISR_OSR);
        execute(0, 0, PUSH);
        report(read_names[i], PIO(0, RXF0));
    }
}

static void fifo_questions(void (*report)(const char *, uint32_t))
{
    static const uint32_t modes[4] = {0, FJOIN_RX_PUT, FJOIN_RX_GET, FJOIN_RX_PUT | FJOIN_RX_GET};
    static const char *const entry_names[4] = {"put_entry_read_in_normal", "put_entry_read_in_put", "put_entry_read_in_get", "put_entry_read_in_both"};
    static const char *const fstat_names[4] = {"fstat_normal", "fstat_put", "fstat_get", "fstat_both"};
    static const char *const write_names[4] = {"cpu_write_in_normal", "cpu_write_in_put", "cpu_write_in_get", "cpu_write_in_both"};
    uint32_t value;

    reset_blocks();
    PIO(0, SM(0, SHIFTCTRL)) = FJOIN_RX_PUT; // IN shifts left
    execute(0, 0, SET_X(21));
    execute(0, 0, SET_Y(5));
    execute(0, 0, MOV_ISR_X);
    execute(0, 0, IN_Y(3)); // 173, count 3
    execute(0, 0, MOV_RXFIFO0_ISR);
    for (uint32_t i = 0; i < 4; ++i)
    {
        uint32_t mode = (i + 1) & 3u; // the normal one is the last
        PIO(0, SM(0, SHIFTCTRL)) = modes[mode];
        report(entry_names[mode], PIO(0, PUTGET(0)));
        report(fstat_names[mode], PIO(0, FSTAT) & 0x01010101u);
    }
    uint32_t count = isr_count(&value);
    report("isr_count_after_put", count);
    report("isr_after_put", value);

    for (uint32_t i = 0; i < 4; ++i)
    {
        reset_blocks();
        PIO(0, SM(0, SHIFTCTRL)) = modes[i];
        PIO(0, PUTGET(1)) = 0xa5a50000u | i;
        PIO(0, SM(0, SHIFTCTRL)) = FJOIN_RX_PUT;
        report(write_names[i], PIO(0, PUTGET(1)));
    }

    // Words pushed in the normal mode, then seen as entries
    reset_blocks();
    for (uint32_t i = 1; i < 4; ++i)
    {
        execute(0, 0, SET_X(i));
        execute(0, 0, MOV_ISR_X);
        execute(0, 0, PUSH);
    }
    PIO(0, TXF0) = 0x77u;
    report("flevel_before_put", PIO(0, FLEVEL));
    PIO(0, SM(0, SHIFTCTRL)) = FJOIN_RX_PUT;
    report("flevel_in_put", PIO(0, FLEVEL));
    report("pushed_entries", PIO(0, PUTGET(0)) | PIO(0, PUTGET(1)) << 8 | PIO(0, PUTGET(2)) << 16 | PIO(0, PUTGET(3)) << 24);
    PIO(0, FDEBUG) = 0xffffffffu;
    execute(0, 0, PUSH_NOBLOCK);
    report("push_noblock_in_put_fdebug", PIO(0, FDEBUG));
    execute(0, 0, PUSH);
    report("push_block_in_put_stalled", PIO(0, SM(0, EXECCTRL)) >> 31);
    PIO(0, CTRL) = 1u << 4;
    PIO(0, SM(0, SHIFTCTRL)) = 0;
    report("flevel_after_put", PIO(0, FLEVEL));
    PIO(0, TXF0) = 0x77u;
    PIO(0, SM(0, SHIFTCTRL)) = FJOIN_RX_GET;
    report("flevel_in_get", PIO(0, FLEVEL));
    report("shiftctrl_join_rx_and_put", (PIO(0, SM(0, SHIFTCTRL)) = FJOIN_RX | FJOIN_RX_PUT, PIO(0, SM(0, SHIFTCTRL))));

    for (uint32_t i = 0; i < 2; ++i)
    {
        reset_blocks();
        PIO(0, SM(0, SHIFTCTRL)) = FJOIN_RX_GET;
        PIO(0, PUTGET(0)) = 0x12345678u;
        if (i == 1)
        {
            execute(0, 0, PULL_NOBLOCK); // 32 bits in the OSR
            execute(0, 0, OUT_NULL(8));
        }
        report(i == 0 ? "osr_count_restarted" : "osr_count_after_out_8", osr_count(FJOIN_RX_GET));
        execute(0, 0, MOV_OSR_RXFIFO0);
        report(i == 0 ? "osr_count_restarted_get" : "osr_count_after_out_8_get", osr_count(FJOIN_RX_GET));
    }
}

// ---- Other registers ----

// Writes an instruction to SMx_INSTR and reads a register right after it, with 0 to 3 NOPs in between
static uint32_t execute_and_read(uint32_t instruction, uint32_t offset, uint32_t nops)
{
    uint32_t value;
    volatile uint32_t *written = &PIO(0, SM(0, INSTR));
    volatile uint32_t *read = &PIO(0, offset);
#define WRITE_AND_READ(between)                                                                                             \
    __asm volatile("str %1, [%2]\n" between "ldr %0, [%3]\n" : "=&l"(value) : "l"(instruction), "l"(written), "l"(read) : "memory")
    switch (nops)
    {
    case 0: WRITE_AND_READ(""); break;
    case 1: WRITE_AND_READ("nop\n"); break;
    case 2: WRITE_AND_READ("nop\nnop\n"); break;
    default: WRITE_AND_READ("nop\nnop\nnop\n"); break;
    }
    settle();
    return value;
}

// State machine 0 executes an instruction that stalls for ever. With autopull the OSR is full
static void prepare_stalled(uint32_t autopull, uint32_t running, uint32_t divider, uint32_t instruction)
{
    reset_blocks();
    PIO(0, INSTR_MEM(0)) = instruction;
    PIO(0, INSTR_MEM(1)) = JMP(1);
    PIO(0, SM(0, SHIFTCTRL)) = autopull << 17;
    setup(0, 0, 0, 0);
    if (autopull)
    {
        PIO(0, TXF0) = 1;
        execute(0, 0, PULL_NOBLOCK);
    }
    PIO(0, SM(0, CLKDIV)) = divider << 16;
    PIO(0, CTRL) = running;
    settle();
}

// One word in the TX FIFO. With autopull OUT empties the OSR, then the word is pulled into the OSR.
// Byte n: TX level (bits 3:0) and TX empty (bit 4) after n NOPs
static uint32_t forced_latency(uint32_t instruction, uint32_t autopull, uint32_t running, uint32_t divider)
{
    uint32_t result = 0;
    for (uint32_t i = 0; i < 8; ++i)
    {
        prepare_stalled(autopull, running, divider, WAIT1_IRQ(FLAG));
        PIO(0, TXF0) = 2;
        settle();
        uint32_t value = execute_and_read(instruction, i < 4 ? FLEVEL : FSTAT, i & 3u);
        result |= (i < 4 ? value & 15u : (value >> 24 & 1u) << 4) << 8 * (i & 3u);
    }
    return result;
}

static uint32_t osr_is_full(void)
{
    PIO(0, CTRL) = 0;
    PIO(0, SM(0, CLKDIV)) = 1u << 16;
    PIO(0, SM(0, SHIFTCTRL)) = 0;
    execute(0, 0, JMP(0));
    execute(0, 0, JMP_NOT_OSRE(5));
    return PIO(0, SM(0, ADDR)) == 5u;
}

// The loop of pio_sm_drain_tx_fifo of pico-sdk: OUT NULL, 32 until the TX FIFO is empty.
// Byte n for n + 1 words in the FIFO: number of instructions, bit 7: a word is left in the OSR
static uint32_t drain(uint32_t divider, uint32_t instruction)
{
    uint32_t result = 0;
    for (uint32_t words = 1; words < 5; ++words)
    {
        uint32_t count = 0;
        prepare_stalled(1, 1, divider, instruction);
        for (uint32_t i = 0; i < words; ++i)
        {
            PIO(0, TXF0) = i;
        }
        settle();
        volatile uint32_t *written = &PIO(0, SM(0, INSTR));
        volatile uint32_t *read = &PIO(0, FSTAT);
        uint32_t status;
        __asm volatile("1: str %2, [%3]\n ldr %1, [%4]\n adds %0, #1\n tst %1, %5\n beq 1b\n"
                       : "+l"(count), "=&l"(status)
                       : "l"(OUT_NULL(32)), "l"(written), "l"(read), "l"(1u << 24)
                       : "cc", "memory");
        settle();
        settle();
        result |= ((count > 127u ? 127u : count) | osr_is_full() << 7) << 8 * (words - 1);
    }
    return result;
}

#define RESUME_SIDE_SET 1u
#define RESUME_THRESHOLD_16 2u
#define RESUME_NO_DRAIN 4u
#define RESUME_ONE_MORE_OUT 8u

// What pio_i2c of pico-examples does after an error. The program waits in IRQ WAIT, the TX FIFO is drained, a jump to 8 is
// written and the flag is cleared. There OUT X, 32 takes the next word. Result: the word (the new one is 0x99, in the FIFO were
// 1 to 3, in the OSR 0x10), addresses: 15:8 while it waits, 23:16 after the drain, 31:24 after the jump
static uint32_t resume(uint32_t flags)
{
    reset_blocks();
    PIO(0, INSTR_MEM(1)) = IRQ_WAIT_REL(0);
    PIO(0, INSTR_MEM(2)) = JMP(2);
    PIO(0, INSTR_MEM(3)) = JMP(3);
    PIO(0, INSTR_MEM(8)) = OUT_X(32);
    PIO(0, INSTR_MEM(9)) = MOV_ISR_X;
    PIO(0, INSTR_MEM(10)) = PUSH;
    PIO(0, INSTR_MEM(11)) = JMP(11);
    PIO(0, SM(0, SHIFTCTRL)) = 1u << 17 | (flags & RESUME_THRESHOLD_16 ? 16u << 25 : 0);
    if (flags & RESUME_SIDE_SET)
    {
        PIO(0, SM(0, EXECCTRL)) = 31u << 12 | 3u << 29;
    }
    setup(0, 0, 1, flags & RESUME_SIDE_SET ? 2u << 29 | PIN << 10 : 0);
    PIO(0, TXF0) = 0x10;
    execute(0, 0, PULL_NOBLOCK);
    PIO(0, CTRL) = 1;
    settle();
    for (uint32_t i = 1; i < 4; ++i)
    {
        PIO(0, TXF0) = i;
    }
    settle();
    uint32_t result = PIO(0, SM(0, ADDR)) << 8;
    if (!(flags & RESUME_NO_DRAIN))
    {
        while ((PIO(0, FSTAT) & 1u << 24) == 0)
        {
            PIO(0, SM(0, INSTR)) = OUT_NULL(32);
        }
    }
    if (flags & RESUME_ONE_MORE_OUT)
    {
        PIO(0, SM(0, INSTR)) = OUT_NULL(32);
    }
    result |= PIO(0, SM(0, ADDR)) << 16;
    PIO(0, SM(0, INSTR)) = JMP(8);
    result |= PIO(0, SM(0, ADDR)) << 24;
    PIO(0, IRQ) = 1;
    settle();
    PIO(0, TXF0) = 0x99;
    settle();
    return result | ((PIO(0, FLEVEL) >> 4 & 0xfu) != 0 ? PIO(0, RXF0) & 0xffu : 0xeeu);
}

// OUT NULL, first (0: none) and OUT NULL, count with a word in the TX FIFO. 1 if the next instruction of the processor sees that the
// OSR was refilled. With a large divider a refill in the next enabled cycle is not seen, whatever the speed of the processor is
#define REFILL_DIVIDER 5000u

static uint32_t refill(uint32_t threshold, uint32_t first, uint32_t count, uint32_t running)
{
    prepare_stalled(1, running, REFILL_DIVIDER, WAIT1_IRQ(FLAG));
    PIO(0, SM(0, SHIFTCTRL)) = 1u << 17 | (threshold & 31u) << 25;
    PIO(0, TXF0) = 2;
    settle();
    if (first != 0)
    {
        execute(0, 0, OUT_NULL(first));
    }
    return (execute_and_read(OUT_NULL(count), FLEVEL, 0) & 15u) == 0;
}

// OUT NULL, 32 with a threshold of 16 does not refill the OSR at once. TX level long after it (3:0), after one more NOP written to
// SMx_INSTR (7:4), after a new word in the FIFO (11:8) and after the state machine was stopped or started (15:12)
static uint32_t late_refill(uint32_t running, uint32_t instruction)
{
    prepare_stalled(1, running, 1, instruction);
    PIO(0, SM(0, SHIFTCTRL)) = 1u << 17 | 16u << 25;
    PIO(0, TXF0) = 2;
    settle();
    execute(0, 0, OUT_NULL(32));
    uint32_t result = PIO(0, FLEVEL) & 15u;
    execute(0, 0, NOP);
    result |= (PIO(0, FLEVEL) & 15u) << 4;
    PIO(0, TXF0) = 3;
    settle();
    result |= (PIO(0, FLEVEL) & 15u) << 8;
    PIO(0, CTRL) = running ^ 1u;
    settle();
    return result | (PIO(0, FLEVEL) & 15u) << 12;
}

// A word arrives while the OSR is empty: TX level
static uint32_t word_arrives(uint32_t running, uint32_t instruction)
{
    prepare_stalled(1, running, 1, instruction);
    PIO(0, SM(0, SHIFTCTRL)) = 1u << 17 | 16u << 25;
    execute(0, 0, OUT_NULL(32));
    PIO(0, TXF0) = 2;
    settle();
    return PIO(0, FLEVEL) & 15u;
}

// The same for autopush: IN Y, count
static uint32_t autopush(uint32_t threshold, uint32_t count)
{
    prepare_stalled(0, 1, 1, WAIT1_IRQ(FLAG));
    PIO(0, SM(0, SHIFTCTRL)) = 1u << 16 | (threshold & 31u) << 20;
    settle();
    return (execute_and_read(IN_Y(count & 31u), FLEVEL, 0) >> 4 & 15u) != 0;
}

static void refill_questions(void (*report)(const char *, uint32_t))
{
    static const uint8_t counts[8] = {1, 8, 15, 16, 17, 24, 31, 32};
    static const uint8_t thresholds[5] = {1, 8, 16, 24, 32};
    static const char *const names[5] = {"refill_threshold_1", "refill_threshold_8", "refill_threshold_16", "refill_threshold_24", "refill_threshold_32"};
    static const char *const push_names[5] = {"autopush_threshold_1", "autopush_threshold_8", "autopush_threshold_16", "autopush_threshold_24", "autopush_threshold_32"};
    for (uint32_t i = 0; i < 5; ++i)
    {
        uint32_t out = 0;
        uint32_t in = 0;
        for (uint32_t j = 0; j < 8; ++j)
        {
            out |= refill(thresholds[i], 0, counts[j], 1) << 4 * j;
            in |= autopush(thresholds[i], counts[j]) << 4 * j;
        }
        report(names[i], out);
        report(push_names[i], in);
    }
    report("refill_16_after_8", refill(16, 8, 7, 1) | refill(16, 8, 8, 1) << 4 | refill(16, 8, 23, 1) << 8 | refill(16, 8, 24, 1) << 12 | refill(16, 8, 25, 1) << 16 | refill(16, 8, 32, 1) << 20);
    report("refill_32_after_8", refill(32, 8, 23, 1) | refill(32, 8, 24, 1) << 4 | refill(32, 8, 25, 1) << 8 | refill(32, 8, 31, 1) << 12 | refill(32, 8, 32, 1) << 16);
    report("refill_16_stopped", refill(16, 0, 16, 0) | refill(16, 0, 31, 0) << 4 | refill(16, 0, 32, 0) << 8);
}

// Cycles of four OUT NULL, count in a program, the words wait in the FIFO
static uint32_t out_cycles_of(uint32_t threshold, uint32_t out, uint32_t between)
{
    reset_blocks();
    PIO(0, INSTR_MEM(0)) = NOP | DELAY(15);
    uint32_t length = 1;
    for (uint32_t i = 0; i < 4; ++i)
    {
        PIO(0, INSTR_MEM(length++)) = out;
        if (between != 0)
        {
            PIO(0, INSTR_MEM(length++)) = between;
        }
    }
    PIO(0, INSTR_MEM(length)) = SET_PINS(1);
    PIO(0, INSTR_MEM(length + 1)) = JMP(length + 1);
    PIO(0, SM(0, SHIFTCTRL)) = 1u << 17 | (threshold & 31u) << 25;
    setup(0, 0, 0, 1u << 26 | PIN << 5);
    execute(0, 0, SET_PINDIRS(1));
    PIO(0, TXF0) = 0;
    execute(0, 0, PULL_NOBLOCK);
    execute(0, 0, JMP(0));
    for (uint32_t i = 0; i < 4; ++i)
    {
        PIO(0, TXF0) = i;
    }
    prepare_sampler();
    start(1, 0, 8);
    return edges() & 0xffu; // like start_edges, and 4 if every OUT takes one cycle
}

static uint32_t out_cycles(uint32_t threshold, uint32_t count, uint32_t between)
{
    return out_cycles_of(threshold, OUT_NULL(count), between);
}

// Each OUT has a delay of one cycle
static uint32_t out_delayed_cycles(uint32_t threshold, uint32_t count)
{
    return out_cycles_of(threshold, OUT_NULL(count) | DELAY(1), 0);
}

// With a divider of 5000 the state machine executes something in one of 5000 cycles. Each question is repeated in 8 phases of it
// that are far from each other, one of them may hit the enabled cycle. Result: in how many phases it took longer than 8 reads
#define PHASES 8u
#define SLOW 5000u

static uint32_t reads_until(uint32_t offset, uint32_t mask, uint32_t value)
{
    uint32_t count = 0;
    while ((PIO(0, offset) & mask) != value && count < 100u)
    {
        ++count;
    }
    return count > 8u;
}

static void wait_phase(uint32_t phase)
{
    for (volatile uint32_t i = 0; i < phase * 47u; ++i)
    {
    }
}

static void divider_questions(void (*report)(const char *, uint32_t))
{
    uint32_t late[6] = {0, 0, 0, 0, 0, 0};
    for (uint32_t phase = 0; phase < PHASES; ++phase)
    {
        // OUT of more bits than the threshold, then the OSR is refilled
        prepare_stalled(1, 1, SLOW, WAIT1_IRQ(FLAG));
        PIO(0, SM(0, SHIFTCTRL)) = 1u << 17 | 16u << 25;
        PIO(0, TXF0) = 2;
        PIO(0, TXF0) = 3;
        PIO(0, TXF0) = 4;
        wait_phase(phase);
        PIO(0, SM(0, INSTR)) = OUT_NULL(32);
        late[0] += reads_until(FLEVEL, 15u, 2u);
        // The OSR may still be empty: OUT pulls a word itself, and executes after that
        PIO(0, SM(0, INSTR)) = OUT_NULL(32);
        late[1] += reads_until(FLEVEL, 15u, late[0] == 0 ? 1u : 2u);
        late[2] += reads_until(SM(0, EXECCTRL), 1u << 31, 0);

        // A stalled WAIT IRQ, the processor sets the flag
        prepare_stalled(0, 1, SLOW, WAIT1_IRQ(FLAG));
        wait_phase(phase);
        PIO(0, SM(0, INSTR)) = WAIT1_IRQ(FLAG + 1u);
        settle();
        PIO(0, IRQ_FORCE) = 2u << FLAG;
        late[3] += reads_until(SM(0, EXECCTRL), 1u << 31, 0);

        // A stalled PULL, a word arrives
        prepare_stalled(0, 1, SLOW, WAIT1_IRQ(FLAG));
        wait_phase(phase);
        PIO(0, SM(0, INSTR)) = PULL;
        settle();
        PIO(0, TXF0) = 2;
        late[4] += reads_until(SM(0, EXECCTRL), 1u << 31, 0);

        // An empty OSR with autopull, a word arrives
        prepare_stalled(1, 1, SLOW, WAIT1_IRQ(FLAG));
        PIO(0, SM(0, SHIFTCTRL)) = 1u << 17 | 16u << 25;
        PIO(0, SM(0, INSTR)) = OUT_NULL(32);
        wait_phase(phase);
        PIO(0, TXF0) = 2;
        late[5] += reads_until(FLEVEL, 15u, 0);
    }
    report("slow_refill_after_out", late[0]);
    report("slow_out_pulls", late[1]);
    report("slow_out_completes", late[2]);
    report("slow_wait_irq_completes", late[3]);
    report("slow_pull_completes", late[4]);
    report("slow_refill_of_empty_osr", late[5]);
}

// Addresses while IRQ WAIT at address 1 stalls: at once, after one NOP and after two NOPs written to SMx_INSTR, after the flag is cleared
static uint32_t irq_wait_address(uint32_t wrap)
{
    reset_blocks();
    PIO(0, INSTR_MEM(1)) = IRQ_WAIT_REL(0);
    for (uint32_t i = 2; i < 8; ++i)
    {
        PIO(0, INSTR_MEM(i)) = JMP(i);
    }
    PIO(0, SM(0, EXECCTRL)) = wrap ? 1u << 12 | 6u << 7 : 31u << 12;
    setup(0, 0, 1, 0);
    PIO(0, CTRL) = 1;
    settle();
    uint32_t result = PIO(0, SM(0, ADDR));
    execute(0, 0, NOP);
    result |= PIO(0, SM(0, ADDR)) << 8;
    execute(0, 0, NOP);
    result |= PIO(0, SM(0, ADDR)) << 16;
    PIO(0, IRQ) = 1;
    settle();
    return result | PIO(0, SM(0, ADDR)) << 24;
}

// One OUT NULL, 32 with a word in the TX FIFO: reads of FSTAT until the FIFO is empty
static uint32_t refill_reads(uint32_t divider, uint32_t threshold)
{
    uint32_t count = 0;
    prepare_stalled(1, 1, divider, WAIT1_IRQ(FLAG));
    PIO(0, SM(0, SHIFTCTRL)) = 1u << 17 | (threshold & 31u) << 25;
    PIO(0, TXF0) = 2;
    settle();
    PIO(0, SM(0, INSTR)) = OUT_NULL(32);
    while ((PIO(0, FSTAT) & 1u << 24) == 0 && count < 1000u)
    {
        ++count;
    }
    return count;
}

// OETOPAD of GPIO2-5 and 18-21
static uint32_t output_enables(void)
{
    uint32_t result = 0;
    for (uint32_t pin = 2; pin < 22; ++pin)
    {
        result |= (REG(0x40028000u + 8u * pin) >> 13 & 1u) << pin;
    }
    return result & 0x003c003cu;
}

static void pin_questions(void (*report)(const char *, uint32_t))
{
    reset_blocks();
    setup(0, 0, 0, 4u << 26 | PIN << 5 | PIN << 15 | 4u << 20 | PIN);
    execute(0, 0, SET_PINDIRS(15));
    execute(0, 0, SET_PINS(15));
    PIO(0, SM(0, SHIFTCTRL)) = 2; // IN_COUNT
    execute(0, 0, MOV_ISR_PINS);
    execute(0, 0, PUSH);
    execute(0, 0, IN_PINS(4));
    execute(0, 0, PUSH);
    uint32_t moved = PIO(0, RXF0);
    report("in_count_mov", moved);
    report("in_count_in", PIO(0, RXF0));
    execute(0, 0, WAIT1_PIN(1));
    uint32_t stalled = PIO(0, SM(0, EXECCTRL)) >> 31;
    execute(0, 0, WAIT1_PIN(2));
    report("in_count_wait_stalled", stalled | PIO(0, SM(0, EXECCTRL)) >> 31 << 1);
    PIO(0, CTRL) = 1u << 4;

    // INLINE_OUT_EN with bit 0 as the enable. Before each instruction all four levels or enables are 1
    static const char *const inline_names[2] = {"inline_out_en_off", "inline_out_en_on"};
    for (uint32_t i = 0; i < 2; ++i)
    {
        uint32_t result = 0;
        PIO(0, SM(0, SHIFTCTRL)) = 1u << 19; // OUT shifts right
        PIO(0, SM(0, EXECCTRL)) = 31u << 12 | i << 18;
        for (uint32_t j = 0; j < 8; ++j)
        {
            // Enable bit 0 (X = 2) and 1 (X = 3)
            static const uint32_t instructions[4] = {MOV_PINDIRS_X, OUT_PINDIRS(4), MOV_PINS_X, OUT_PINS(4)};
            execute(0, 0, SET_PINDIRS(15));
            execute(0, 0, SET_PINS(15));
            execute(0, 0, SET_X(2 + (j & 1)));
            execute(0, 0, PULL_NOBLOCK); // the FIFO is empty, so X
            execute(0, 0, instructions[j / 2]);
            result |= (PIO(0, j < 4 ? DBG_PADOE : DBG_PADOUT) >> PIN & 15u) << 4 * j;
        }
        report(inline_names[i], result);
    }

    reset_blocks();
    PIO(0, GPIOBASE) = 0xffffffffu;
    report("gpiobase_all_bits", PIO(0, GPIOBASE));
    PIO(0, GPIOBASE) = 0;
    setup(0, 0, 0, 4u << 26 | PIN << 5 | PIN << 15);
    execute(0, 0, SET_PINDIRS(15));
    execute(0, 0, SET_PINS(5));
    report("gpiobase_0_sio_in", REG(0xd0000004u) & output_enables());
    PIO(0, GPIOBASE) = 16;
    settle();
    report("gpiobase_16_sio_in", REG(0xd0000004u) & output_enables());
    report("gpiobase_16_oe", output_enables());
    report("gpiobase_16_padout", PIO(0, DBG_PADOUT));
    execute(0, 0, MOV_ISR_PINS);
    execute(0, 0, PUSH);
    report("gpiobase_16_mov_pins", PIO(0, RXF0) & 0xfu);
}

static void control_questions(void (*report)(const char *, uint32_t))
{
    reset_blocks();
    report("cfginfo", PIO(0, DBG_CFGINFO));
    report("reset_execctrl", PIO(0, SM(0, EXECCTRL)));
    report("reset_shiftctrl", PIO(0, SM(0, SHIFTCTRL)));
    report("reset_intr", PIO(0, INTR));
    PIO(0, IRQ_FORCE) = 0xffu;
    PIO(0, IRQ0_INTE) = 0xffffffffu;
    report("intr_all_flags", PIO(0, INTR));
    report("inte_all_bits", PIO(0, IRQ0_INTE));
    report("ints_all_flags", PIO(0, IRQ0_INTS));
    PIO(0, CTRL) = 1u << 24 | 0xfu << 20 | 0x3u << 16; // state machines wait at address 0, that is jmp 0
    report("neighbours_enabled", PIO(0, CTRL) | PIO(1, CTRL) << 8 | PIO(2, CTRL) << 16);
    PIO(0, CTRL) = 3u << 24 | 0x6u << 20 | 0xcu << 16; // enable and disable
    report("neighbours_enable_and_disable", PIO(0, CTRL) | PIO(1, CTRL) << 8 | PIO(2, CTRL) << 16);
    PIO(0, CTRL) = 0xfu << 20; // no operation
    report("neighbours_mask_only", PIO(0, CTRL) | PIO(1, CTRL) << 8 | PIO(2, CTRL) << 16);
}

void pio_rp2350_measure(void (*report)(const char *name, uint32_t value))
{
    control_questions(report);
    fifo_questions(report);
    storage_questions(report);
    pin_questions(report);
    report("forced_pull_stopped", forced_latency(PULL_NOBLOCK, 0, 0, 1));
    report("forced_pull_running", forced_latency(PULL_NOBLOCK, 0, 1, 1));
    report("forced_pull_running_47", forced_latency(PULL_NOBLOCK, 0, 1, 47));
    report("forced_out_stopped", forced_latency(OUT_NULL(32), 1, 0, 1));
    report("forced_out_running", forced_latency(OUT_NULL(32), 1, 1, 1));
    report("forced_out_stopped_47", forced_latency(OUT_NULL(32), 1, 0, 47));
    report("forced_out_running_47", forced_latency(OUT_NULL(32), 1, 1, 47));
    report("refill_reads_47", refill_reads(47, 32));
    report("refill_reads_400", refill_reads(400, 32));
    divider_questions(report);
    report("drain", drain(1, WAIT1_IRQ(FLAG)));
    report("drain_2", drain(2, WAIT1_IRQ(FLAG)));
    report("drain_3", drain(3, WAIT1_IRQ(FLAG)));
    report("drain_47", drain(47, WAIT1_IRQ(FLAG)));
    refill_questions(report);
    report("out_cycles", out_cycles(32, 32, 0) | out_cycles(16, 32, 0) << 8 | out_cycles(16, 16, 0) << 16 | out_cycles(16, 31, 0) << 24);
    report("out_cycles_8", out_cycles(8, 8, 0) | out_cycles(8, 16, 0) << 8 | out_cycles(8, 31, 0) << 16 | out_cycles(8, 32, 0) << 24);
    report("out_cycles_nop", out_cycles(32, 32, NOP) | out_cycles(16, 32, NOP) << 8 | out_cycles(16, 31, NOP | DELAY(1)) << 16 | out_cycles(16, 32, SET_X(1)) << 24);
    report("out_cycles_delay", out_cycles(16, 32, NOP | DELAY(3)) | out_cycles(16, 16, NOP) << 8 | out_delayed_cycles(16, 32) << 16 | out_delayed_cycles(16, 16) << 24);
    report("late_refill", late_refill(1, WAIT1_IRQ(FLAG)));
    report("late_refill_irq_wait", late_refill(1, IRQ_WAIT_REL(0)));
    report("late_refill_jmp", late_refill(1, JMP(0)));
    report("late_refill_stopped", late_refill(0, WAIT1_IRQ(FLAG)));
    report("word_arrives", word_arrives(1, WAIT1_IRQ(FLAG)) | word_arrives(1, IRQ_WAIT_REL(0)) << 4 | word_arrives(1, JMP(0)) << 8 | word_arrives(0, JMP(0)) << 12);
    report("irq_wait_address", irq_wait_address(0));
    report("irq_wait_address_wrap", irq_wait_address(1));
    report("irq_wait_own", wait_edges(1, IRQ_CLEAR(FLAG), 1, IRQ_WAIT(FLAG), 0, 0));
    report("irq_wait_cleared_by_previous", wait_edges(0, IRQ_CLEAR(NEXT | FLAG), 1, IRQ_WAIT(FLAG), 0, 0));
    report("resume", resume(0));
    report("resume_side_set", resume(RESUME_SIDE_SET));
    report("resume_threshold_16", resume(RESUME_THRESHOLD_16));
    report("resume_side_set_16", resume(RESUME_SIDE_SET | RESUME_THRESHOLD_16));
    report("resume_no_drain", resume(RESUME_NO_DRAIN));
    report("resume_one_more_out", resume(RESUME_ONE_MORE_OUT));
    report("drain_irq_wait", drain(1, IRQ_WAIT_REL(0)));
    report("drain_irq_wait_47", drain(47, IRQ_WAIT_REL(0)));
    report("start_edges", start_edges());

    report("seen_own", flag_seen(1, IRQ_SET(FLAG), 1, 0, 0));
    report("seen_by_next_set_by_previous", flag_seen(0, IRQ_SET(NEXT | FLAG), 1, 0, 0));
    report("seen_by_previous_set_by_next", flag_seen(2, IRQ_SET(PREV | FLAG), 1, 0, 0));
    report("seen_ring_next", flag_seen(2, IRQ_SET(NEXT | FLAG), 0, 0, 0));
    report("seen_ring_prev", flag_seen(0, IRQ_SET(PREV | FLAG), 2, 0, 0));
    report("seen_status_next", flag_seen(1, IRQ_SET(FLAG), 0, STATUS_NEXT, 0));
    report("seen_status_prev", flag_seen(1, IRQ_SET(FLAG), 2, STATUS_PREV, 0));
    report("seen_status_of_written_neighbour", flag_seen(0, IRQ_SET(NEXT | FLAG), 0, STATUS_NEXT, 0));
    report("seen_status_of_third_block", flag_seen(0, IRQ_SET(NEXT | FLAG), 2, STATUS_PREV, 0));
    report("seen_clear_own", flag_seen(1, IRQ_CLEAR(FLAG), 1, 0, 1));
    report("seen_clear_next", flag_seen(0, IRQ_CLEAR(NEXT | FLAG), 1, 0, 1));
    report("seen_clear_status_prev", flag_seen(1, IRQ_CLEAR(FLAG), 2, STATUS_PREV, 1));

    report("conflict_own_clear_then_set", flag_conflict(1, IRQ_CLEAR(FLAG), IRQ_SET(FLAG), 1));
    report("conflict_next_clear_then_set", flag_conflict(0, IRQ_CLEAR(NEXT | FLAG), IRQ_SET(FLAG), 1));
    report("conflict_prev_clear_then_set", flag_conflict(2, IRQ_CLEAR(PREV | FLAG), IRQ_SET(FLAG), 1));
    report("conflict_next_set_then_clear", flag_conflict(0, IRQ_SET(NEXT | FLAG), IRQ_CLEAR(FLAG), 0));
    report("conflict_next_set_then_wait", flag_conflict(0, IRQ_SET(NEXT | FLAG), WAIT1_IRQ(FLAG), 1));

    report("wait_irq_own", wait_edges(1, IRQ_SET(FLAG), 1, WAIT1_IRQ(FLAG), 0, 0));
    report("wait_irq_set_by_previous", wait_edges(0, IRQ_SET(NEXT | FLAG), 1, WAIT1_IRQ(FLAG), 0, 0));
    report("wait_irq_set_by_next", wait_edges(2, IRQ_SET(PREV | FLAG), 1, WAIT1_IRQ(FLAG), 0, 0));
    report("wait_irq_prev", wait_edges(0, IRQ_SET(FLAG), 1, WAIT1_IRQ(PREV | FLAG), 0, 0));
    report("wait_irq_prev_flag_after", PIO(0, IRQ));
    report("wait_irq_next", wait_edges(1, IRQ_SET(FLAG), 0, WAIT1_IRQ(NEXT | FLAG), 0, 0));
    report("wait_irq_next_flag_after", PIO(1, IRQ));

    report("wait_gpio", wait_edges(1, NOP, 1, WAIT1_GPIO(PIN), 0, 0));
    report("wait_pin", wait_edges(1, NOP, 1, WAIT1_PIN(0), 0, 0));
    report("wait_jmppin", wait_edges(1, NOP, 1, WAIT1_JMPPIN(0), PIN, 0));
    report("wait_jmppin_wraps", wait_edges(1, NOP, 1, WAIT1_JMPPIN(3), 31, 0));
    report("wait_gpio_bypassed", wait_edges(1, NOP, 1, WAIT1_GPIO(PIN), 0, 1));
    report("wait_pin_bypassed", wait_edges(1, NOP, 1, WAIT1_PIN(0), 0, 1));
    report("wait_jmppin_bypassed", wait_edges(1, NOP, 1, WAIT1_JMPPIN(0), PIN, 1));
    report("wait_gpio_other_block", wait_edges(0, NOP, 1, WAIT1_GPIO(PIN), 0, 0));
    reset_blocks();
}
