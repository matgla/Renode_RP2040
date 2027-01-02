/**
 * uart_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define UART_QUESTIONS_DONE 0x600dd00du

// The order is the one of the words in struct uart_results. Names with [n] are arrays.
// "pins" is TX level | TX OE << 1 | RTS level << 2 | RTS OE << 3
// "drained" is the number of characters read | OE of each of the first 16 << 16
#define UART_RESULTS(X)                                                                          \
    X(reset_fr, 1, "after a reset, no pin selected: FR")                                         \
    X(reset_ris, 1, "  RIS")                                                                     \
    X(reset_cr, 1, "  CR")                                                                       \
    X(reset_ibrd, 1, "  IBRD | FBRD << 16")                                                      \
    X(reset_lcr, 1, "  LCR_H | IFLS << 8 | DMACR << 16")                                         \
    X(reset_dr, 1, "  DR read from the empty FIFO")                                              \
    X(reset_imsc, 1, "  IMSC = 0xffffffff: IMSC")                                                \
    X(nopin_fr, 1, "no pin selected, CR = 0x301, 100 bits later: FR")                            \
    X(nopin_ris, 1, "  RIS")                                                                     \
    X(nopin_dr, 1, "  DR")                                                                       \
    X(nopin_drained, 1, "  drained after it")                                                    \
    X(off_fr, 1, "Q1 UARTEN = 0, DR written: FR")                                                \
    X(off_later_fr, 1, "  100 bits later: FR")                                                   \
    X(off_on_fr, 1, "  UARTEN = 1, at once: FR")                                                 \
    X(off_end_fr, 1, "  100 bits later: FR")                                                     \
    X(txe_fr, 1, "Q1 UARTEN = 1, TXE = 0, DR written, 100 bits later: FR")                       \
    X(on_fr, 1, "Q1 UARTEN = 1, DR written, at once: FR")                                        \
    X(full_on, 1, "Q2 writes until TXFF, FEN = 1, UARTEN = 1")                                   \
    X(full_off, 1, "  FEN = 1, UARTEN = 0")                                                      \
    X(full_on_fen0, 1, "  FEN = 0, UARTEN = 1, 1 bit between the writes")                        \
    X(full_off_fen0, 1, "  FEN = 0, UARTEN = 0")                                                 \
    X(time_1, 6, "Q3 cycles from DR to BUSY = 0, 1 character: 8N1 7E2 5N1 8O1 6N2 8S1 (stick)")  \
    X(time_2, 6, "Q3 2 characters")                                                              \
    X(time_32, 6, "Q3 32 characters")                                                            \
    X(tx_ris_fen, 1, "Q4 after LCR_H with FEN = 1: RIS")                                         \
    X(tx_ris_en, 1, "  after CR = 0x301: RIS")                                                   \
    X(tx_level, 8, "Q4 characters in the TX FIFO when TXRIS is set, TXIFLSEL 0-7")               \
    X(tx_clear_level, 8, "Q4 characters in the TX FIFO when a write clears TXRIS, TXIFLSEL 0-7") \
    X(tx_icr, 1, "Q4 level at the trigger, TXRIS set, ICR: RIS")                                 \
    X(tx_icr_later, 1, "  FIFO empty later: RIS")                                                \
    X(tx_icr_next, 1, "  1 more character sent: RIS")                                            \
    X(tx_fen0_1, 1, "Q4 FEN = 0, 1 character sent: RIS")                                         \
    X(tx_fen0_icr, 1, "  ICR: RIS")                                                              \
    X(tx_fen0_2, 1, "  1 character written, 3 bits later: RIS")                                  \
    X(tx_fen0_3, 1, "  ICR, a second one waits in the FIFO: RIS")                                \
    X(tx_fen0_4, 1, "  100 bits later: RIS")                                                     \
    X(tx_ifls_ris, 1, "Q4 UARTEN = 0, 10 characters, TXIFLSEL 2 -> 0 -> 2: RIS << 16 | RIS")     \
    X(rx_level, 8, "Q5 characters in the RX FIFO when RXRIS is set, RXIFLSEL 0-7")               \
    X(rx_clear_level, 8, "Q5 characters left when reads clear RXRIS, RXIFLSEL 0-7")              \
    X(rx_icr, 1, "Q5 RXIFLSEL 2, 16 characters, ICR = 0x10: RIS")                                \
    X(rx_icr_next, 1, "  17th character: RIS")                                                   \
    X(rx_icr_cross, 1, "  read to 15, then 1 character: RIS")                                    \
    X(rx_fen0, 1, "Q5 FEN = 0, 1 character: RIS")                                                \
    X(rx_fen0_icr, 1, "  ICR = 0x10: RIS")                                                       \
    X(rx_fen0_read, 1, "  read, 1 character: RIS")                                               \
    X(rx_ifls_ris, 1, "Q5 5 characters, RXIFLSEL 2 -> 0 -> 2: RIS << 16 | RIS")                  \
    X(over_count, 1, "Q7 characters sent when OERIS is set, FEN = 1")                            \
    X(over_rsr, 1, "  RSR")                                                                      \
    X(over_drained, 1, "  drained")                                                              \
    X(over_last, 1, "  last character, 0, 1, 2 ... were sent")                                   \
    X(over_rsr_read, 1, "  RSR after the reads")                                                 \
    X(over_next, 1, "  1 more character: DR")                                                    \
    X(over_rsr_next, 1, "  RSR")                                                                 \
    X(over_ris, 1, "  RIS")                                                                      \
    X(over_next2, 1, "  1 more character: DR")                                                   \
    X(over_rsr_next2, 1, "  RSR")                                                                \
    X(over_room, 1, "Q7 overrun, 1 read, 1 more character: RSR")                                 \
    X(over_room_last, 1, "  its DR")                                                             \
    X(over_ecr, 1, "Q7 overrun, ECR = 0: RSR")                                                   \
    X(over_ecr_drained, 1, "  drained")                                                          \
    X(over_ecr_ris, 1, "  RIS")                                                                  \
    X(over_ecr_next, 1, "  1 more character: DR")                                                \
    X(over_fen0_count, 1, "Q7 characters sent when OERIS is set, FEN = 0")                       \
    X(over_fen0_dr, 1, "  DR")                                                                   \
    X(alias_left, 3, "Q8 2 characters in RX, DR written by XOR, SET, CLEAR: left in RX")         \
    X(alias_sent, 3, "  characters sent")                                                        \
    X(alias_value, 3, "  last one (0x11 0x22 in RX, 0x05 written)")                              \
    X(alias_read, 1, "Q8 2 characters in RX, DR read at +0x2000: left")                          \
    X(byte_read, 1, "Q8 2 characters in RX, 8-bit read of DR + 1: value | left << 16")           \
    X(alias_icr, 3, "Q8 RXRIS set, ICR = 0x10 by XOR, SET, CLEAR: RIS")                \
    X(alias_rsr, 3, "Q8 overrun, RSR written with 0 by XOR, SET, CLEAR: RSR")                    \
    X(baud_ibrd, 1, "Q9 IBRD 64 -> 128 without LCR_H: cycles of 1 character")                    \
    X(baud_ibrd_read, 1, "  IBRD read before LCR_H")                                             \
    X(baud_ibrd_lcr, 1, "  after LCR_H: cycles")                                                 \
    X(baud_plain, 1, "Q9 FBRD = 0: cycles of 30 characters")                                     \
    X(baud_fbrd, 1, "Q9 FBRD 0 -> 32 without LCR_H: cycles of 30")                                     \
    X(baud_fbrd_lcr, 1, "  after LCR_H: cycles of 30")                                           \
    X(baud_both_same, 1, "Q9 IBRD 64 -> 128, then FBRD = 0, without LCR_H: cycles of 30")        \
    X(baud_both, 1, "  then FBRD = 32, without LCR_H: cycles of 30")                             \
    X(baud_both_reversed, 1, "Q9 FBRD = 32, then IBRD 64 -> 128, without LCR_H: cycles of 30")   \
    X(baud_middle, 1, "Q9 IBRD 64 -> 128 and LCR_H 3 bits after DR: cycles")                     \
    X(baud_0_fr, 1, "Q9 IBRD = 0, DR written, 1000 bits later: FR")                              \
    X(baud_0_later, 1, "  IBRD = 64 and LCR_H, 100 bits later: FR")                              \
    X(baud_0_frac, 1, "Q9 IBRD = 0, FBRD = 32, DR written, 1000 bits later: FR")                 \
    X(stop_rx, 2, "Q10 UARTEN, TXE cleared in the 1st of 3 characters: received")                \
    X(stop_fr, 2, "  100 bits later: FR")                                                        \
    X(stop_rx_2, 2, "  set again, 100 bits later: received")                                     \
    X(stop_last, 2, "  last character (0x5a 0x3c 0x96 were sent)")                               \
    X(fen_tx_before, 1, "Q10 UARTEN = 0, 3 characters in TX: FR")                                \
    X(fen_tx_off, 1, "  FEN = 0: FR")                                                            \
    X(fen_tx_on, 1, "  FEN = 1: FR")                                                             \
    X(fen_rx_off, 1, "Q10 3 characters in RX, FEN = 0: FR")                                      \
    X(fen_rx_on, 1, "  FEN = 1: FR")                                                             \
    X(fen_rx_drained, 1, "  drained")                                                            \
    X(kept_rx, 1, "Q10 3 characters in RX, UARTEN 0, 1: drained")                                \
    X(off_rx, 2, "Q11 UARTEN = 0, RXE = 0 for a whole character: received")                      \
    X(cut_rx, 2, "Q11 UARTEN, RXE cleared in the 4th bit: received")                             \
    X(cut_dr, 2, "  DR")                                                                         \
    X(late_rx, 2, "Q11 UARTEN, RXE set in the 4th bit of 0xff: received")                        \
    X(good_dr, 1, "Q12 software frame 0xa5: DR")                                                 \
    X(good_ris, 1, "  RIS")                                                                      \
    X(fe_dr, 1, "Q12 0xa5 with a low stop bit: DR")                                              \
    X(fe_ris, 1, "  RIS")                                                                        \
    X(fe_rsr_before, 1, "  RSR before the read of DR")                                           \
    X(fe_rsr_after, 1, "  RSR after it")                                                         \
    X(fe_left, 1, "  drained after it")                                                          \
    X(fe2_dr, 1, "Q12 8N2, second stop bit low: DR")                                             \
    X(pe_dr, 1, "Q12 8E1, wrong parity: DR")                                                     \
    X(pe_ris, 1, "  RIS")                                                                        \
    X(break_dr, 4, "Q12 break of 9.3, 10.3, 30, 100 bits: first DR")                             \
    X(break_ris, 4, "  RIS")                                                                     \
    X(break_left, 4, "  drained after it")                                                       \
    X(break_next, 1, "Q12 break of 100 bits, then 0xa5: last DR")                                \
    X(break_odd, 1, "Q12 8O1, break of 30 bits: DR")                                             \
    X(rsr_good, 1, "Q13 good, FE, good in RX: RSR")                                              \
    X(rsr_steps, 3, "  after each read of DR: DR << 16 | RSR")                                   \
    X(wlen_dr, 4, "WLEN 5-8, loopback of 0xff: DR")                                              \
    X(empty_dr, 1, "DR of an empty FIFO after 0x5a was read")                                    \
    X(loop_fr, 5, "Q14 LBE, CR bits none, DTR, RTS, OUT1, OUT2: FR")                             \
    X(loop_pins, 5, "  pins")                                                                    \
    X(loop_outside, 1, "Q14 LBE, software frame on the RX pin: received")                        \
    X(pins_reset, 1, "Q15 block in reset, function selected: pins")                              \
    X(pins_off, 1, "  after the reset, UARTEN = 0: pins")                                        \
    X(pins_on, 1, "  CR = 0x301: pins")                                                          \
    X(pins_rts, 1, "  CR = 0xb01 (RTS): pins")                                                   \
    X(pins_rts_off, 1, "  CR = 0xb00 (RTS, UARTEN = 0): pins")                                   \
    X(pins_brk_off, 1, "  BRK = 1, UARTEN = 0, 20 bits later: pins")                             \
    X(pins_brk_txe, 1, "  BRK = 1, UARTEN = 1, TXE = 0, 20 bits later: pins")                    \
    X(rts_high, 8, "Q16 RTSEN, characters in RX when RTS goes high, RXIFLSEL 0-7")               \
    X(rts_low, 8, "  characters in RX when RTS goes low")                                        \
    X(rts_fen0, 1, "Q16 RTSEN, FEN = 0, pins: empty | 1 character << 8 | read << 16")            \
    X(rts_manual, 1, "Q16 RTSEN, CR.RTS = 1, pins: empty | 16 characters << 8")                  \
    X(cts_fr, 2, "Q16 CTS pin low, high: FR")                                                    \
    X(cts_ris, 2, "  RIS, cleared before the change")                                            \
    X(cts_wait_fr, 1, "Q16 CTSEN, CTS high, DR written, 100 bits later: FR")                     \
    X(dreq_tx_off, 1, "Q17 TXDMAE, UARTEN = 0, FEN = 1: characters moved by the DMA")            \
    X(dreq_tx_off_fr, 1, "  FR")                                                                 \
    X(dreq_tx_fen0, 1, "Q17 TXDMAE, UARTEN = 0, FEN = 0: characters")                            \
    X(dreq_tx_disabled, 1, "Q17 TXDMAE = 0: characters")                                         \
    X(dreq_tx_hold, 1, "Q17 TXDMAE, UARTEN = 1, TXE = 0, FEN = 1: characters")                   \
    X(dreq_tx_hold_fr, 1, "  FR")                                                                \
    X(dreq_tx_hold_fen0, 1, "  FEN = 0: characters")                                             \
    X(dreq_tx_sram, 1, "Q17 TREQ of TX, DMA writes to SRAM, UARTEN = 1: bytes in 100 bits")      \
    X(dreq_tx_time, 1, "Q17 100 characters by the DMA: cycles to BUSY = 0")                      \
    X(dreq_tx_received, 1, "  OERIS and TX transfers left: RIS << 16 | left")                    \
    X(dreq_rx, 1, "Q17 3 characters in RX below the trigger: characters moved by the DMA")       \
    X(dreq_rx_early, 1, "Q17 RXDMAE first, 3 characters, 50 bits later the channel: characters") \
    X(dreq_rx_early_more, 1, "  3 more: characters")                                             \
    X(dreq_rx_late, 1, "Q17 channel first, RXDMAE later: characters")                            \
    X(dreq_rx_off, 1, "Q17 3 in RX, UARTEN = 0: characters")                                     \
    X(dreq_rx_disabled, 1, "Q17 RXDMAE = 0: characters")                                         \
    X(dreq_rx_fen0, 1, "Q17 FEN = 0, 1 in RX: characters")                                       \
    X(dreq_err_off, 1, "Q17 good, FE, good in RX, DMAONERR = 0: characters")                     \
    X(dreq_err_on, 1, "  DMAONERR = 1: characters")                                              \
    X(dreq_err_icr, 1, "  ICR = 0x7ff: characters")                                              \
    X(dreq_err_first, 1, "Q17 channel waits, DMAONERR = 1, good, FE, good: characters")          \
    X(dreq_err_first_icr, 1, "  ICR = 0x7ff: characters")                                        \
    X(full_fr, 1, "Q18 UARTEN = 0, 34 characters written: FR")                                   \
    X(full_received, 1, "  UARTEN = 1: received")                                                \
    X(full_last, 1, "  last one (0, 1, 2 ... were written)")

// Changes seen by polling. One trace is the number of changes, then pairs: time in cycles of clk_peri from the start, state.
// State: FR | RIS << 9 | pins << 20. The time 0 is just before DR is written, unless the name says something else.
#define UART_TRACES(X)                                                                           \
    X("Q1 Q14 Q15: loopback, 1 character 0x55")                                                  \
    X("Q3: loopback, 3 characters 0x55")                                                         \
    X("Q3: loopback, 8N2, 1 character 0x55")                                                     \
    X("Q1: UARTEN = 0, 1 character written before, time 0 is UARTEN = 1")                        \
    X("Q6: RTIM = 1, loopback, 2 characters, 1 read 16 bits after RXFE = 0")                               \
    X("Q6: RTIM = 1, loopback, 2 characters, 1 read when RTRIS is set")                                    \
    X("Q6: RTIM = 1, loopback, 1 character, read when RTRIS is set")                                       \
    X("Q6: RTIM = 1, loopback, 1 character, ICR when RTRIS is set")                                        \
    X("Q6: RTIM = 1, loopback, 1 character, a second one is sent 20 bits after RXFE = 0")                  \
    X("Q6: RTIM = 1, loopback, 1 character, ICR 16 bits after RXFE = 0")                                   \
    X("Q6: RTIM = 1, loopback, FEN = 0, 1 character")                                                      \
    X("Q6: RTIM = 1, loopback, 1 character, UARTEN = 0 16 bits after RXFE = 0")                            \
    X("Q7: loopback, RX full, 1 character")                                                      \
    X("Q10: loopback, 3 characters, UARTEN = 0 after 3 bits")                                    \
    X("Q10: loopback, 3 characters, TXE = 0 after 3 bits")                                       \
    X("Q12: break of 100 bits on RX, time 0 is its start")                                       \
    X("Q15: BRK = 1 on an idle line, time 0 is BRK = 1, BRK = 0 after 20 bits")                  \
    X("Q15: 2 characters 0x55, BRK = 1 after 3 bits")                                            \
    X("Q15: BRK = 1 for 30 bits, 1 character written after 3 bits")                              \
    X("Q16: CTSEN, CTS high, character waits, time 0 is CTS low")                                \
    X("Q16: CTSEN, 2 characters, CTS high after 3 bits, low after 40")                           \
    X("Q4: 20 characters, TXIFLSEL 2")                                                           \
    X("Q6: loopback, 1 character, RTIM = 1 60 bits after RXFE = 0")                              \
    X("Q9: 2 characters 0x55, IBRD 64 -> 128 and LCR_H after 3 bits")

#define UART_TRACE_COUNT 24
#define UART_TRACE_LENGTH 50

struct uart_trace
{
    uint32_t count;
    struct
    {
        uint32_t time;
        uint32_t state;
    } change[UART_TRACE_LENGTH];
};

struct uart_results
{
    uint32_t cpuid;
#define X(name, count, text) uint32_t name[count];
    UART_RESULTS(X)
#undef X
    uint32_t bit_period;
    struct uart_trace trace[UART_TRACE_COUNT];
    uint32_t done;
};

void uart_measure(volatile struct uart_results *r);
