/**
 * gpio_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Bare-metal MMIO measurements for Q1-Q14 in plans/generalization/PLAN_gpio.txt.
// [DS] register names, offsets and override meanings come from the pico-sdk
// headers. [HW] values are produced only when this program is run on hardware.
// GPIO16 and GPIO17 always have OD=1 or OEOVER=disable, so only pulls reach
// their pads. ISO=1 is not a protection. The flash is not written.
//
// Unmeasured here: RP2040 hardware, core 1's NVIC pending bits, an actual
// dormant power-down/wake, and Q14 in a flash-resident SDK build. Q14 is run
// only from SRAM so instruction fetches cannot read flash while SS is changed.

#include "gpio_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define CPUID REG(0xe000ed00u)
#define NVIC_ISER 0xe000e100u
#define NVIC_ICER 0xe000e180u
#define NVIC_ISPR 0xe000e200u
#define NVIC_ICPR 0xe000e280u

#define XOR 0x1000u
#define SET 0x2000u
#define CLEAR 0x3000u

#define PAD_OD 0x80u
#define PAD_IE 0x40u
#define PAD_PUE 0x08u
#define PAD_PDE 0x04u
#define PAD_SCHMITT 0x02u
#define STATUS_IRQTOPROC (1u << 26)
#define NULL_FUNC 31u

static uint32_t is_rp2040, io, pads, qspi, qpads, pwm, pwm_global, pwm_slice;
static uint32_t resets, sio, oe_shift, out_shift, iso_bit, bank0_irq;

// Saved state is restored where a plain register write can restore it. Raw
// edge flags are cleared during the measurement and are restored by the final
// reset in measure.sh, not by trying to write WC bits back.
static uint32_t saved_intr[6], saved_p0_inte[6], saved_p0_intf[6];
static uint32_t saved_p1_inte[6], saved_p1_intf[6];
static uint32_t saved_d_inte[6], saved_d_intf[6];
static uint32_t saved_q_intr, saved_q_p0_inte, saved_q_p0_intf;
static uint32_t saved_q_p1_inte, saved_q_p1_intf, saved_q_d_inte, saved_q_d_intf;
static uint32_t saved_pwm_csr, saved_pwm_div, saved_pwm_ctr, saved_pwm_cc, saved_pwm_top;
static uint32_t saved_sio_out, saved_sio_oe, saved_bank0_iser, saved_qspi_iser;

static int code_in_sram(void);

static const uint32_t summary_offsets[GPIO_SUMMARY_COUNT] = {
    0x200, 0x208, 0x204, 0x20c, // PROC0 secure/non-secure, low/high
    0x210, 0x218, 0x214, 0x21c, // PROC1 secure/non-secure, low/high
    0x220, 0x228, 0x224, 0x22c  // dormant wake secure/non-secure, low/high
};

static void wait_nop(uint32_t loops)
{
    while (loops--)
    {
        __asm volatile("nop");
    }
}

// All waits are bounded. A peripheral which is not ready must not hang a run.
static void unreset(uint32_t mask)
{
    REG(resets + CLEAR) = mask;
    for (uint32_t i = 0; i < 100000 && (REG(resets + 8) & mask) != mask; ++i)
    {
        __asm volatile("nop");
    }
}

static uint32_t ctrl_addr(uint32_t pin)
{
    return io + 8 * pin + 4;
}

static uint32_t status_addr(uint32_t pin)
{
    return io + 8 * pin;
}

static uint32_t pad_addr(uint32_t pin)
{
    return pads + 4 + 4 * pin;
}

static uint32_t intr_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0xf0 : 0x230) + 4 * group;
}

static uint32_t p0_inte_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0x100 : 0x248) + 4 * group;
}

static uint32_t p0_intf_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0x110 : 0x260) + 4 * group;
}

static uint32_t p0_ints_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0x120 : 0x278) + 4 * group;
}

static uint32_t p1_inte_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0x130 : 0x290) + 4 * group;
}

static uint32_t p1_intf_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0x140 : 0x2a8) + 4 * group;
}

static uint32_t p1_ints_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0x150 : 0x2c0) + 4 * group;
}

static uint32_t d_inte_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0x160 : 0x2d8) + 4 * group;
}

static uint32_t d_intf_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0x170 : 0x2f0) + 4 * group;
}

static uint32_t d_ints_addr(uint32_t group)
{
    return io + (is_rp2040 ? 0x180 : 0x308) + 4 * group;
}

static uint32_t q_intr_off(void)
{
    return is_rp2040 ? 0x30 : 0x218;
}
static uint32_t q_p0_inte_off(void)
{
    return is_rp2040 ? 0x34 : 0x21c;
}
static uint32_t q_p0_intf_off(void)
{
    return is_rp2040 ? 0x38 : 0x220;
}
static uint32_t q_p0_ints_off(void)
{
    return is_rp2040 ? 0x3c : 0x224;
}
static uint32_t q_p1_inte_off(void)
{
    return is_rp2040 ? 0x40 : 0x228;
}
static uint32_t q_p1_intf_off(void)
{
    return is_rp2040 ? 0x44 : 0x22c;
}
static uint32_t q_d_inte_off(void)
{
    return is_rp2040 ? 0x4c : 0x234;
}
static uint32_t q_d_intf_off(void)
{
    return is_rp2040 ? 0x50 : 0x238;
}

#define PWM_CSR REG(pwm + pwm_slice * 0x14)
#define PWM_DIV REG(pwm + pwm_slice * 0x14 + 4)
#define PWM_CTR REG(pwm + pwm_slice * 0x14 + 8)
#define PWM_CC REG(pwm + pwm_slice * 0x14 + 12)
#define PWM_TOP REG(pwm + pwm_slice * 0x14 + 16)

static uint32_t make_pad(uint32_t ie, uint32_t up, uint32_t down, uint32_t iso, uint32_t od)
{
    uint32_t value = (od ? PAD_OD : 0) | (ie ? PAD_IE : 0) |
                     (up ? PAD_PUE : 0) | (down ? PAD_PDE : 0) | PAD_SCHMITT;
    if (iso && iso_bit)
    {
        value |= iso_bit;
    }
    return value;
}

// Pad is written first with OD=1, so even a previously enabled peripheral
// cannot drive the pin while its function and overrides are changed.
static void prepare_bank0(uint32_t pin, uint32_t func, uint32_t ie, uint32_t up,
                          uint32_t down, uint32_t iso, uint32_t inover, uint32_t irqo)
{
    REG(pad_addr(pin)) = make_pad(ie, up, down, iso, 1);
    REG(ctrl_addr(pin)) = func | (inover << 16) | (irqo << 28) | (2u << oe_shift);
}

static void set_pad(uint32_t pin, uint32_t ie, uint32_t up, uint32_t down,
                    uint32_t iso, uint32_t od)
{
    REG(pad_addr(pin)) = make_pad(ie, up, down, iso, od);
}

// Every case starts from a known level of the pad. Erratum E9 of RP2350 A2 holds
// a pin high against its pull-down while IE=1, so the pin is pulled with IE=0
// first. Nothing is driven: OD=1 and OEOVER=disable, ISO=0 makes the pull work.
static void settle(uint32_t pin, uint32_t high)
{
    prepare_bank0(pin, NULL_FUNC, 0, high, !high, 0, 0, 0);
    wait_nop(1000);
    set_pad(pin, 1, high, !high, 0, 1);
    wait_nop(1000);
}

static void set_irqover(uint32_t pin, uint32_t value)
{
    uint32_t address = ctrl_addr(pin);
    REG(address) = (REG(address) & ~(3u << 28)) | (value << 28);
}

static void set_inover(uint32_t pin, uint32_t value)
{
    uint32_t address = ctrl_addr(pin);
    REG(address) = (REG(address) & ~(3u << 16)) | (value << 16);
}

static void set_qspi_inover(uint32_t pin, uint32_t value)
{
    uint32_t address = qspi + 8 * pin + 4;
    REG(address) = (REG(address) & ~(3u << 16)) | (value << 16);
}

static uint32_t intr_nibble(uint32_t pin)
{
    return (REG(intr_addr(pin / 8)) >> (4 * (pin & 7))) & 0xf;
}

static uint32_t gpio_in(uint32_t pin)
{
    return (REG(sio + 4) >> pin) & 1;
}

static void clear_edges(uint32_t pin)
{
    // Plain INTR writes acknowledge WC edge bits; level bits are read-only.
    REG(intr_addr(pin / 8)) = 0xcu << (4 * (pin & 7));
}

static void set_sio_out_oe(uint32_t out, uint32_t oe)
{
    const uint32_t mask = 1u << 16;
    REG(sio + 0x10) = (REG(sio + 0x10) & ~mask) | (out ? mask : 0);
    const uint32_t oe_offset = is_rp2040 ? 0x20 : 0x30;
    REG(sio + oe_offset) = (REG(sio + oe_offset) & ~mask) | (oe ? mask : 0);
}

static void save_state(void)
{
    const uint32_t groups = is_rp2040 ? 4 : 6;
    for (uint32_t g = 0; g < groups; ++g)
    {
        saved_intr[g] = REG(intr_addr(g));
        saved_p0_inte[g] = REG(p0_inte_addr(g));
        saved_p0_intf[g] = REG(p0_intf_addr(g));
        saved_p1_inte[g] = REG(p1_inte_addr(g));
        saved_p1_intf[g] = REG(p1_intf_addr(g));
        saved_d_inte[g] = REG(d_inte_addr(g));
        saved_d_intf[g] = REG(d_intf_addr(g));
    }
    saved_q_intr = REG(qspi + q_intr_off());
    saved_q_p0_inte = REG(qspi + q_p0_inte_off());
    saved_q_p0_intf = REG(qspi + q_p0_intf_off());
    saved_q_p1_inte = REG(qspi + q_p1_inte_off());
    saved_q_p1_intf = REG(qspi + q_p1_intf_off());
    saved_q_d_inte = REG(qspi + q_d_inte_off());
    saved_q_d_intf = REG(qspi + q_d_intf_off());
    saved_pwm_csr = PWM_CSR;
    saved_pwm_div = PWM_DIV;
    saved_pwm_ctr = PWM_CTR;
    saved_pwm_cc = PWM_CC;
    saved_pwm_top = PWM_TOP;
    saved_sio_out = REG(sio + 0x10);
    saved_sio_oe = REG(sio + (is_rp2040 ? 0x20 : 0x30));
    saved_bank0_iser = REG(NVIC_ISER + 4 * (bank0_irq / 32));
    saved_qspi_iser = !is_rp2040 ? REG(NVIC_ISER + 4 * (23 / 32)) : 0;
}

static void disable_nvic(void)
{
    // No interrupt handler may run during a register measurement. Pending
    // bits can still be inspected through ISPR after clearing them here.
    REG(NVIC_ICER) = 0xffffffffu;
    REG(NVIC_ICPR) = 0xffffffffu;
}

static void clear_interrupts(void)
{
    const uint32_t groups = is_rp2040 ? 4 : 6;
    for (uint32_t g = 0; g < groups; ++g)
    {
        REG(intr_addr(g)) = 0xffffffffu;
        REG(p0_inte_addr(g)) = 0;
        REG(p0_intf_addr(g)) = 0;
        REG(p1_inte_addr(g)) = 0;
        REG(p1_intf_addr(g)) = 0;
        REG(d_inte_addr(g)) = 0;
        REG(d_intf_addr(g)) = 0;
    }
    REG(qspi + q_intr_off()) = 0xffffffffu;
    REG(qspi + q_p0_inte_off()) = 0;
    REG(qspi + q_p0_intf_off()) = 0;
    REG(qspi + q_p1_inte_off()) = 0;
    REG(qspi + q_p1_intf_off()) = 0;
    REG(qspi + q_d_inte_off()) = 0;
    REG(qspi + q_d_intf_off()) = 0;
}

static void restore_nvic(uint32_t irq, uint32_t saved)
{
    const uint32_t bit = 1u << (irq & 31);
    const uint32_t offset = 4 * (irq / 32);
    REG(NVIC_ICER + offset) = bit;
    REG(NVIC_ICPR + offset) = bit;
    if (saved & bit)
    {
        REG(NVIC_ISER + offset) = bit;
    }
}

static void restore_state(volatile struct gpio_results *r)
{
    const uint32_t groups = is_rp2040 ? 4 : 6;
    disable_nvic();
    for (uint32_t g = 0; g < groups; ++g)
    {
        REG(p0_inte_addr(g)) = saved_p0_inte[g];
        REG(p0_intf_addr(g)) = saved_p0_intf[g];
        REG(p1_inte_addr(g)) = saved_p1_inte[g];
        REG(p1_intf_addr(g)) = saved_p1_intf[g];
        REG(d_inte_addr(g)) = saved_d_inte[g];
        REG(d_intf_addr(g)) = saved_d_intf[g];
    }
    REG(qspi + q_p0_inte_off()) = saved_q_p0_inte;
    REG(qspi + q_p0_intf_off()) = saved_q_p0_intf;
    REG(qspi + q_p1_inte_off()) = saved_q_p1_inte;
    REG(qspi + q_p1_intf_off()) = saved_q_p1_intf;
    REG(qspi + q_d_inte_off()) = saved_q_d_inte;
    REG(qspi + q_d_intf_off()) = saved_q_d_intf;

    PWM_CSR = 0;
    PWM_DIV = saved_pwm_div;
    PWM_CTR = saved_pwm_ctr;
    PWM_CC = saved_pwm_cc;
    PWM_TOP = saved_pwm_top;
    PWM_CSR = saved_pwm_csr;
    REG(sio + 0x10) = saved_sio_out;
    REG(sio + (is_rp2040 ? 0x20 : 0x30)) = saved_sio_oe;

    // Do not restore an enabled output: OD is kept set. The final debugger
    // reset restores the exact original pad and CTRL values as well.
    for (uint32_t pin = 16; pin <= 17; ++pin)
    {
        REG(pad_addr(pin)) = r->initial_bank0_pad[pin] | PAD_OD;
        REG(ctrl_addr(pin)) = r->initial_bank0_ctrl[pin] | (2u << oe_shift);
    }
    if (!is_rp2040)
    {
        restore_nvic(23, saved_qspi_iser);
        if (code_in_sram())
        {
            // Q14 changes only INOVER and IRQOVER of SS; the pad is never written.
            REG(qspi + 0x1c) = r->initial_qspi_ctrl[3];
        }
    }
    restore_nvic(bank0_irq, saved_bank0_iser);
}

static void read_initial(volatile struct gpio_results *r)
{
    const uint32_t bank_pins = is_rp2040 ? 30 : GPIO_BANK0_MAX;
    const uint32_t qspi_pins = is_rp2040 ? 6 : GPIO_QSPI_PINS;
    r->q1_bank0_voltage = REG(pads);
    r->q1_qspi_voltage = REG(qpads);
    r->q1_swclk_pad = REG(pads + (is_rp2040 ? 0x7c : 0xc4));
    r->q1_swd_pad = REG(pads + (is_rp2040 ? 0x80 : 0xc8));
    for (uint32_t i = 0; i < bank_pins; ++i)
    {
        r->initial_bank0_pad[i] = REG(pad_addr(i));
        r->initial_bank0_ctrl[i] = REG(ctrl_addr(i));
        r->initial_bank0_status[i] = REG(status_addr(i));
    }
    // PADS_QSPI has six registers on both chips, in SCLK,SD0..SD3,SS order.
    for (uint32_t i = 0; i < GPIO_QSPI_PADS; ++i)
    {
        r->initial_qspi_pad[i] = REG(qpads + 4 + 4 * i);
    }
    for (uint32_t i = 0; i < qspi_pins; ++i)
    {
        r->initial_qspi_ctrl[i] = REG(qspi + 8 * i + 4);
        r->initial_qspi_status[i] = REG(qspi + 8 * i);
    }
    if (!is_rp2040)
    {
        for (uint32_t i = 0; i < GPIO_SUMMARY_COUNT; ++i)
        {
            r->initial_summary[i] = REG(io + summary_offsets[i]);
        }
    }
}

static void read_summary(volatile uint32_t *destination)
{
    for (uint32_t i = 0; i < GPIO_SUMMARY_COUNT; ++i)
    {
        destination[i] = REG(io + summary_offsets[i]);
    }
}

// Q2: IE=0 with a pull-up. INFROMPAD is the raw pad; GPIO_IN and the level
// bits of INTR are after IE. The nibble is edge-high, edge-low, level-high,
// level-low from bit 3 to bit 0 [DS].
static void q2_case(volatile struct gpio_results *r)
{
    prepare_bank0(16, NULL_FUNC, 0, 1, 0, 0, 0, 0);
    wait_nop(1000);
    r->q2_ie0_status = REG(status_addr(16));
    r->q2_ie0_gpio_in = gpio_in(16);
    r->q2_ie0_intr = intr_nibble(16);
}

// Q3: a known pad level is selected by a pull. PWM slice 0 uses GPIO17 as B
// on both chips. Each case makes one edge through INOVER;
// the counter delta shows whether the PWM B input sees that override [HW].
static uint32_t pwm_override(uint32_t over, uint32_t high, uint32_t mode)
{
    settle(17, high);
    prepare_bank0(17, 4, 1, high, !high, 0, 0, 0);
    wait_nop(1000);
    clear_edges(17);
    PWM_CSR = 0;
    PWM_CTR = 0;
    PWM_DIV = 0x10;
    PWM_TOP = 0xffff;
    PWM_CC = 0;
    REG(pwm_global + 4) = 1u << pwm_slice; // clear this slice's old wrap flag
    PWM_CSR = mode | 1; // rising (0x20) or falling (0x30) B edges
    wait_nop(1000);
    const uint32_t before = PWM_CTR;
    set_inover(17, over);
    wait_nop(1000);
    return (PWM_CTR - before) & 0xffff;
}

#define Q3_RECORD(O, HIGH, MODE)                       \
    do                                                 \
    {                                                  \
        const uint32_t count = pwm_override(O, HIGH, MODE); \
        PWM_CSR = 0;                                   \
        r->q3_o##O##_status = REG(status_addr(17));    \
        r->q3_o##O##_gpio_in = gpio_in(17);            \
        r->q3_o##O##_intr = intr_nibble(17);           \
        r->q3_o##O##_ints = (REG(p0_ints_addr(2)) >> 4) & 0xf; \
        r->q3_o##O##_pwm = count;                      \
    } while (0)

static void q3_cases(volatile struct gpio_results *r)
{
    // GPIO17 LEVEL_HIGH only: INTS shows whether the interrupt path sees INOVER.
    REG(p0_inte_addr(2)) = 0x20; // GPIO17 LEVEL_HIGH, bit 5 of group 2
    REG(p1_inte_addr(2)) = 0;
    REG(p0_intf_addr(2)) = 0;
    Q3_RECORD(1, 0, 0x20); // low pad, inverted input becomes high
    Q3_RECORD(2, 1, 0x30); // high pad, forced-low input falls
    Q3_RECORD(3, 0, 0x20); // low pad, forced-high input rises
}

// Q4: the override is after IE. Keep the pad high and disable the output.
static void q4_cases(volatile struct gpio_results *r)
{
    prepare_bank0(16, NULL_FUNC, 0, 1, 0, 0, 1, 0);
    wait_nop(1000);
    r->q4_ie0_o1_status = REG(status_addr(16));
    r->q4_ie0_o1_gpio_in = gpio_in(16);
    r->q4_ie0_o1_intr = intr_nibble(16);
    prepare_bank0(16, NULL_FUNC, 0, 1, 0, 0, 3, 0);
    wait_nop(1000);
    r->q4_ie0_o3_status = REG(status_addr(16));
    r->q4_ie0_o3_gpio_in = gpio_in(16);
    r->q4_ie0_o3_intr = intr_nibble(16);
}

// Q5: clear only edge bits before each transition. The level bits remain
// visible, so the two reads show both the new edge and the preceding one [HW].
static void q5_cases(volatile struct gpio_results *r)
{
    settle(16, 1);
    clear_edges(16);
    set_pad(16, 0, 1, 0, 0, 1); // IE=0, pulls unchanged
    wait_nop(1000);
    r->q5_ie_off_intr = intr_nibble(16);
    set_pad(16, 1, 1, 0, 0, 1);
    wait_nop(1000);
    r->q5_ie_on_intr = intr_nibble(16);

    settle(16, 0);
    set_inover(16, 2);
    wait_nop(1000);
    clear_edges(16);
    set_inover(16, 3);
    wait_nop(1000);
    r->q5_inover_high_intr = intr_nibble(16);
    set_inover(16, 2);
    wait_nop(1000);
    r->q5_inover_low_intr = intr_nibble(16);
}

// Q6: IRQOVER with a low and a high pad, and with LEVEL_HIGH of both cores
// disabled and enabled. One word per case, hexadecimal digits from the left:
// summary bits (P0S, P1S, P0N), NVIC pending of core 0, PROC1 INTS, PROC0 INTS,
// INTR, STATUS.IRQTOPROC. The NVIC of core 1 cannot be read by core 0;
// q6_core1_pending stays GPIO_UNMEASURED.
static uint32_t q6_case(uint32_t high, uint32_t over, uint32_t enable)
{
    REG(p0_inte_addr(2)) = 0;
    REG(p1_inte_addr(2)) = 0;
    REG(p0_intf_addr(2)) = 0;
    REG(p1_intf_addr(2)) = 0;
    settle(16, high);
    set_irqover(16, over);
    wait_nop(1000);
    clear_edges(16);
    REG(p0_inte_addr(2)) = enable ? 0x2 : 0;
    REG(p1_inte_addr(2)) = enable ? 0x2 : 0;
    const uint32_t bit = 1u << (bank0_irq & 31);
    const uint32_t offset = 4 * (bank0_irq / 32);
    REG(NVIC_ICPR + offset) = bit;
    wait_nop(1000);
    uint32_t result = (REG(status_addr(16)) & STATUS_IRQTOPROC) ? 1 : 0;
    result |= intr_nibble(16) << 4;
    result |= (REG(p0_ints_addr(2)) & 0xf) << 8;
    result |= (REG(p1_ints_addr(2)) & 0xf) << 12;
    result |= ((REG(NVIC_ISPR + offset) & bit) ? 1u : 0u) << 16;
    if (!is_rp2040)
    {
        // GPIO16 is bit 16 of the first summary register.
        result |= (((REG(io + 0x200) >> 16) & 1) | (((REG(io + 0x210) >> 16) & 1) << 1) |
                   (((REG(io + 0x208) >> 16) & 1) << 2)) << 20;
    }
    return result;
}

#define RECORD_Q6(P, O)                            \
    do                                             \
    {                                              \
        r->q6_p##P##_o##O##_e0 = q6_case(P, O, 0); \
        r->q6_p##P##_o##O##_e1 = q6_case(P, O, 1); \
    } while (0)

static void q6_cases(volatile struct gpio_results *r)
{
    RECORD_Q6(0, 0); RECORD_Q6(0, 1); RECORD_Q6(0, 2); RECORD_Q6(0, 3);
    RECORD_Q6(1, 0); RECORD_Q6(1, 1); RECORD_Q6(1, 2); RECORD_Q6(1, 3);

    // Does a change of IRQOVER latch an edge? The pad stays low.
    REG(p0_inte_addr(2)) = 0;
    REG(p1_inte_addr(2)) = 0;
    settle(16, 0);
    set_irqover(16, 2);
    wait_nop(1000);
    clear_edges(16);
    set_irqover(16, 3);
    wait_nop(1000);
    r->q6_edge_rise_intr = intr_nibble(16);
    clear_edges(16);
    set_irqover(16, 2);
    wait_nop(1000);
    r->q6_edge_fall_intr = intr_nibble(16);

    // INTF while IRQOVER forces the interrupt low.
    REG(p0_intf_addr(2)) = 0x2;
    wait_nop(1000);
    r->q6_o2_intf_ints = REG(p0_ints_addr(2)) & 0xf;
    REG(p0_intf_addr(2)) = 0;
}

// Q7: produce edges through IE, not INOVER (Q5 shows that INOVER changes
// the level but does not latch a raw edge). Both pins start with IE=1 and a
// high pad, then IE=0 and IE=1 again produce low and high edges. Each alias
// is tested from the same freshly generated state [HW].
static uint32_t make_two_edges(void)
{
    settle(16, 1);
    settle(17, 1);
    REG(intr_addr(2)) = 0xcc; // both pins' edge-high and edge-low bits
    set_pad(16, 0, 1, 0, 0, 1);
    set_pad(17, 0, 1, 0, 0, 1);
    wait_nop(1000);
    set_pad(16, 1, 1, 0, 0, 1);
    set_pad(17, 1, 1, 0, 0, 1);
    wait_nop(1000);
    return REG(intr_addr(2)) & 0xff;
}

static uint32_t intr_alias(uint32_t alias)
{
    (void)make_two_edges();
    REG(intr_addr(2) + alias) = 0x8; // GPIO16 EDGE_HIGH
    return REG(intr_addr(2)) & 0xff;
}

static uint32_t rw_alias(uint32_t address, uint32_t alias)
{
    REG(address) = 5;
    REG(address + alias) = 0xa;
    return REG(address);
}

static void q7_cases(volatile struct gpio_results *r)
{
    r->q7_before = make_two_edges();
    r->q7_plain = intr_alias(0);
    r->q7_set = intr_alias(SET);
    r->q7_xor = intr_alias(XOR);
    r->q7_clear = intr_alias(CLEAR);
    r->q7_inte_plain = rw_alias(p0_inte_addr(2), 0);
    r->q7_inte_set = rw_alias(p0_inte_addr(2), SET);
    r->q7_inte_xor = rw_alias(p0_inte_addr(2), XOR);
    r->q7_inte_clear = rw_alias(p0_inte_addr(2), CLEAR);
    r->q7_intf_plain = rw_alias(p0_intf_addr(2), 0);
    r->q7_intf_set = rw_alias(p0_intf_addr(2), SET);
    r->q7_intf_xor = rw_alias(p0_intf_addr(2), XOR);
    r->q7_intf_clear = rw_alias(p0_intf_addr(2), CLEAR);
    REG(p0_inte_addr(2)) = 0;
    REG(p0_intf_addr(2)) = 0;
}

// Q8: both pulls from a low and from a high pad. The edges are acknowledged
// before the pulls change, so INTR shows only what the change caused [HW].
#define RECORD_PIN(NAME)                          \
    do                                            \
    {                                             \
        r->NAME##_status = REG(status_addr(16));  \
        r->NAME##_gpio_in = gpio_in(16);          \
        r->NAME##_intr = intr_nibble(16);         \
    } while (0)

static void q8_case(volatile struct gpio_results *r)
{
    settle(16, 0);
    clear_edges(16);
    RECORD_PIN(q8_down);
    set_pad(16, 1, 1, 1, 0, 1);
    wait_nop(1000);
    RECORD_PIN(q8_both_low);

    settle(16, 1);
    clear_edges(16);
    RECORD_PIN(q8_up);
    set_pad(16, 1, 1, 1, 0, 1);
    wait_nop(1000);
    RECORD_PIN(q8_both_high);
}

// Q9: erratum E9. A pull-down after a pull-up, first with IE=1. A read with IE=0
// is always 0, so IE is set again to see the level of the pad [HW].
static void q9_case(volatile struct gpio_results *r)
{
    r->q9_chip_id = REG(0x40000000u);
    settle(16, 1);
    r->q9_up_status = REG(status_addr(16));
    r->q9_up_gpio_in = gpio_in(16);
    set_pad(16, 1, 0, 1, 0, 1);
    wait_nop(1000);
    r->q9_down_status = REG(status_addr(16));
    r->q9_down_gpio_in = gpio_in(16);
    set_pad(16, 0, 0, 1, 0, 1);
    wait_nop(1000);
    set_pad(16, 1, 0, 1, 0, 1);
    wait_nop(1000);
    r->q9_ie_toggled_status = REG(status_addr(16));
    r->q9_ie_toggled_gpio_in = gpio_in(16);
}

// Q10 reads OUTTOPAD/OETOPAD, not the pin. OD=1 or OEOVER=disable holds in every
// case. ISO does not protect: it keeps an output enable that is already on. The
// pull-down stays on, so INFROMPAD=1 in any of the results means a driven pin.
static void q10_case(volatile struct gpio_results *r)
{
    settle(16, 0);
    r->q10_null_status = REG(status_addr(16));

    set_sio_out_oe(1, 0);
    REG(ctrl_addr(16)) = 5; // SIO function, OD=1 from settle
    wait_nop(1000);
    r->q10_sio_oe0_status = REG(status_addr(16));
    set_sio_out_oe(1, 1); // OD=1 still prevents driving
    wait_nop(1000);
    r->q10_sio_oe1_status = REG(status_addr(16));

    set_sio_out_oe(1, 0);
    REG(ctrl_addr(16)) = 5 | (1u << out_shift); // inverted output, OE=0
    wait_nop(1000);
    r->q10_outover_status = REG(status_addr(16));

    set_sio_out_oe(1, 1);
    REG(ctrl_addr(16)) = 5 | (2u << oe_shift); // disable before releasing OD
    set_pad(16, 1, 0, 1, 0, 0); // OD=0, OEOVER=disable protects
    wait_nop(1000);
    r->q10_oeover_status = REG(status_addr(16));

    set_pad(16, 1, 0, 1, 0, 1); // OD=1 protects OEOVER=enable
    REG(ctrl_addr(16)) = 5 | (3u << out_shift) | (3u << oe_shift);
    wait_nop(1000);
    r->q10_od_status = REG(status_addr(16));
    REG(ctrl_addr(16)) = 5 | (2u << oe_shift);

    if (!is_rp2040)
    {
        // The latch takes OE=0, and OD stays 1 all the time.
        set_pad(16, 1, 0, 1, 1, 1);
        wait_nop(1000);
        REG(ctrl_addr(16)) = 5 | (3u << out_shift) | (3u << oe_shift);
        wait_nop(1000);
        r->q10_iso_status = REG(status_addr(16));
        REG(ctrl_addr(16)) = 5 | (2u << oe_shift);
        set_pad(16, 1, 0, 1, 0, 1);
    }
    set_sio_out_oe(0, 0);
}

// Q11: one property changes while ISO=1, then only ISO is cleared. The pull is
// changed from down to up, E9 would hide the other direction. The output latch is
// not measured: it would require driving the pin [DS].
static void q11_case(volatile struct gpio_results *r)
{
    if (is_rp2040)
    {
        return; // no ISO register on RP2040; fields remain GPIO_UNMEASURED
    }
    settle(16, 0);
    set_pad(16, 1, 0, 1, 1, 1);
    wait_nop(1000);
    set_pad(16, 1, 1, 0, 1, 1);
    wait_nop(1000);
    r->q11_iso_pull_status = REG(status_addr(16));
    set_pad(16, 1, 1, 0, 0, 1);
    wait_nop(1000);
    r->q11_uniso_pull_status = REG(status_addr(16));

    settle(16, 1);
    set_pad(16, 1, 1, 0, 1, 1);
    wait_nop(1000);
    set_pad(16, 0, 1, 0, 1, 1);
    wait_nop(1000);
    r->q11_iso_ie_off_status = REG(status_addr(16));
    r->q11_iso_ie_off_gpio_in = gpio_in(16);
    set_pad(16, 0, 1, 0, 0, 1);
    wait_nop(1000);
    r->q11_uniso_ie_off_status = REG(status_addr(16));

    set_pad(16, 0, 1, 0, 1, 1);
    wait_nop(1000);
    set_pad(16, 1, 1, 0, 1, 1);
    wait_nop(1000);
    r->q11_iso_ie_on_status = REG(status_addr(16));
    r->q11_iso_ie_on_gpio_in = gpio_in(16);
    set_pad(16, 1, 1, 0, 0, 1);
    wait_nop(1000);
    r->q11_uniso_ie_on_status = REG(status_addr(16));
}

// Q12 tests dormant-wake register masking/forcing and all RP2350 summary
// registers. It does not enter dormant mode or power down a core [DS/HW].
static void q12_case(volatile struct gpio_results *r)
{
    clear_interrupts(); // the event summary below describes only GPIO16
    settle(16, 1);
    const uint32_t level_high = 0x2; // GPIO16 in each group-2 register
    REG(d_inte_addr(2)) = level_high;
    REG(d_intf_addr(2)) = 0;
    wait_nop(1000);
    r->q12_d_inte_enabled = REG(d_inte_addr(2)) & 0xf;
    r->q12_d_intf_enabled = REG(d_intf_addr(2)) & 0xf;
    r->q12_d_ints_enabled = REG(d_ints_addr(2)) & 0xf;
    REG(d_inte_addr(2)) = 0;
    REG(d_intf_addr(2)) = level_high;
    wait_nop(1000);
    r->q12_d_inte_forced = REG(d_inte_addr(2)) & 0xf;
    r->q12_d_intf_forced = REG(d_intf_addr(2)) & 0xf;
    r->q12_d_ints_forced = REG(d_ints_addr(2)) & 0xf;

    REG(p0_inte_addr(2)) = level_high;
    REG(p1_inte_addr(2)) = 0;
    REG(d_inte_addr(2)) = level_high;
    REG(d_intf_addr(2)) = 0;
    wait_nop(1000);
    if (!is_rp2040)
    {
        read_summary(r->event_summary);
        REG(p0_inte_addr(2)) = 0;
        REG(d_inte_addr(2)) = 0;
        REG(p0_intf_addr(2)) = level_high;
        wait_nop(1000);
        r->q12_forced_summary = REG(io + summary_offsets[0]);
    }
}

static void q13_case(volatile struct gpio_results *r)
{
    // OD=1, and OEOVER=0, so OETOPAD shows the output enable of the function.
    settle(16, 0);
    REG(ctrl_addr(16)) = 12;
    wait_nop(1000);
    r->q13_ctrl = REG(ctrl_addr(16));
    r->q13_status = REG(status_addr(16));
}

static int code_in_sram(void)
{
    uint32_t address = (uint32_t)&gpio_measure & ~1u;
    return address >= 0x20000000u && address < 0x20800000u;
}

// Q14 is RP2350-only. SS is IO_QSPI pin 3. Change only overrides of its input in
// CTRL (INOVER, IRQOVER) and restore the original CTRL at the end; never write the SS pad. No
// flash access is made while INOVER is changed; this function is only called
// when the measurement code itself is in SRAM [HW].
static void q14_case(volatile struct gpio_results *r)
{
    const uint32_t initial_ctrl = r->initial_qspi_ctrl[3];
    const uint32_t ss_ctrl = qspi + 0x1c;
    r->q14_ss_ctrl_initial = REG(ss_ctrl);
    r->q14_ss_status_initial = REG(qspi + 0x18);
    r->q14_hi_in_initial = REG(sio + 8);

    // INOVER is an input-only override. Do not write the SS pad or change
    // its output function: the flash must remain connected throughout Q14.
    REG(ss_ctrl) = (initial_ctrl & ~(3u << 16)) | (2u << 16);
    wait_nop(1000);
    r->q14_ss_ctrl_o2 = REG(ss_ctrl);
    r->q14_ss_status_o2 = REG(qspi + 0x18);
    r->q14_hi_in_o2 = REG(sio + 8);
    r->q14_ss_intr_o2 = (REG(qspi + q_intr_off()) >> 12) & 0xf;

    set_qspi_inover(3, 3);
    wait_nop(1000);
    r->q14_ss_ctrl_o3 = REG(ss_ctrl);
    r->q14_ss_status_o3 = REG(qspi + 0x18);
    r->q14_hi_in_o3 = REG(sio + 8);
    r->q14_ss_intr_o3 = (REG(qspi + q_intr_off()) >> 12) & 0xf;

    // A rising SS edge with only EDGE_HIGH enabled for PROC0.
    REG(qspi + q_p0_inte_off()) = 0x8000;
    REG(qspi + q_p0_intf_off()) = 0;
    REG(qspi + q_p1_inte_off()) = 0;
    REG(qspi + q_p1_intf_off()) = 0;
    set_qspi_inover(3, 2);
    wait_nop(1000);
    REG(qspi + q_intr_off()) = 0xc000;
    REG(NVIC_ICPR) = 1u << 23;
    set_qspi_inover(3, 3);
    wait_nop(1000);
    r->q14_ss_edge_intr = (REG(qspi + q_intr_off()) >> 12) & 0xf;
    r->q14_ss_edge_ints = (REG(qspi + q_p0_ints_off()) >> 12) & 0xf;
    r->q14_ss_edge_pending23 = (REG(NVIC_ISPR) >> 23) & 1;

    // Force LEVEL_HIGH with INTE=0, then enable it. IRQ23 pending is read on
    // core 0; core 1 remains unmeasured as in Q6.
    REG(qspi + q_p0_inte_off()) = 0;
    REG(qspi + q_p0_intf_off()) = 0x2000;
    REG(NVIC_ICPR) = 1u << 23;
    wait_nop(1000);
    r->q14_ss_force_intf = (REG(qspi + q_p0_intf_off()) >> 12) & 0xf;
    r->q14_ss_force_ints = (REG(qspi + q_p0_ints_off()) >> 12) & 0xf;
    r->q14_ss_force_pending23 = (REG(NVIC_ISPR) >> 23) & 1;
    REG(qspi + q_p0_inte_off()) = 0x2000;
    REG(NVIC_ICPR) = 1u << 23;
    wait_nop(1000);
    r->q14_ss_force_enabled_ints = (REG(qspi + q_p0_ints_off()) >> 12) & 0xf;
    r->q14_ss_force_enabled_pending23 = (REG(NVIC_ISPR) >> 23) & 1;

    // An edge made by IRQOVER, which has no path to the pin. IRQ23 with INTE.
    REG(qspi + q_p0_intf_off()) = 0;
    REG(qspi + q_p0_inte_off()) = 0x8000;
    REG(ss_ctrl) = (initial_ctrl & ~(3u << 28)) | (2u << 28);
    wait_nop(1000);
    REG(qspi + q_intr_off()) = 0xc000;
    REG(NVIC_ICPR) = 1u << 23;
    REG(ss_ctrl) = (initial_ctrl & ~(3u << 28)) | (3u << 28);
    wait_nop(1000);
    r->q14_ss_irqover_intr = (REG(qspi + q_intr_off()) >> 12) & 0xf;
    r->q14_ss_irqover_ints = (REG(qspi + q_p0_ints_off()) >> 12) & 0xf;
    r->q14_ss_irqover_pending23 = (REG(NVIC_ISPR) >> 23) & 1;
    REG(qspi + q_p0_inte_off()) = 0;

    // Restore only the overrides; the pad was never changed.
    REG(ss_ctrl) = initial_ctrl;
}

void gpio_measure(volatile struct gpio_results *r)
{
    volatile uint32_t *words = (volatile uint32_t *)r;
    for (uint32_t i = 0; i < sizeof(*r) / sizeof(uint32_t); ++i)
    {
        words[i] = GPIO_UNMEASURED;
    }
    r->done = 0;
    const uint32_t cpuid = CPUID;
    r->cpuid = cpuid;
    is_rp2040 = ((cpuid >> 4) & 0xfff) == 0xc60;
    io = is_rp2040 ? 0x40014000u : 0x40028000u;
    pads = is_rp2040 ? 0x4001c000u : 0x40038000u;
    qspi = is_rp2040 ? 0x40018000u : 0x40030000u;
    qpads = is_rp2040 ? 0x40020000u : 0x40040000u;
    pwm = is_rp2040 ? 0x40050000u : 0x400a8000u;
    pwm_slice = 0; // GPIO17 is PWM0_B on both chips
    pwm_global = pwm + (is_rp2040 ? 0xa0 : 0xf0);
    resets = is_rp2040 ? 0x4000c000u : 0x40020000u;
    sio = 0xd0000000u;
    oe_shift = is_rp2040 ? 12 : 14;
    out_shift = is_rp2040 ? 8 : 12;
    iso_bit = is_rp2040 ? 0 : 0x100;
    bank0_irq = is_rp2040 ? 13 : 21;

    // Q1: no peripheral write has happened before these reads.
    read_initial(r);
    save_state();

    // The blocks may still be in reset after the rescue reset. Unreset only
    // after Q1 and the saved state have been captured. The waits are bounded.
    // Release the blocks used by the measurements. PADS_QSPI is deliberately
    // not released: Q14 changes only IO_QSPI CTRL and leaves the flash pad alone.
    if (is_rp2040)
    {
        unreset((1u << 5) | (1u << 8)); // IO_BANK0, PADS_BANK0
        unreset(1u << 14); // PWM
    }
    else
    {
        unreset((1u << 6) | (1u << 9)); // IO_BANK0, PADS_BANK0
        unreset(1u << 7); // IO_QSPI, for Q14 only; not PADS_QSPI
        unreset(1u << 16); // PWM
    }
    disable_nvic();
    clear_interrupts();

    q2_case(r);
    q3_cases(r);
    q4_cases(r);
    q5_cases(r);
    q6_cases(r);
    q7_cases(r);
    q8_case(r);
    q9_case(r);
    q10_case(r);
    q11_case(r);
    q12_case(r);
    q13_case(r);
    if (!is_rp2040 && code_in_sram())
    {
        q14_case(r);
    }

    restore_state(r);
    r->done = GPIO_QUESTIONS_DONE;
}
