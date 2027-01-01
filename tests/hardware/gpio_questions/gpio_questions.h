/**
 * gpio_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define GPIO_QUESTIONS_DONE 0x600dd00du
#define GPIO_UNMEASURED 0xdeadc0deu

#define GPIO_BANK0_MAX 48
#define GPIO_QSPI_PADS 6
#define GPIO_QSPI_PINS 8
#define GPIO_SUMMARY_COUNT 12

// The order is the one of the words in struct gpio_results. All values are
// raw register values or the small fields/nibbles named in the text. [DS]
// describes the register layout; [HW] is obtained only by running this file.
#define GPIO_RESULTS(X)                                                                            \
    X(q1_bank0_voltage, "Q1 PADS_BANK0.VOLTAGE_SELECT")                                          \
    X(q1_qspi_voltage, "Q1 PADS_QSPI.VOLTAGE_SELECT")                                            \
    X(q1_swclk_pad, "Q1 PADS_BANK0.SWCLK")                                                       \
    X(q1_swd_pad, "Q1 PADS_BANK0.SWD")                                                           \
    X(q2_ie0_status, "Q2 IE=0, pull-up: GPIO16 STATUS")                                          \
    X(q2_ie0_gpio_in, "Q2 IE=0, pull-up: SIO GPIO_IN bit16")                                     \
    X(q2_ie0_intr, "Q2 IE=0, pull-up: GPIO16 INTR nibble")                                       \
    X(q3_o1_status, "Q3 INOVER=1, pad low: GPIO17 STATUS")                                       \
    X(q3_o1_gpio_in, "Q3 INOVER=1, pad low: SIO GPIO_IN bit17")                                  \
    X(q3_o1_intr, "Q3 INOVER=1, pad low: GPIO17 INTR nibble")                                    \
    X(q3_o1_ints, "Q3 INOVER=1, pad low: GPIO17 PROC0 INTS nibble")                             \
    X(q3_o1_pwm, "Q3 INOVER=1: PWM rising-edge count")                                           \
    X(q3_o2_status, "Q3 INOVER=2, pad high: GPIO17 STATUS")                                      \
    X(q3_o2_gpio_in, "Q3 INOVER=2, pad high: SIO GPIO_IN bit17")                                 \
    X(q3_o2_intr, "Q3 INOVER=2, pad high: GPIO17 INTR nibble")                                   \
    X(q3_o2_ints, "Q3 INOVER=2, pad high: GPIO17 PROC0 INTS nibble")                            \
    X(q3_o2_pwm, "Q3 INOVER=2: PWM falling-edge count")                                          \
    X(q3_o3_status, "Q3 INOVER=3, pad low: GPIO17 STATUS")                                       \
    X(q3_o3_gpio_in, "Q3 INOVER=3, pad low: SIO GPIO_IN bit17")                                  \
    X(q3_o3_intr, "Q3 INOVER=3, pad low: GPIO17 INTR nibble")                                    \
    X(q3_o3_ints, "Q3 INOVER=3, pad low: GPIO17 PROC0 INTS nibble")                             \
    X(q3_o3_pwm, "Q3 INOVER=3: PWM rising-edge count")                                           \
    X(q4_ie0_o1_status, "Q4 IE=0, INOVER=1: GPIO16 STATUS")                                      \
    X(q4_ie0_o1_gpio_in, "Q4 IE=0, INOVER=1: SIO GPIO_IN bit16")                                 \
    X(q4_ie0_o1_intr, "Q4 IE=0, INOVER=1: GPIO16 INTR nibble")                                   \
    X(q4_ie0_o3_status, "Q4 IE=0, INOVER=3: GPIO16 STATUS")                                      \
    X(q4_ie0_o3_gpio_in, "Q4 IE=0, INOVER=3: SIO GPIO_IN bit16")                                 \
    X(q4_ie0_o3_intr, "Q4 IE=0, INOVER=3: GPIO16 INTR nibble")                                   \
    X(q5_ie_off_intr, "Q5 high pad, IE 1->0: GPIO16 INTR nibble")                                \
    X(q5_ie_on_intr, "Q5 IE 0->1: GPIO16 INTR nibble")                                           \
    X(q5_inover_high_intr, "Q5 INOVER 2->3: GPIO16 INTR nibble")                                 \
    X(q5_inover_low_intr, "Q5 INOVER 3->2: GPIO16 INTR nibble")                                  \
    X(q6_o0_e0_irqtoproc, "Q6 IRQOVER=0, INTE=0: STATUS.IRQTOPROC")                              \
    X(q6_o0_e0_intr, "Q6 IRQOVER=0, INTE=0: GPIO16 INTR nibble")                                 \
    X(q6_o0_e0_p0_ints, "Q6 IRQOVER=0, INTE=0: PROC0 INTS nibble")                               \
    X(q6_o0_e0_p1_ints, "Q6 IRQOVER=0, INTE=0: PROC1 INTS nibble")                               \
    X(q6_o0_e0_pending, "Q6 IRQOVER=0, INTE=0: core0 NVIC pending")                              \
    X(q6_o0_e0_summary, "Q6 IRQOVER=0, INTE=0: summary bits (P0S,P1S,P0N)")                     \
    X(q6_o0_e1_irqtoproc, "Q6 IRQOVER=0, INTE=1: STATUS.IRQTOPROC")                              \
    X(q6_o0_e1_intr, "Q6 IRQOVER=0, INTE=1: GPIO16 INTR nibble")                                 \
    X(q6_o0_e1_p0_ints, "Q6 IRQOVER=0, INTE=1: PROC0 INTS nibble")                               \
    X(q6_o0_e1_p1_ints, "Q6 IRQOVER=0, INTE=1: PROC1 INTS nibble")                               \
    X(q6_o0_e1_pending, "Q6 IRQOVER=0, INTE=1: core0 NVIC pending")                              \
    X(q6_o0_e1_summary, "Q6 IRQOVER=0, INTE=1: summary bits (P0S,P1S,P0N)")                     \
    X(q6_o1_e0_irqtoproc, "Q6 IRQOVER=1, INTE=0: STATUS.IRQTOPROC")                              \
    X(q6_o1_e0_intr, "Q6 IRQOVER=1, INTE=0: GPIO16 INTR nibble")                                 \
    X(q6_o1_e0_p0_ints, "Q6 IRQOVER=1, INTE=0: PROC0 INTS nibble")                               \
    X(q6_o1_e0_p1_ints, "Q6 IRQOVER=1, INTE=0: PROC1 INTS nibble")                               \
    X(q6_o1_e0_pending, "Q6 IRQOVER=1, INTE=0: core0 NVIC pending")                              \
    X(q6_o1_e0_summary, "Q6 IRQOVER=1, INTE=0: summary bits (P0S,P1S,P0N)")                     \
    X(q6_o1_e1_irqtoproc, "Q6 IRQOVER=1, INTE=1: STATUS.IRQTOPROC")                              \
    X(q6_o1_e1_intr, "Q6 IRQOVER=1, INTE=1: GPIO16 INTR nibble")                                 \
    X(q6_o1_e1_p0_ints, "Q6 IRQOVER=1, INTE=1: PROC0 INTS nibble")                               \
    X(q6_o1_e1_p1_ints, "Q6 IRQOVER=1, INTE=1: PROC1 INTS nibble")                               \
    X(q6_o1_e1_pending, "Q6 IRQOVER=1, INTE=1: core0 NVIC pending")                              \
    X(q6_o1_e1_summary, "Q6 IRQOVER=1, INTE=1: summary bits (P0S,P1S,P0N)")                     \
    X(q6_o2_e0_irqtoproc, "Q6 IRQOVER=2, INTE=0: STATUS.IRQTOPROC")                              \
    X(q6_o2_e0_intr, "Q6 IRQOVER=2, INTE=0: GPIO16 INTR nibble")                                 \
    X(q6_o2_e0_p0_ints, "Q6 IRQOVER=2, INTE=0: PROC0 INTS nibble")                               \
    X(q6_o2_e0_p1_ints, "Q6 IRQOVER=2, INTE=0: PROC1 INTS nibble")                               \
    X(q6_o2_e0_pending, "Q6 IRQOVER=2, INTE=0: core0 NVIC pending")                              \
    X(q6_o2_e0_summary, "Q6 IRQOVER=2, INTE=0: summary bits (P0S,P1S,P0N)")                     \
    X(q6_o2_e1_irqtoproc, "Q6 IRQOVER=2, INTE=1: STATUS.IRQTOPROC")                              \
    X(q6_o2_e1_intr, "Q6 IRQOVER=2, INTE=1: GPIO16 INTR nibble")                                 \
    X(q6_o2_e1_p0_ints, "Q6 IRQOVER=2, INTE=1: PROC0 INTS nibble")                               \
    X(q6_o2_e1_p1_ints, "Q6 IRQOVER=2, INTE=1: PROC1 INTS nibble")                               \
    X(q6_o2_e1_pending, "Q6 IRQOVER=2, INTE=1: core0 NVIC pending")                              \
    X(q6_o2_e1_summary, "Q6 IRQOVER=2, INTE=1: summary bits (P0S,P1S,P0N)")                     \
    X(q6_o3_e0_irqtoproc, "Q6 IRQOVER=3, INTE=0: STATUS.IRQTOPROC")                              \
    X(q6_o3_e0_intr, "Q6 IRQOVER=3, INTE=0: GPIO16 INTR nibble")                                 \
    X(q6_o3_e0_p0_ints, "Q6 IRQOVER=3, INTE=0: PROC0 INTS nibble")                               \
    X(q6_o3_e0_p1_ints, "Q6 IRQOVER=3, INTE=0: PROC1 INTS nibble")                               \
    X(q6_o3_e0_pending, "Q6 IRQOVER=3, INTE=0: core0 NVIC pending")                              \
    X(q6_o3_e0_summary, "Q6 IRQOVER=3, INTE=0: summary bits (P0S,P1S,P0N)")                     \
    X(q6_o3_e1_irqtoproc, "Q6 IRQOVER=3, INTE=1: STATUS.IRQTOPROC")                              \
    X(q6_o3_e1_intr, "Q6 IRQOVER=3, INTE=1: GPIO16 INTR nibble")                                 \
    X(q6_o3_e1_p0_ints, "Q6 IRQOVER=3, INTE=1: PROC0 INTS nibble")                               \
    X(q6_o3_e1_p1_ints, "Q6 IRQOVER=3, INTE=1: PROC1 INTS nibble")                               \
    X(q6_o3_e1_pending, "Q6 IRQOVER=3, INTE=1: core0 NVIC pending")                              \
    X(q6_o3_e1_summary, "Q6 IRQOVER=3, INTE=1: summary bits (P0S,P1S,P0N)")                     \
    X(q6_core1_pending, "Q6 core1 NVIC pending: UNMEASURED")                                     \
    X(q7_before, "Q7 two pins, edges before alias: GPIO16/17 nibbles")                           \
    X(q7_plain, "Q7 plain INTR write names GPIO16 EDGE_HIGH")                                    \
    X(q7_set, "Q7 SET alias names GPIO16 EDGE_HIGH")                                             \
    X(q7_xor, "Q7 XOR alias names GPIO16 EDGE_HIGH")                                             \
    X(q7_clear, "Q7 CLEAR alias names GPIO16 EDGE_HIGH")                                         \
    X(q7_inte_plain, "Q7 PROC0 INTE plain write")                                                \
    X(q7_inte_set, "Q7 PROC0 INTE SET alias")                                                    \
    X(q7_inte_xor, "Q7 PROC0 INTE XOR alias")                                                    \
    X(q7_inte_clear, "Q7 PROC0 INTE CLEAR alias")                                                \
    X(q7_intf_plain, "Q7 PROC0 INTF plain write")                                                \
    X(q7_intf_set, "Q7 PROC0 INTF SET alias")                                                    \
    X(q7_intf_xor, "Q7 PROC0 INTF XOR alias")                                                    \
    X(q7_intf_clear, "Q7 PROC0 INTF CLEAR alias")                                                \
    X(q8_down_fresh_status, "Q8 fresh pull-down alone: GPIO16 STATUS")                            \
    X(q8_down_fresh_gpio_in, "Q8 fresh pull-down alone: SIO GPIO_IN bit16")                       \
    X(q8_down_fresh_intr, "Q8 fresh pull-down alone: GPIO16 INTR nibble")                         \
    X(q8_up_status, "Q8 pull-up alone: GPIO16 STATUS")                                           \
    X(q8_up_gpio_in, "Q8 pull-up alone: SIO GPIO_IN bit16")                                      \
    X(q8_up_intr, "Q8 pull-up alone: GPIO16 INTR nibble")                                        \
    X(q8_down_status, "Q8 pull-down alone after pull-up: GPIO16 STATUS")                         \
    X(q8_down_gpio_in, "Q8 pull-down after pull-up: SIO GPIO_IN bit16")                         \
    X(q8_down_intr, "Q8 pull-down after pull-up: GPIO16 INTR nibble")                           \
    X(q8_both_status, "Q8 both pulls: GPIO16 STATUS")                                            \
    X(q8_both_gpio_in, "Q8 both pulls: SIO GPIO_IN bit16")                                       \
    X(q8_both_intr, "Q8 both pulls: GPIO16 INTR nibble")                                         \
    X(q9_chip_id, "Q9 SYSINFO.CHIP_ID (revision is bits 31:28)")                                 \
    X(q9_up_status, "Q9 pull-up, IE=1: GPIO16 STATUS")                                           \
    X(q9_up_gpio_in, "Q9 pull-up, IE=1: SIO GPIO_IN bit16")                                      \
    X(q9_down_status, "Q9 pull-down, IE=1: GPIO16 STATUS")                                       \
    X(q9_down_gpio_in, "Q9 pull-down, IE=1: SIO GPIO_IN bit16")                                  \
    X(q9_ie0_status, "Q9 pull-down, IE=0: GPIO16 STATUS")                                        \
    X(q9_ie0_gpio_in, "Q9 pull-down, IE=0: SIO GPIO_IN bit16")                                   \
    X(q10_null_status, "Q10 NULL function: GPIO16 STATUS")                                       \
    X(q10_sio_oe0_status, "Q10 SIO OUT=1, OE=0: GPIO16 STATUS")                                  \
    X(q10_sio_oe1_status, "Q10 SIO OUT=1, OE=1, OD=1: GPIO16 STATUS")                            \
    X(q10_outover_status, "Q10 OUTOVER=1: GPIO16 STATUS")                                        \
    X(q10_oeover_status, "Q10 OEOVER=2, OD=0: GPIO16 STATUS")                                    \
    X(q10_od_status, "Q10 OEOVER=3, OD=1: GPIO16 STATUS")                                        \
    X(q10_iso_status, "Q10 ISO=1, OD=0: GPIO16 STATUS (RP2350 only)")                            \
    X(q11_iso_up_status, "Q11 ISO=1, pull-up: GPIO16 STATUS")                                    \
    X(q11_iso_up_gpio_in, "Q11 ISO=1, pull-up: SIO GPIO_IN bit16")                               \
    X(q11_iso_down_status, "Q11 ISO=1, pull-down: GPIO16 STATUS")                                \
    X(q11_iso_down_gpio_in, "Q11 ISO=1, pull-down: SIO GPIO_IN bit16")                           \
    X(q11_iso_ie0_status, "Q11 ISO=1, IE=0: GPIO16 STATUS")                                      \
    X(q11_iso_ie0_gpio_in, "Q11 ISO=1, IE=0: SIO GPIO_IN bit16")                                 \
    X(q11_uniso_ie0_status, "Q11 ISO=0, IE=0: GPIO16 STATUS")                                    \
    X(q11_uniso_ie0_gpio_in, "Q11 ISO=0, IE=0: SIO GPIO_IN bit16")                               \
    X(q11_uniso_ie1_status, "Q11 ISO=0, IE=1: GPIO16 STATUS")                                    \
    X(q11_uniso_ie1_gpio_in, "Q11 ISO=0, IE=1: SIO GPIO_IN bit16")                               \
    X(q12_d_inte_enabled, "Q12 dormant INTE with raw level high")                                \
    X(q12_d_intf_enabled, "Q12 dormant INTF with raw level high")                                \
    X(q12_d_ints_enabled, "Q12 dormant INTS with raw level high")                                \
    X(q12_d_inte_forced, "Q12 dormant INTE=0, INTF forced")                                      \
    X(q12_d_intf_forced, "Q12 dormant INTF forced")                                              \
    X(q12_d_ints_forced, "Q12 dormant INTS forced")                                              \
    X(q13_ctrl, "Q13 FUNCSEL=12: GPIO16 CTRL readback")                                          \
    X(q13_status, "Q13 FUNCSEL=12: GPIO16 STATUS")                                               \
    X(q14_ss_ctrl_initial, "Q14 RP2350 SS CTRL before INOVER changes")                           \
    X(q14_ss_status_initial, "Q14 RP2350 SS STATUS before INOVER changes")                       \
    X(q14_hi_in_initial, "Q14 RP2350 SIO GPIO_HI_IN before INOVER changes")                      \
    X(q14_ss_ctrl_o2, "Q14 RP2350 SS CTRL with INOVER=2")                                        \
    X(q14_ss_status_o2, "Q14 RP2350 SS STATUS with INOVER=2")                                    \
    X(q14_hi_in_o2, "Q14 RP2350 SIO GPIO_HI_IN with SS INOVER=2")                                \
    X(q14_ss_intr_o2, "Q14 RP2350 SS INTR nibble with INOVER=2")                                 \
    X(q14_ss_ctrl_o3, "Q14 RP2350 SS CTRL with INOVER=3")                                        \
    X(q14_ss_status_o3, "Q14 RP2350 SS STATUS with INOVER=3")                                    \
    X(q14_hi_in_o3, "Q14 RP2350 SIO GPIO_HI_IN with SS INOVER=3")                                \
    X(q14_ss_intr_o3, "Q14 RP2350 SS INTR nibble with INOVER=3")                                 \
    X(q14_ss_edge_intr, "Q14 SS INOVER 2->3: QSPI INTR nibble")                                  \
    X(q14_ss_edge_ints, "Q14 SS edge enabled: QSPI PROC0 INTS nibble")                           \
    X(q14_ss_edge_pending23, "Q14 SS edge enabled: core0 IRQ23 pending")                         \
    X(q14_ss_force_intf, "Q14 SS INTF forced: QSPI INTF nibble")                                 \
    X(q14_ss_force_ints, "Q14 SS INTF forced, INTE=0: QSPI INTS nibble")                         \
    X(q14_ss_force_pending23, "Q14 SS INTF forced, INTE=0: core0 IRQ23 pending")                 \
    X(q14_ss_force_enabled_ints, "Q14 SS INTF forced, INTE=1: QSPI INTS nibble")                 \
    X(q14_ss_force_enabled_pending23, "Q14 SS INTF forced, INTE=1: core0 IRQ23 pending")

struct gpio_results
{
    uint32_t cpuid;
#define X(name, text) uint32_t name;
    GPIO_RESULTS(X)
#undef X
    // Q1 is read before any peripheral write. Pad QSPI order is SCLK, SD0-3, SS;
    // CTRL/STATUS QSPI order is DP, DM, SCLK, SS, SD0-3 on RP2350 and
    // SCLK, SS, SD0-3 on RP2040. Unused entries remain GPIO_UNMEASURED.
    uint32_t initial_bank0_pad[GPIO_BANK0_MAX];
    uint32_t initial_bank0_ctrl[GPIO_BANK0_MAX];
    uint32_t initial_bank0_status[GPIO_BANK0_MAX];
    uint32_t initial_qspi_pad[GPIO_QSPI_PADS];
    uint32_t initial_qspi_ctrl[GPIO_QSPI_PINS];
    uint32_t initial_qspi_status[GPIO_QSPI_PINS];
    // Summary order: P0S0, P0N0, P0S1, P0N1, P1S0, P1N0, P1S1, P1N1,
    // dormant S0, N0, S1, N1. RP2350 only; the other chip leaves these unset.
    uint32_t initial_summary[GPIO_SUMMARY_COUNT];
    uint32_t event_summary[GPIO_SUMMARY_COUNT];
    uint32_t done;
};

void gpio_measure(volatile struct gpio_results *r);
