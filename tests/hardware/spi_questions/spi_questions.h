/**
 * spi_questions.h
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define SPI_QUESTIONS_DONE 0x600dd00du

// The order is the one of the words in struct spi_results
#define SPI_RESULTS(X)                                                                      \
    X(reset_cr0, "after a reset: CR0")                                                      \
    X(reset_cpsr, "  CPSR")                                                                 \
    X(reset_sr_ris, "  SR | RIS << 8")                                                      \
    X(cr0_dss, "CR0 = 0: CR0")                                                              \
    X(cpsr_odd, "CPSR = 0xff: CPSR")                                                        \
    X(dmacr, "DMACR = 0xffffffff: DMACR")                                                   \
    X(idle_reset, "after a reset, SSE = 0: pins (CSn | SCK << 1 | TX << 2 | OE << 4..6)")   \
    X(idle_sse, "  mode 0, SSE = 1: pins")                                                  \
    X(idle_spo_off, "  SPO = 1, SSE = 0: pins")                                             \
    X(idle_spo_on, "  SPO = 1, SSE = 1: pins")                                              \
    X(off_sr, "SSE = 0, DR written: SR")                                                    \
    X(off_later_sr, "  100 bit periods later: SR")                                          \
    X(off_on_sr, "  SSE = 1, 100 bit periods later: SR")                                    \
    X(cpsr0_sr, "CPSR = 0, SSE = 1, DR written, 2^20 cycles later: SR")                     \
    X(cpsr0_later_sr, "  CPSR = 254, 100 bit periods later: SR")                            \
    X(cpsr0_busy, "8 frames of 16 bits, cycles until BSY = 0, CPSR = 0")                   \
    X(cpsr2_busy, "  CPSR = 2")                                                             \
    X(cpsr254_busy, "  CPSR = 254")                                                         \
    X(stop_sr, "3 words, SSE = 0 in the first frame, 100 bit periods later: SR")            \
    X(stop_rx_1, "  RX words read")                                                         \
    X(stop_on_sr, "  SSE = 1, 100 bit periods later: SR")                                   \
    X(stop_rx_2, "  RX words read")                                                         \
    X(stop_last, "  last word (0x5a, 0x3c, 0x96 were sent)")                                \
    X(kept_rx, "one word in RX, SSE = 0: SR")                                               \
    X(byte_low, "16-bit frames, 8-bit write of 0xa5 to DR: received")                       \
    X(byte_high, "  8-bit write of 0xa5 to DR + 1: received")                               \
    X(high_bits, "8-bit frames, DR = 0xff3c: received")                                     \
    X(byte_read, "16-bit frame 0x1234, 8-bit read of DR + 1")                               \
    X(byte_read_sr, "  SR")                                                                 \
    X(alias_set, "2 words in RX, SET alias of DR written with 0: words left")               \
    X(alias_xor, "  XOR alias: words left")                                                 \
    X(alias_clear, "  CLEAR alias: words left")                                             \
    X(alias_read, "2 words in RX, DR read at +0x2000: words left")                          \
    X(over_ris, "9 words: RIS")                                                             \
    X(over_set, "  ICR = 1 with the SET alias: RIS")                                        \
    X(over_xor, "9 words, ICR = 1 with the XOR alias: RIS")                                 \
    X(over_clear, "9 words, ICR = 1 with the CLEAR alias: RIS")                             \
    X(over_write, "9 words, ICR = 1: RIS")                                                  \
    X(slave_oe_high, "slave, CSn high: pins")                                               \
    X(slave_oe_low, "  CSn low: pins")                                                      \
    X(slave_oe_sod, "  CSn low, SOD = 1: pins")                                             \
    X(slave0_held, "slave, SPH = 0, 0xa5 0x3c with CSn held low: RX words")                 \
    X(slave0_held_1, "  first")                                                             \
    X(slave0_held_2, "  second")                                                            \
    X(slave0_held_tx, "  sent, TX had 0x96 0x69")                                           \
    X(slave0_pulsed, "  CSn high between the frames: RX words")                             \
    X(slave0_pulsed_1, "  first")                                                           \
    X(slave0_pulsed_2, "  second")                                                          \
    X(slave0_pulsed_tx, "  sent")                                                           \
    X(slave1_held, "slave, SPH = 1, CSn held low: RX words")                                \
    X(slave1_held_1, "  first")                                                             \
    X(slave1_held_2, "  second")                                                            \
    X(slave1_held_tx, "  sent")                                                             \
    X(slave_empty_tx, "slave, SPH = 1, TX had only 0x96: sent")                             \
    X(slave_empty_next, "  again, TX is empty: sent")                                       \
    X(slave_cut, "slave, SPH = 1, CSn high after 4 of 8 bits: RX words")                    \
    X(slave_cut_next, "  then a whole frame 0xa5: RX words")                                \
    X(slave_cut_value, "  first word") \
    X(pick0_full, "slave, SPH = 0, 8 words in TX (0x96 0x69 0 ...), CSn high: SR") \
    X(pick0_low, "  CSn low without a clock: SR") \
    X(pick0_high, "  CSn high again: SR") \
    X(pick0_sent, "  CSn low, a frame: sent") \
    X(pick0_after, "  SR after it") \
    X(cut0_sent, "  the same with CSn high after 4 bits, then a whole frame: sent") \
    X(pick1_full, "slave, SPH = 1, 8 words in TX (0x96 0x69 0 ...), CSn high: SR") \
    X(pick1_low, "  CSn low without a clock: SR") \
    X(pick1_high, "  CSn high again: SR") \
    X(pick1_sent, "  CSn low, a frame: sent") \
    X(pick1_after, "  SR after it") \
    X(cut1_sent, "  the same with CSn high after 4 bits, then a whole frame: sent") \
    X(ti_rx, "TI master, 8-bit frame, RX read") \
    X(ti_rx_count, "  TI master, RX words") \
    X(ti_rx_phase, "TI master, SPO = SPH = 1, RX read") \
    X(ti_rx_phase_count, "  TI master, SPO = SPH = 1, RX words") \
    X(mwire_rx, "Microwire master, 8-bit data, RX read") \
    X(mwire_rx_count, "  Microwire master, RX words") \
    X(mwire_rx16, "Microwire master, 16-bit data, RX read") \
    X(mwire_rx16_count, "  Microwire master, 16-bit RX words") \
    X(mwire_back_rx_count, "Microwire master, 3 back-to-back frames, RX words") \
    X(ti_slave_idle, "TI slave, idle pins") \
    X(ti_slave_oe, "TI slave, FSS pulse done: pins") \
    X(ti_slave_rx_count, "TI slave, RX words") \
    X(ti_slave_rx, "TI slave, RX read") \
    X(ti_slave_sent, "TI slave, TX had 0x96: sent") \
    X(ti_slave_empty_sent, "TI slave, TX empty: sent") \
    X(mwire_slave_control_oe, "Microwire slave, after control: pins") \
    X(mwire_slave_data_oe, "Microwire slave, after wait: pins") \
    X(mwire_slave_rx_count, "Microwire slave, control RX words") \
    X(mwire_slave_rx, "Microwire slave, control RX read") \
    X(mwire_slave_sent, "Microwire slave, TX had 0x96: sent") \
    X(ti_slave_end, "TI slave, LSB 1, no next frame: TX + 2 * OE at the last rise, fall, 1 period later") \
    X(ti_slave_back10, "TI slave, LSB 1, next MSB 0: TX + 2 * OE at the last rise, fall, next rise, fall") \
    X(ti_slave_back01, "TI slave, LSB 0, next MSB 1: the same")

// Changes seen by polling. One trace is the number of changes, then pairs: time in cycles of clk_peri from the start, state.
// State: CSn, SCK, TX, output enable of TX | SR << 4 | RIS << 12
#define SPI_TRACES(X)                                                                       \
    X("mode 0, 1 frame of 4 bits (0xa)")                                                    \
    X("mode 1, 1 frame")                                                                    \
    X("mode 2, 1 frame")                                                                    \
    X("mode 3, 1 frame")                                                                    \
    X("mode 0, 3 frames (0xa 0x5 0xa)")                                                     \
    X("mode 1, 3 frames")                                                                   \
    X("mode 0, 1 frame, bit period 2 times longer")                                         \
    X("mode 0, 3 frames, 1 word read 16 bit periods after the end")                         \
    X("  RTRIS set, 1 word read")                                                           \
    X("  RTRIS set, ICR = 2")                                                               \
    X("mode 0, 1 frame, 6 bit periods after the end CR0 is written")                        \
    X("mode 0, 1 frame of 8 bits (0xa5)")                                                   \
    X("mode 0, 1 frame, its word read 40 bit periods after the end")                        \
    X("mode 0, 1 frame, its word read 16 bit periods after the end")                        \
    X("TI, 1 frame of 8 bits")                                                               \
    X("TI, 1 frame of 8 bits, SPO = 1")                                                      \
    X("TI, 1 frame of 8 bits, SPH = 1")                                                      \
    X("TI, 1 frame of 8 bits, SPO = SPH = 1")                                                \
    X("TI, 3 back-to-back frames of 8 bits")                                                 \
    X("TI, 3 back-to-back frames, SPO = SPH = 1")                                            \
    X("Microwire, 1 frame, 8-bit control and 8-bit data")                                    \
    X("Microwire, 3 back-to-back frames, 8-bit control and data")                            \
    X("Microwire, 1 frame, 8-bit control and 16-bit data")                                   \
    X("Microwire, 1 frame, SPO = SPH = 1")                                                   \
    X("TI, 2 back-to-back frames of 8 bits, the last bit is 1")

#define SPI_TRACE_COUNT 25
#define SPI_TRACE_LENGTH 120

struct spi_trace
{
    uint32_t count;
    struct
    {
        uint32_t time;
        uint32_t state;
    } change[SPI_TRACE_LENGTH];
};

struct spi_results
{
    uint32_t cpuid;
#define X(name, text) uint32_t name;
    SPI_RESULTS(X)
#undef X
    uint32_t bit_period;
    struct spi_trace trace[SPI_TRACE_COUNT];
    uint32_t done;
};

void spi_measure(volatile struct spi_results *r);
