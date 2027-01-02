/**
 * i2c_questions.c
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

// Questions about the I2C controllers that the datasheets leave open: flags, FIFOs and the bus after errors, slave mode, times.
//
// No wires are needed: I2C0 is the master on GPIO4 and 5, I2C1 is the slave on GPIO6 and 7. The outputs of the pads are disabled.
// The processor reads which controller pulls a line low from OETOPAD in GPIOx_STATUS and gives both controllers the level of the
// line with INOVER. SCL is slow enough for this loop. Only the times of SCL (time_questions, with drive_pins) let I2C0 drive
// GPIO4 and 5. Uses only registers, the chip is found at run time.

#include "i2c_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))
#define CPUID REG(0xe000ed00u)

static uint32_t is_rp2040;
#define I2C_BASE(n) (is_rp2040 ? 0x40044000u + 0x4000u * (n) : 0x40090000u + 0x8000u * (n))
#define IO_BANK0 (is_rp2040 ? 0x40014000u : 0x40028000u)
#define PADS_BANK0 (is_rp2040 ? 0x4001c000u : 0x40038000u)
#define RESETS (is_rp2040 ? 0x4000c000u : 0x40020000u)
#define RESET_MASK (is_rp2040 ? 1u << 2 | 3u << 3 | 1u << 5 | 1u << 8 : 1u << 2 | 3u << 4 | 1u << 6 | 1u << 9)
#define DREQ_I2C0_TX (is_rp2040 ? 32u : 44u)
#define DMA_TREQ (is_rp2040 ? 15 : 17)
#define DMA_INCR_WRITE (is_rp2040 ? 1u << 5 : 1u << 6)
#define I2C_RESET(n) (is_rp2040 ? 1u << (3 + (n)) : 1u << (4 + (n)))
#define PAD_RELEASED (is_rp2040 ? 0xcau : 0x1cau) // output disabled, input, pull-up, schmitt trigger; isolated on RP2350
#define DMA 0x50000000u
#define XOR 0x1000u
#define SET 0x2000u
#define CLEAR 0x3000u

#define I2C(n, offset) REG(I2C_BASE(n) + (offset))
#define CON 0x00u
#define TAR 0x04u
#define SAR 0x08u
#define DATA_CMD 0x10u
#define SS_HCNT 0x14u
#define SS_LCNT 0x18u
#define FS_HCNT 0x1cu
#define FS_LCNT 0x20u
#define INTR_STAT 0x2cu
#define INTR_MASK 0x30u
#define RAW_INTR 0x34u
#define RX_TL 0x38u
#define TX_TL 0x3cu
#define CLR_INTR 0x40u
#define CLR_TX_ABRT 0x54u
#define CLR_RD_REQ 0x50u
#define ENABLE 0x6cu
#define STATUS 0x70u
#define TXFLR 0x74u
#define RXFLR 0x78u
#define SDA_HOLD 0x7cu
#define ABRT_SOURCE 0x80u
#define NACK_ONLY 0x84u
#define DMA_CR 0x88u
#define DMA_TDLR 0x8cu
#define DMA_RDLR 0x90u
#define SDA_SETUP 0x94u
#define ACK_GENERAL_CALL 0x98u
#define ENABLE_STATUS 0x9cu
#define SPKLEN 0xa0u

#define PIN_STATUS(pin) REG(IO_BANK0 + 8u * (pin))
#define PIN_CTRL(pin) REG(IO_BANK0 + 8u * (pin) + 4u)
#define INFROMPAD (1u << 17)
#define OUTTOPAD (1u << 9)
#define OETOPAD (1u << 13)
#define FUNCTION_I2C 3u
#define INOVER_LOW (2u << 16)
#define INOVER_HIGH (3u << 16)

#define SYST_CSR REG(0xe000e010u)
#define SYST_RVR REG(0xe000e014u)
#define SYST_CVR REG(0xe000e018u)

// IC_CON
#define MASTER 0x63u // standard speed, restart enabled, slave disabled
#define MASTER_NO_RESTART 0x43u
#define MASTER_10BIT 0x10u
#define SLAVE 0x22u
#define SLAVE_10BIT 0x08u
#define STOP_DET_IFADDRESSED 0x80u
#define TX_EMPTY_CTRL 0x100u
#define RX_FULL_HOLD 0x200u

// IC_DATA_CMD
#define READ 0x100u
#define STOP 0x200u
#define RESTART 0x400u

#define TX_ABRT (1u << 6)
#define STOP_DET (1u << 9)

#define ADDRESS 0x17u
#define HALF_PERIOD 1500u
#define BYTE (2u * 9u * HALF_PERIOD + 4u * HALF_PERIOD)

static uint32_t pulls_low(uint32_t pin)
{
    return (PIN_STATUS(pin) & (OETOPAD | OUTTOPAD)) == OETOPAD;
}

// Level of SDA (line 0) or SCL (line 1): low while one of the controllers pulls it low
static uint32_t line(uint32_t n)
{
    return !(pulls_low(4u + n) || pulls_low(6u + n));
}

// One pass of the connection between both controllers
static void connect(void)
{
    for (uint32_t n = 0; n < 2u; ++n)
    {
        uint32_t control = FUNCTION_I2C | (line(n) ? INOVER_HIGH : INOVER_LOW);
        PIN_CTRL(4u + n) = control;
        PIN_CTRL(6u + n) = control;
    }
}

static void run(uint32_t cycles)
{
    uint32_t start = SYST_CVR;
    while (((start - SYST_CVR) & 0xffffffu) < cycles)
    {
        connect();
    }
}

static void reset(void)
{
    SYST_RVR = 0xffffffu;
    SYST_CVR = 0;
    SYST_CSR = 5;
    REG(RESETS + CLEAR) = RESET_MASK;
    while ((~REG(RESETS + 8u) & RESET_MASK) != 0)
    {
    }
    for (uint32_t pin = 4; pin < 8u; ++pin)
    {
        PIN_CTRL(pin) = 31;
        REG(PADS_BANK0 + 4u + 4u * pin) = PAD_RELEASED;
    }
    REG(RESETS + SET) = 1u << 2 | I2C_RESET(0) | I2C_RESET(1);
    REG(RESETS + CLEAR) = 1u << 2 | I2C_RESET(0) | I2C_RESET(1);
    while ((~REG(RESETS + 8u) & (1u << 2 | I2C_RESET(0) | I2C_RESET(1))) != 0)
    {
    }
}

static void enable(uint32_t n, uint32_t con, uint32_t target, uint32_t own)
{
    I2C(n, ENABLE) = 0;
    I2C(n, CON) = con;
    I2C(n, TAR) = target;
    I2C(n, SAR) = own;
    I2C(n, SS_HCNT) = HALF_PERIOD;
    I2C(n, SS_LCNT) = HALF_PERIOD;
    I2C(n, SPKLEN) = 2;
    I2C(n, SDA_HOLD) = 300;
    I2C(n, ENABLE) = 1;
}

// Master and slave are enabled and connected, the bus is idle
static void setup(uint32_t master, uint32_t slave, uint32_t target, uint32_t own)
{
    reset();
    run(200);
    enable(1, slave, 0x55, own);
    enable(0, master, target, 0x55);
    run(BYTE);
}

static void command(uint32_t value)
{
    I2C(0, DATA_CMD) = value;
}

static uint32_t flags(void)
{
    return I2C(1, RAW_INTR) << 16 | I2C(0, RAW_INTR);
}

static uint32_t status(void)
{
    return I2C(1, STATUS) << 16 | I2C(0, STATUS);
}

static uint32_t levels(void)
{
    return I2C(1, RXFLR) << 24 | I2C(1, TXFLR) << 16 | I2C(0, RXFLR) << 8 | I2C(0, TXFLR);
}

typedef void (*report_t)(const char *name, uint32_t value);

// Three rows with the same first part of the name
static void state(report_t out, const char *flags_name, const char *status_name, const char *levels_name)
{
    out(flags_name, flags());
    out(status_name, status());
    out(levels_name, levels());
}

// ---- Registers ----

static void register_questions(report_t out)
{
    static const char *const reset_names[] = {
        "reset_con", "reset_tar", "reset_sar", "reset_ss_hcnt", "reset_ss_lcnt", "reset_fs_hcnt", "reset_fs_lcnt", "reset_intr_mask",
        "reset_raw_intr", "reset_rx_tl", "reset_tx_tl", "reset_enable", "reset_status", "reset_sda_hold", "reset_abrt_source",
        "reset_nack_only", "reset_dma_cr", "reset_dma_tdlr", "reset_dma_rdlr", "reset_sda_setup", "reset_ack_general_call",
        "reset_enable_status", "reset_spklen", "reset_0xa4", "reset_comp_param_1", "reset_comp_version", "reset_comp_type"};
    static const uint8_t offsets[] = {0x00, 0x04, 0x08, 0x14, 0x18, 0x1c, 0x20, 0x30, 0x34, 0x38, 0x3c, 0x6c, 0x70, 0x7c,
                                      0x80, 0x84, 0x88, 0x8c, 0x90, 0x94, 0x98, 0x9c, 0xa0, 0xa4, 0xf4, 0xf8, 0xfc};
    reset();
    for (uint32_t i = 0; i < sizeof(offsets); ++i)
    {
        out(reset_names[i], I2C(0, offsets[i]));
    }

    static const char *const write_names[] = {
        "ones_con", "ones_tar", "ones_sar", "ones_ss_hcnt", "ones_ss_lcnt", "ones_fs_hcnt", "ones_fs_lcnt", "ones_intr_mask", "ones_rx_tl",
        "ones_tx_tl", "ones_sda_hold", "ones_nack_only", "ones_dma_cr", "ones_dma_tdlr", "ones_dma_rdlr", "ones_sda_setup",
        "ones_ack_general_call", "ones_spklen"};
    static const char *const zero_names[] = {
        "zeros_con", "zeros_tar", "zeros_sar", "zeros_ss_hcnt", "zeros_ss_lcnt", "zeros_fs_hcnt", "zeros_fs_lcnt", "zeros_intr_mask",
        "zeros_rx_tl", "zeros_tx_tl", "zeros_sda_hold", "zeros_nack_only", "zeros_dma_cr", "zeros_dma_tdlr", "zeros_dma_rdlr",
        "zeros_sda_setup", "zeros_ack_general_call", "zeros_spklen"};
    static const uint8_t writable[] = {0x00, 0x04, 0x08, 0x14, 0x18, 0x1c, 0x20, 0x30, 0x38, 0x3c, 0x7c, 0x84, 0x88, 0x8c, 0x90, 0x94, 0x98, 0xa0};
    for (uint32_t i = 0; i < sizeof(writable); ++i)
    {
        I2C(0, writable[i]) = 0xffffffffu;
        out(write_names[i], I2C(0, writable[i]));
        I2C(0, writable[i]) = 0;
        out(zero_names[i], I2C(0, writable[i]));
    }

    // Which registers can be written while the controller is enabled?
    reset();
    I2C(0, CON) = MASTER;
    I2C(0, ENABLE) = 1;
    uint32_t changed = 0;
    for (uint32_t i = 0; i < sizeof(writable); ++i)
    {
        uint32_t before = I2C(0, writable[i]);
        I2C(0, writable[i]) = before ^ 3u;
        changed |= (uint32_t)(I2C(0, writable[i]) != before) << i;
    }
    out("writable_while_enabled", changed);

    // Aliases and narrow writes
    reset();
    I2C(0, SAR) = 0x0f0;
    I2C(0, SAR + XOR) = 0x0ff;
    uint32_t result = I2C(0, SAR);
    I2C(0, SAR + SET) = 0x300;
    result |= I2C(0, SAR) << 10;
    I2C(0, SAR + CLEAR) = 0x10f;
    out("aliases", result | I2C(0, SAR) << 20);
    *(volatile uint8_t *)(I2C_BASE(0) + SAR) = 0x12;
    result = I2C(0, SAR);
    *(volatile uint8_t *)(I2C_BASE(0) + SAR + 1u) = 0x21;
    result |= I2C(0, SAR) << 10;
    *(volatile uint16_t *)(I2C_BASE(0) + SAR) = 0x0123;
    out("narrow_writes", result | I2C(0, SAR) << 20);
    I2C(0, SAR) = 0x2a5;
    out("narrow_reads", *(volatile uint8_t *)(I2C_BASE(0) + SAR) | (uint32_t) * (volatile uint8_t *)(I2C_BASE(0) + SAR + 1u) << 8 | (uint32_t) * (volatile uint16_t *)(I2C_BASE(0) + SAR) << 16);
}

// ---- Master without a slave ----

static void master_questions(report_t out)
{
    reset();
    run(200);
    I2C(0, DATA_CMD) = 1;
    out("disabled_write", levels() << 16 | flags());
    (void)I2C(0, DATA_CMD);
    out("disabled_read", flags());
    setup(MASTER, SLAVE, 0x23, ADDRESS);
    state(out, "idle_flags", "idle_status", "idle_levels");
    (void)I2C(0, DATA_CMD);
    out("empty_read_flags", flags());
    I2C(0, ENABLE) = 0;
    out("empty_read_disabled_flags", flags());
    (void)I2C(0, CLR_INTR);
    out("empty_read_cleared_flags", flags());

    setup(MASTER, SLAVE, 0x23, ADDRESS);
    command(1);
    command(2);
    command(3 | STOP);
    uint32_t value = levels(); // printing would stop the connection
    run(4 * BYTE);
    out("no_slave_start_levels", value);
    state(out, "no_slave_flags", "no_slave_status", "no_slave_levels");
    out("no_slave_source", I2C(0, ABRT_SOURCE));
    command(4 | STOP); // the FIFO is held empty until TX_ABRT is cleared
    out("no_slave_write_levels", levels());
    run(3 * BYTE);
    out("no_slave_write_flags", flags());
    (void)I2C(0, CLR_TX_ABRT);
    out("no_slave_cleared_flags", flags());
    out("no_slave_cleared_source", I2C(0, ABRT_SOURCE));

    // More commands than the FIFO holds
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    for (uint32_t i = 0; i < 20u; ++i)
    {
        command(i);
    }
    state(out, "tx_over_flags", "tx_over_status", "tx_over_levels");

    setup(MASTER_NO_RESTART, SLAVE, ADDRESS | 3u << 10, ADDRESS); // START byte needs RESTART
    command(0);
    run(3 * BYTE);
    out("start_byte_no_restart_flags", flags());
    out("start_byte_no_restart_source", I2C(0, ABRT_SOURCE));
    setup(MASTER, SLAVE, ADDRESS | 3u << 10, ADDRESS);
    command(0x77 | STOP);
    run(4 * BYTE);
    out("start_byte_flags", flags());
    out("start_byte_source", I2C(0, ABRT_SOURCE));
    out("start_byte_levels", levels());

    // Master disabled, slave enabled: a command
    setup(SLAVE, SLAVE, ADDRESS, ADDRESS);
    command(1 | STOP);
    run(3 * BYTE);
    out("master_disabled_flags", flags());
    out("master_disabled_source", I2C(0, ABRT_SOURCE));
    out("master_disabled_levels", levels());
}

// ---- Writes to the slave ----

static void write_questions(report_t out)
{
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(0xa1);
    uint32_t at_once = flags();
    uint32_t at_once_status = status();
    run(3 * BYTE);
    out("write_at_once_flags", at_once);
    out("write_at_once_status", at_once_status);
    state(out, "write_hold_flags", "write_hold_status", "write_hold_levels");
    command(0xa2);
    run(2 * BYTE);
    out("write_second_levels", levels());
    command(0xa3 | STOP);
    run(2 * BYTE);
    state(out, "write_end_flags", "write_end_status", "write_end_levels");
    uint32_t data = I2C(1, DATA_CMD);
    data |= I2C(1, DATA_CMD) << 16;
    out("write_data", data);
    out("write_data_last", I2C(1, DATA_CMD));
    out("write_data_empty", I2C(1, DATA_CMD)); // reads the empty FIFO
    (void)I2C(0, CLR_INTR);
    (void)I2C(1, CLR_INTR);
    out("write_cleared_flags", flags());

    // RESTART in the middle, and by a change of the direction
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(0xa1);
    command(0xa2 | RESTART | STOP);
    run(5 * BYTE);
    out("restart_flags", flags());
    data = I2C(1, DATA_CMD);
    out("restart_data", data | I2C(1, DATA_CMD) << 16);

    setup(MASTER, SLAVE | STOP_DET_IFADDRESSED, 0x23, ADDRESS);
    command(1 | STOP);
    run(3 * BYTE);
    out("other_slave_if_addressed_flags", flags());
    setup(MASTER, SLAVE | STOP_DET_IFADDRESSED, ADDRESS, ADDRESS);
    command(1 | STOP);
    run(3 * BYTE);
    out("this_slave_if_addressed_flags", flags());

    // The slave answers only the address
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    I2C(1, ENABLE) = 0;
    I2C(1, NACK_ONLY) = 1;
    I2C(1, ENABLE) = 1;
    run(BYTE);
    command(1);
    command(2 | STOP);
    run(4 * BYTE);
    state(out, "nack_data_flags", "nack_data_status", "nack_data_levels");
    out("nack_data_source", I2C(0, ABRT_SOURCE));

    // 18 bytes for a slave that does not read them
    for (uint32_t hold = 0; hold < 2u; ++hold)
    {
        setup(MASTER, SLAVE | (hold ? RX_FULL_HOLD : 0), ADDRESS, ADDRESS);
        for (uint32_t i = 1; i < 19u; ++i)
        {
            command(i | (i == 18u ? STOP : 0));
            run(BYTE);
        }
        run(3 * BYTE);
        state(out, hold ? "full_hold_flags" : "full_flags", hold ? "full_hold_status" : "full_status", hold ? "full_hold_levels" : "full_levels");
        uint32_t last = 0;
        for (uint32_t i = 0; i < 18u; ++i)
        {
            last = last << 8 | (I2C(1, DATA_CMD) & 0xffu);
            run(2 * BYTE);
        }
        out(hold ? "full_hold_last" : "full_last", last);
        out(hold ? "full_hold_end_flags" : "full_end_flags", flags());
    }

    // TX_EMPTY with IC_TX_TL and TX_EMPTY_CTRL: bit n after command n, next bits after the time of each byte
    for (uint32_t control = 0; control < 2u; ++control)
    {
        setup(MASTER | (control ? TX_EMPTY_CTRL : 0), SLAVE, ADDRESS, ADDRESS);
        I2C(0, TX_TL) = 2;
        uint32_t result = I2C(0, RAW_INTR) >> 4 & 1u;
        for (uint32_t i = 1; i < 7u; ++i)
        {
            command(i | (i == 6u ? STOP : 0));
            result |= (I2C(0, RAW_INTR) >> 4 & 1u) << i;
        }
        run(4 * HALF_PERIOD);
        for (uint32_t i = 8; i < 24u; ++i)
        {
            run(BYTE / 2);
            result |= (I2C(0, RAW_INTR) >> 4 & 1u) << i;
        }
        out(control ? "tx_empty_control" : "tx_empty", result);
    }
}

// ---- Reads from the slave ----

static void read_questions(report_t out)
{
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(READ);
    run(3 * BYTE);
    state(out, "read_request_flags", "read_request_status", "read_request_levels");
    (void)I2C(1, CLR_RD_REQ);
    out("read_request_cleared_flags", flags());
    run(2 * BYTE);
    out("read_request_later_flags", flags());
    I2C(1, DATA_CMD) = 0xb1;
    run(2 * BYTE);
    state(out, "read_hold_flags", "read_hold_status", "read_hold_levels");
    command(READ | STOP);
    run(BYTE);
    out("read_second_flags", flags());
    I2C(1, DATA_CMD) = 0xb2;
    run(3 * BYTE);
    state(out, "read_end_flags", "read_end_status", "read_end_levels");
    uint32_t data = I2C(0, DATA_CMD);
    out("read_data", data | I2C(0, DATA_CMD) << 16);

    // Words written before and after the request, more than the master reads
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    I2C(1, DATA_CMD) = 0xc1;
    out("early_word_flags", flags());
    out("early_word_source", I2C(1, ABRT_SOURCE));
    command(READ | STOP);
    run(3 * BYTE);
    state(out, "early_read_flags", "early_read_status", "early_read_levels");
    out("early_read_source", I2C(1, ABRT_SOURCE));
    I2C(1, DATA_CMD) = 0xc2;
    out("early_read_write_levels", levels());
    (void)I2C(1, CLR_TX_ABRT);
    I2C(1, DATA_CMD) = 0xc3;
    I2C(1, DATA_CMD) = 0xc4;
    I2C(1, DATA_CMD) = 0xc5;
    out("extra_words_levels", levels());
    run(3 * BYTE);
    state(out, "extra_end_flags", "extra_end_status", "extra_end_levels");
    out("extra_end_source", I2C(1, ABRT_SOURCE));
    out("extra_data", I2C(0, DATA_CMD));

    // Several words without further requests
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(READ);
    command(READ);
    command(READ | STOP);
    run(2 * BYTE);
    (void)I2C(1, CLR_RD_REQ);
    I2C(1, DATA_CMD) = 0xd1;
    I2C(1, DATA_CMD) = 0xd2;
    I2C(1, DATA_CMD) = 0xd3;
    run(5 * BYTE);
    out("bulk_flags", flags());
    out("bulk_levels", levels());

    // Write, then read with and without RESTART
    for (uint32_t no_restart = 0; no_restart < 2u; ++no_restart)
    {
        setup(no_restart ? MASTER_NO_RESTART : MASTER, SLAVE, ADDRESS, ADDRESS);
        command(0xe1);
        command(READ | STOP);
        run(5 * BYTE);
        out(no_restart ? "turn_no_restart_flags" : "turn_flags", flags());
        I2C(1, DATA_CMD) = 0xe2;
        run(3 * BYTE);
        out(no_restart ? "turn_no_restart_end_flags" : "turn_end_flags", flags());
        out(no_restart ? "turn_no_restart_source" : "turn_source", I2C(0, ABRT_SOURCE));
        out(no_restart ? "turn_no_restart_levels" : "turn_levels", levels());
    }

    // 18 bytes for a master that does not read them
    for (uint32_t hold = 0; hold < 2u; ++hold)
    {
        setup(MASTER | (hold ? RX_FULL_HOLD : 0), SLAVE, ADDRESS, ADDRESS);
        for (uint32_t i = 1; i < 19u; ++i)
        {
            command(READ | (i == 18u ? STOP : 0));
            run(2 * BYTE);
            I2C(1, DATA_CMD) = i;
            run(2 * BYTE);
        }
        state(out, hold ? "master_full_hold_flags" : "master_full_flags", hold ? "master_full_hold_status" : "master_full_status",
              hold ? "master_full_hold_levels" : "master_full_levels");
        uint32_t last = 0;
        for (uint32_t i = 0; i < 18u; ++i)
        {
            last = last << 8 | (I2C(0, DATA_CMD) & 0xffu);
            run(2 * BYTE);
        }
        out(hold ? "master_full_hold_last" : "master_full_last", last);
        out(hold ? "master_full_hold_end_flags" : "master_full_end_flags", flags());
    }

    // The slave writes a word with the read bit
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(READ | STOP);
    run(2 * BYTE);
    I2C(1, DATA_CMD) = READ;
    run(3 * BYTE);
    out("slave_read_bit_flags", flags());
    out("slave_read_bit_source", I2C(1, ABRT_SOURCE));
    out("slave_read_bit_levels", levels());
}

// ---- ABORT and disabling ----

static void abort_questions(report_t out)
{
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    I2C(0, ENABLE) = 3;
    run(BYTE);
    out("abort_idle_enable", I2C(0, ENABLE));
    out("abort_idle_flags", flags());

    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(1);
    command(2);
    command(3);
    run(BYTE);
    I2C(0, ENABLE) = 3;
    uint32_t value = I2C(0, ENABLE);
    run(4 * BYTE);
    out("abort_enable", value);
    out("abort_end_enable", I2C(0, ENABLE));
    state(out, "abort_flags", "abort_status", "abort_levels");
    out("abort_source", I2C(0, ABRT_SOURCE));

    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(1);
    run(3 * BYTE);
    I2C(0, ENABLE) = 3; // while SCL is held low
    run(2 * BYTE);
    state(out, "abort_hold_flags", "abort_hold_status", "abort_hold_levels");
    out("abort_hold_source", I2C(0, ABRT_SOURCE));

    // The master is disabled while it holds SCL, then in the last byte
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(1);
    run(3 * BYTE);
    I2C(0, ENABLE) = 0;
    run(BYTE);
    out("disable_hold_enable_status", I2C(0, ENABLE_STATUS));
    state(out, "disable_hold_flags", "disable_hold_status", "disable_hold_levels");
    command(2 | STOP); // does the disabled master still take it?
    run(3 * BYTE);
    out("disable_hold_stop_enable_status", I2C(0, ENABLE_STATUS));
    state(out, "disable_hold_stop_flags", "disable_hold_stop_status", "disable_hold_stop_levels");
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(1 | STOP);
    run(BYTE);
    I2C(0, ENABLE) = 0;
    value = I2C(0, ENABLE_STATUS);
    uint32_t busy_status = status();
    run(3 * BYTE);
    out("disable_busy_enable_status", value);
    out("disable_busy_status", busy_status);
    out("disable_busy_end_enable_status", I2C(0, ENABLE_STATUS));
    state(out, "disable_busy_flags", "disable_busy_end_status", "disable_busy_levels");

    // The slave is disabled: between bytes, and during a read request
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(1);
    run(3 * BYTE);
    I2C(1, ENABLE) = 0;
    out("disable_slave_enable_status", I2C(1, ENABLE_STATUS));
    command(2 | STOP);
    run(3 * BYTE);
    out("disable_slave_end_enable_status", I2C(1, ENABLE_STATUS));
    state(out, "disable_slave_flags", "disable_slave_status", "disable_slave_levels");
    out("disable_slave_source", I2C(0, ABRT_SOURCE));
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(READ | STOP);
    run(3 * BYTE);
    I2C(1, ENABLE) = 0;
    run(3 * BYTE);
    out("disable_request_enable_status", I2C(1, ENABLE_STATUS));
    state(out, "disable_request_flags", "disable_request_status", "disable_request_levels");
    out("disable_request_data", I2C(0, DATA_CMD));
}

// ---- 10-bit addresses and general call ----

static void address_questions(report_t out)
{
    setup(MASTER | MASTER_10BIT, SLAVE | SLAVE_10BIT, 0x2a5, 0x2a5);
    command(0xf1 | STOP);
    run(5 * BYTE);
    out("ten_bit_write_flags", flags());
    out("ten_bit_write_data", I2C(1, DATA_CMD));
    command(READ | STOP);
    run(6 * BYTE);
    out("ten_bit_read_request_flags", flags());
    I2C(1, DATA_CMD) = 0xf2;
    run(3 * BYTE);
    out("ten_bit_read_flags", flags());
    out("ten_bit_read_data", I2C(0, DATA_CMD));
    setup(MASTER | MASTER_10BIT, SLAVE | SLAVE_10BIT, 0x2a6, 0x2a5); // second byte differs
    command(1 | STOP);
    run(5 * BYTE);
    out("ten_bit_second_source", I2C(0, ABRT_SOURCE));
    out("ten_bit_second_flags", flags());
    setup(MASTER | MASTER_10BIT, SLAVE | SLAVE_10BIT, 0x1a5, 0x2a5); // first byte differs
    command(1 | STOP);
    run(5 * BYTE);
    out("ten_bit_first_source", I2C(0, ABRT_SOURCE));
    setup(MASTER_NO_RESTART | MASTER_10BIT, SLAVE | SLAVE_10BIT, 0x2a5, 0x2a5);
    command(READ | STOP);
    run(5 * BYTE);
    out("ten_bit_no_restart_source", I2C(0, ABRT_SOURCE));
    out("ten_bit_no_restart_flags", flags());
    setup(MASTER, SLAVE, 0x2a5, 0x25); // 7-bit addresses ignore the upper bits?
    command(1 | STOP);
    run(3 * BYTE);
    out("seven_bit_upper_target_flags", flags());
    setup(MASTER, SLAVE, 0x25, 0x2a5);
    command(1 | STOP);
    run(3 * BYTE);
    out("seven_bit_upper_own_flags", flags());

    for (uint32_t acknowledge = 0; acknowledge < 2u; ++acknowledge)
    {
        setup(MASTER, SLAVE, ADDRESS | 2u << 10, ADDRESS);
        I2C(1, ACK_GENERAL_CALL) = acknowledge;
        command(0x55 | STOP);
        run(4 * BYTE);
        out(acknowledge ? "general_call_flags" : "general_call_nack_flags", flags());
        out(acknowledge ? "general_call_source" : "general_call_nack_source", I2C(0, ABRT_SOURCE));
        out(acknowledge ? "general_call_data" : "general_call_nack_data", I2C(1, DATA_CMD));
    }
    setup(MASTER, SLAVE, ADDRESS | 2u << 10, ADDRESS);
    command(READ | STOP);
    run(4 * BYTE);
    out("general_call_read_flags", flags());
    out("general_call_read_source", I2C(0, ABRT_SOURCE));
}

// ---- DMA ----

// Starts channel 0 with 16-bit transfers between DATA_CMD of a controller and words
static void dma(uint32_t n, uint32_t receive, volatile uint16_t *words, uint32_t count)
{
    uint32_t control = 1u | 1u << 2 | (receive ? DMA_INCR_WRITE : 1u << 4) | (DREQ_I2C0_TX + 2u * n + receive) << DMA_TREQ;
    REG(DMA + 0x0u) = receive ? I2C_BASE(n) + DATA_CMD : (uint32_t)(uintptr_t)words;
    REG(DMA + 0x4u) = receive ? (uint32_t)(uintptr_t)words : I2C_BASE(n) + DATA_CMD;
    REG(DMA + 0x8u) = count;
    REG(DMA + 0xcu) = control; // channel 0 chains to itself: no chaining
}

static void pause(void)
{
    uint32_t start = SYST_CVR;
    while (((start - SYST_CVR) & 0xffffffu) < 500u)
    {
    }
}

// Words left for the DMA, its request counter, and the FIFO levels (TX, RX) of a controller
static uint32_t dma_state(uint32_t n)
{
    return (REG(DMA + 0x8u) & 0xffu) << 24 | (REG(DMA + 0x800u) & 0xffu) << 16 | I2C(n, TXFLR) << 8 | I2C(n, RXFLR);
}

static void dma_questions(report_t out)
{
    static const char *const write_names[] = {"dma_tx_level_0", "dma_tx_level_3", "dma_tx_level_15"};
    static const char *const end_names[] = {"dma_tx_level_0_later", "dma_tx_level_3_later", "dma_tx_level_15_later"};
    static const char *const flag_names[] = {"dma_tx_level_0_flags", "dma_tx_level_3_flags", "dma_tx_level_15_flags"};
    static const char *const read_names[] = {"dma_rx_level_0", "dma_rx_level_2", "dma_rx_level_7"};
    static const uint8_t transmit_levels[] = {0, 3, 15};
    static const uint8_t receive_levels[] = {0, 2, 7};
    volatile uint16_t words[24];
    for (uint32_t i = 0; i < 24u; ++i)
    {
        words[i] = (uint16_t)(i + 1u);
    }

    // IC_DMA_TDLR and IC_DMA_RDLR, one digit for each of the values 0x1, 0x7, 0x8, 0xf, 0x10, 0x13, 0x103, 0xffff0003
    static const uint32_t values[] = {0x1, 0x7, 0x8, 0xf, 0x10, 0x13, 0x103, 0xffff0003};
    reset();
    uint32_t transmit = 0;
    uint32_t receive = 0;
    for (uint32_t i = 0; i < 8u; ++i)
    {
        I2C(0, DMA_TDLR) = 2;
        I2C(0, DMA_RDLR) = 2;
        I2C(0, DMA_TDLR) = values[i];
        I2C(0, DMA_RDLR) = values[i];
        transmit = transmit << 4 | (I2C(0, DMA_TDLR) & 0xfu);
        receive = receive << 4 | (I2C(0, DMA_RDLR) & 0xfu);
    }
    out("dma_tdlr_values", transmit);
    out("dma_rdlr_values", receive);

    // The first command leaves the FIFO of the master at once
    for (uint32_t i = 0; i < 3u; ++i)
    {
        setup(MASTER, SLAVE, ADDRESS, ADDRESS);
        I2C(0, DMA_TDLR) = transmit_levels[i];
        I2C(0, DMA_CR) = 2;
        dma(0, 0, words, 24);
        pause();
        uint32_t value = dma_state(0);
        run(6 * BYTE);
        uint32_t later = dma_state(0);
        out(write_names[i], value);
        out(end_names[i], later);
        out(flag_names[i], flags());
    }

    // The request is enabled after the DMA was started
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    dma(0, 0, words, 3);
    pause();
    uint32_t value = dma_state(0);
    I2C(0, DMA_CR) = 2;
    pause();
    out("dma_tx_off", value);
    out("dma_tx_on", dma_state(0));

    // A disabled controller, and the abort because nobody answers
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    I2C(0, ENABLE) = 0;
    I2C(0, DMA_CR) = 2;
    dma(0, 0, words, 6);
    pause();
    out("dma_tx_disabled", dma_state(0));
    out("dma_tx_disabled_flags", flags());
    setup(MASTER, SLAVE, 0x23, ADDRESS);
    I2C(0, DMA_CR) = 2;
    dma(0, 0, words, 24);
    run(4 * BYTE);
    out("dma_tx_abort", dma_state(0));
    out("dma_tx_abort_flags", flags());
    (void)I2C(0, CLR_TX_ABRT);
    run(4 * BYTE);
    out("dma_tx_abort_cleared", dma_state(0));
    out("dma_tx_abort_cleared_flags", flags());

    // 5 bytes wait in the FIFO of the slave
    for (uint32_t i = 0; i < 3u; ++i)
    {
        setup(MASTER, SLAVE, ADDRESS, ADDRESS);
        for (uint32_t n = 1; n < 6u; ++n)
        {
            command(n | (n == 5u ? STOP : 0));
        }
        run(8 * BYTE);
        I2C(1, DMA_RDLR) = receive_levels[i];
        I2C(1, DMA_CR) = 1;
        dma(1, 1, words, 10);
        pause();
        out(read_names[i], dma_state(1));
    }
    out("dma_rx_words", (uint32_t)words[0] | (uint32_t)words[1] << 16);

    // The slave answers by DMA that waits for the request of the master
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    I2C(1, DMA_CR) = 2;
    for (uint32_t i = 0; i < 4u; ++i)
    {
        words[i] = (uint16_t)(0x91u + i);
    }
    dma(1, 0, words, 4);
    pause();
    value = dma_state(1);
    uint32_t early = flags();
    command(READ);
    command(READ | STOP);
    run(6 * BYTE);
    out("dma_slave_early", value);
    out("dma_slave_early_flags", early);
    out("dma_slave_end", dma_state(1));
    state(out, "dma_slave_flags", "dma_slave_status", "dma_slave_levels");
    REG(RESETS + SET) = 1u << 2;
}

// ---- Times ----

static uint32_t until(uint32_t start, uint32_t level)
{
    while (((PIN_STATUS(5) & INFROMPAD) != 0) != level && ((start - SYST_CVR) & 0xffffffu) < 400000u)
    {
    }
    return (start - SYST_CVR) & 0xffffffu;
}

static uint32_t until_flag(uint32_t start, uint32_t flag)
{
    while ((I2C(0, RAW_INTR) & flag) == 0 && ((start - SYST_CVR) & 0xffffffu) < 400000u)
    {
    }
    return (start - SYST_CVR) & 0xffffffu;
}

// An address nobody answers, without the slave. Cycles from the command to: first falling edge of SCL (START), 8 periods later, and
// TX_ABRT and STOP_DET. All of them include up to one pass of a polling loop.
// The master drives GPIO4 and 5 itself: the connection by the processor is about 200 cycles late, too slow for these counters
// (the master loses the clock). Only for a board with nothing connected to these pins, see i2c_measure
static void time_questions(report_t out)
{
    static const char *const names[3][5] = {
        {"time_a_first_edge", "time_a_8_periods", "time_a_high", "time_a_abort", "time_a_stop"},
        {"time_b_first_edge", "time_b_8_periods", "time_b_high", "time_b_abort", "time_b_stop"},
        {"time_c_first_edge", "time_c_8_periods", "time_c_high", "time_c_abort", "time_c_stop"}};
    static const uint16_t settings[3][4] = {{1, 400, 600, 2}, {2, 600, 400, 2}, {2, 400, 600, 50}}; // speed, high, low, spike length
    for (uint32_t i = 0; i < 3u; ++i)
    {
        for (uint32_t pass = 0; pass < 2u; ++pass)
        {
            reset();
            REG(PADS_BANK0 + 4u + 4u * 4u) = 0x5au; // input, output enabled, pull-up, schmitt trigger
            REG(PADS_BANK0 + 4u + 4u * 5u) = 0x5au;
            PIN_CTRL(4) = FUNCTION_I2C;
            PIN_CTRL(5) = FUNCTION_I2C;
            I2C(0, CON) = 0x61u | (uint32_t)settings[i][0] << 1;
            I2C(0, settings[i][0] == 1u ? SS_HCNT : FS_HCNT) = settings[i][1];
            I2C(0, settings[i][0] == 1u ? SS_LCNT : FS_LCNT) = settings[i][2];
            I2C(0, SPKLEN) = settings[i][3];
            I2C(0, SDA_HOLD) = 50;
            I2C(0, TAR) = 0x23;
            I2C(0, ENABLE) = 1;
            for (volatile uint32_t wait = 0; wait < 2000u; ++wait)
            {
            }
            uint32_t start = SYST_CVR;
            command(1 | STOP);
            if (pass == 0)
            {
                uint32_t first = until(start, 0);
                uint32_t high = 0;
                uint32_t last = first;
                for (uint32_t n = 0; n < 8u; ++n)
                {
                    uint32_t rise = until(start, 1);
                    last = until(start, 0);
                    high += last - rise;
                }
                out(names[i][0], first);
                out(names[i][1], last - first);
                out(names[i][2], high);
            }
            else
            {
                out(names[i][3], until_flag(start, TX_ABRT));
                out(names[i][4], until_flag(start, STOP_DET));
            }
        }
    }
}

// ---- Questions of the review of the model ----

static const uint32_t alias_offsets[3] = {XOR, SET, CLEAR};

// Is a register with a read side effect read by a write to its alias?
static void alias_questions(report_t out)
{
    static const char *const names[3][5] = {
        {"alias_xor_data_levels", "alias_xor_data_flags", "alias_xor_data_source", "alias_xor_data_next", "alias_xor_data_rxflr"},
        {"alias_set_data_levels", "alias_set_data_flags", "alias_set_data_source", "alias_set_data_next", "alias_set_data_rxflr"},
        {"alias_clear_data_levels", "alias_clear_data_flags", "alias_clear_data_source", "alias_clear_data_next", "alias_clear_data_rxflr"}};
    static const char *const abort_names[3][2] = {
        {"alias_xor_clr_tx_abrt_flags", "alias_xor_clr_intr_flags"},
        {"alias_set_clr_tx_abrt_flags", "alias_set_clr_intr_flags"},
        {"alias_clear_clr_tx_abrt_flags", "alias_clear_clr_intr_flags"}};
    for (uint32_t i = 0; i < 3u; ++i)
    {
        // Two bytes wait in the RX FIFO of the slave, the write goes to IC_DATA_CMD of the slave
        setup(MASTER, SLAVE, ADDRESS, ADDRESS);
        command(0x11);
        command(0x12 | STOP);
        run(4 * BYTE);
        I2C(1, DATA_CMD + alias_offsets[i]) = 0x33;
        run(BYTE);
        out(names[i][0], levels());
        out(names[i][1], flags());
        out(names[i][2], I2C(1, ABRT_SOURCE));
        out(names[i][3], I2C(1, DATA_CMD));
        out(names[i][4], I2C(1, RXFLR));

        // TX_ABRT and STOP_DET of a master without a slave
        setup(MASTER, SLAVE, 0x23, ADDRESS);
        command(1 | STOP);
        run(4 * BYTE);
        I2C(0, CLR_TX_ABRT + alias_offsets[i]) = 0;
        uint32_t value = flags();
        I2C(0, CLR_INTR + alias_offsets[i]) = 0;
        out(abort_names[i][0], value);
        out(abort_names[i][1], flags());
    }

    // Two bytes wait in the RX FIFO of the master, a command is written to an alias of IC_DATA_CMD of the master
    static const char *const master_names[2][4] = {
        {"alias_master_clear_levels", "alias_master_clear_flags", "alias_master_clear_slave_data", "alias_master_clear_first"},
        {"alias_master_set_levels", "alias_master_set_flags", "alias_master_set_slave_data", "alias_master_set_first"}};
    for (uint32_t i = 0; i < 2u; ++i)
    {
        setup(MASTER, SLAVE, ADDRESS, ADDRESS);
        command(READ);
        command(READ | STOP);
        run(2 * BYTE);
        (void)I2C(1, CLR_RD_REQ);
        I2C(1, DATA_CMD) = 0xa1;
        I2C(1, DATA_CMD) = 0xa2;
        run(5 * BYTE);
        if (i == 0)
        {
            I2C(0, DATA_CMD + CLEAR) = 0xffffffffu; // a write of 0 without STOP, or of what was read with its bits cleared
        }
        else
        {
            I2C(0, DATA_CMD + SET) = STOP; // a write with STOP of the byte read
        }
        run(4 * BYTE);
        out(master_names[i][0], levels());
        out(master_names[i][1], flags());
        out(master_names[i][2], I2C(1, DATA_CMD));
        out(master_names[i][3], I2C(0, DATA_CMD));
    }

    // Reads through an alias
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(0x11);
    command(0x12 | STOP);
    run(4 * BYTE);
    uint32_t data = REG(I2C_BASE(1) + SET + DATA_CMD);
    out("alias_read_data", data);
    out("alias_read_data_levels", levels());
    setup(MASTER, SLAVE, 0x23, ADDRESS);
    command(1 | STOP);
    run(4 * BYTE);
    data = REG(I2C_BASE(0) + XOR + CLR_TX_ABRT);
    out("alias_read_clr_tx_abrt", data);
    out("alias_read_clr_tx_abrt_flags", flags());
}

// ABORT while a read can't go on, and a slave disabled while it has to answer a read
static void blocked_read_questions(report_t out)
{
    // The RX FIFO of the master is full and RX_FIFO_FULL_HLD_CTRL is set, a new read is queued
    setup(MASTER | RX_FULL_HOLD, SLAVE, ADDRESS, ADDRESS);
    for (uint32_t i = 1; i < 17u; ++i)
    {
        command(READ | (i == 16u ? STOP : 0));
        run(2 * BYTE);
        I2C(1, DATA_CMD) = i;
        run(2 * BYTE);
    }
    (void)I2C(0, CLR_INTR);
    (void)I2C(1, CLR_INTR);
    command(READ | STOP);
    run(3 * BYTE);
    state(out, "abort_rx_full_before_flags", "abort_rx_full_before_status", "abort_rx_full_before_levels");
    I2C(0, ENABLE) = 3;
    run(3 * BYTE);
    out("abort_rx_full_enable", I2C(0, ENABLE));
    state(out, "abort_rx_full_flags", "abort_rx_full_status", "abort_rx_full_levels");
    out("abort_rx_full_source", I2C(0, ABRT_SOURCE));
    out("abort_rx_full_slave_source", I2C(1, ABRT_SOURCE));
    I2C(1, DATA_CMD) = 0xc1; // the slave answers, the FIFO of the master is still full
    run(3 * BYTE);
    out("rx_full_answer_enable", I2C(0, ENABLE));
    state(out, "rx_full_answer_flags", "rx_full_answer_status", "rx_full_answer_levels");
    out("rx_full_answer_source", I2C(0, ABRT_SOURCE));
    out("rx_full_answer_first", I2C(0, DATA_CMD)); // makes room for one byte
    run(3 * BYTE);
    out("rx_full_room_enable", I2C(0, ENABLE));
    state(out, "rx_full_room_flags", "rx_full_room_status", "rx_full_room_levels");
    out("rx_full_room_source", I2C(0, ABRT_SOURCE));
    out("rx_full_room_slave_source", I2C(1, ABRT_SOURCE));

    // The slave holds SCL after a read request, the master aborts
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(READ | STOP);
    run(3 * BYTE);
    I2C(0, ENABLE) = 3;
    run(2 * BYTE);
    out("abort_request_enable", I2C(0, ENABLE));
    state(out, "abort_request_flags", "abort_request_status", "abort_request_levels");
    out("abort_request_source", I2C(0, ABRT_SOURCE));
    I2C(1, DATA_CMD) = 0xb1;
    run(3 * BYTE);
    out("abort_request_end_enable", I2C(0, ENABLE));
    state(out, "abort_request_end_flags", "abort_request_end_status", "abort_request_end_levels");
    out("abort_request_end_source", I2C(0, ABRT_SOURCE));
    out("abort_request_end_slave_source", I2C(1, ABRT_SOURCE));
    out("abort_request_end_data", I2C(0, DATA_CMD));

    // The slave is disabled during a read request, then the master aborts, then the slave is enabled and writes
    setup(MASTER, SLAVE, ADDRESS, ADDRESS);
    command(READ | STOP);
    run(3 * BYTE);
    I2C(1, ENABLE) = 0;
    run(3 * BYTE);
    I2C(1, DATA_CMD) = 0xb2;
    run(3 * BYTE);
    out("disable_request_write_enable_status", I2C(1, ENABLE_STATUS));
    state(out, "disable_request_write_flags", "disable_request_write_status", "disable_request_write_levels");
    I2C(0, ENABLE) = 3;
    run(3 * BYTE);
    out("disable_request_abort_enable", I2C(0, ENABLE));
    out("disable_request_abort_enable_status", I2C(1, ENABLE_STATUS));
    state(out, "disable_request_abort_flags", "disable_request_abort_status", "disable_request_abort_levels");
    out("disable_request_abort_source", I2C(0, ABRT_SOURCE));
    out("disable_request_abort_data", I2C(0, DATA_CMD));
}

void i2c_measure(void (*report)(const char *name, uint32_t value), uint32_t drive_pins)
{
    is_rp2040 = ((CPUID >> 4) & 0xfffu) == 0xc60u;
    register_questions(report);
    master_questions(report);
    write_questions(report);
    read_questions(report);
    abort_questions(report);
    address_questions(report);
    dma_questions(report);
    if (drive_pins)
    {
        time_questions(report);
    }
    alias_questions(report);
    blocked_read_questions(report);
    for (uint32_t pin = 4; pin < 8u; ++pin)
    {
        PIN_CTRL(pin) = 31;
    }
}
