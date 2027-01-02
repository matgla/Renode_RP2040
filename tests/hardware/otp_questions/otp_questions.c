/**
 * otp_questions.c
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Reads the OTP of RP2350. Programming it can not be undone, so this program never writes SBPI_*, USR, CRT_KEY_*,
// DEBUGEN, ARCHSEL, BOOTDIS or the data, and calls otp_access of the bootrom only to read. The only writes to the OTP
// block are in lock() and clear_intr(): SW_LOCK0, 58-60, 62 and 63, until the next reset of the chip, and INTR.

#include "otp_questions.h"

#define REG(address) (*(volatile uint32_t *)(address))

#define OTP 0x40120000u
#define DATA 0x40130000u
#define RAW 0x40134000u
#define GUARDED 0x40138000u
#define RAW_GUARDED 0x4013c000u
#define INTR 0x164u

#define XOR 0x1000u
#define CLEAR 0x3000u

#define CFSR REG(0xe000ed28)
#define CPACR REG(0xe000ed88)

#define NUM_GPIOS 0x18u

#define OTP_CMD_ECC 0x20000u

static volatile struct otp_results *results;
static volatile uint32_t fault;

// A fault of a probe continues after its instruction, any other one is counted and ends the program
__attribute__((used)) static void fault_handler(uint32_t *frame)
{
    extern const uint16_t probe_load[], probe_half[], probe_byte[];
    uint32_t cfsr = CFSR;
    CFSR = cfsr;
    fault = cfsr | 1u << 31;
    if (frame[6] == (uint32_t)probe_load || frame[6] == (uint32_t)probe_half || frame[6] == (uint32_t)probe_byte)
    {
        frame[6] += 2;
        return;
    }
    ++results->unexpected_faults;
    for (;;)
    {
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

#define PROBE(name, instruction)                                          \
    __attribute__((noinline)) static uint32_t name(uint32_t address)      \
    {                                                                     \
        register uint32_t r0 __asm("r0") = address;                       \
        fault = 0;                                                        \
        __asm volatile("dsb\n"                                            \
                       ".global probe_" #name "\n"                        \
                       ".balign 4\n"                                      \
                       "probe_" #name ": " instruction " r0, [r0]\n"      \
                       "dsb\n" : "+r"(r0) :: "memory");                   \
        return r0;                                                        \
    }

PROBE(load, "ldr")
PROBE(half, "ldrh")
PROBE(byte, "ldrb")

static uint32_t bytes(uint32_t address)
{
    return byte(address) | byte(address + 1) << 8 | byte(address + 2) << 16 | byte(address + 3) << 24;
}

// After a fault the register keeps the address, this is shown as 0xfa000000
#define READ(field, address)                          \
    do                                                \
    {                                                 \
        uint32_t value_ = load(address);              \
        r->field = fault ? 0xfa000000u : value_;      \
        r->field##_fault = fault;                     \
    } while (0)

static uint32_t lock(uint32_t page, uint32_t alias, uint32_t value)
{
    REG(OTP + alias + 4 * page) = value;
    __asm volatile("dsb");
    return REG(OTP + 4 * page);
}

static uint32_t clear_intr(void)
{
    REG(OTP + INTR) = 0x1e;
    __asm volatile("dsb");
    return REG(OTP + INTR);
}

typedef void *(*lookup_t)(uint32_t code, uint32_t mask);
typedef int (*get_sys_info_t)(uint32_t *buffer, uint32_t words, uint32_t flags);
typedef int (*otp_access_t)(uint8_t *buffer, uint32_t length, uint32_t row_and_flags);

static void *rom_function(char a, char b)
{
    uint32_t pointer = 0x16;
    __asm volatile("" : "+r"(pointer)); // The compiler warns about addresses near zero
    lookup_t lookup = (lookup_t)(uint32_t)*(volatile uint16_t *)pointer;
    return lookup((uint32_t)a | (uint32_t)b << 8, 4); // RT_FLAG_FUNC_ARM_SEC
}

static uint32_t rcp_canary_status(void)
{
    register uint32_t r0 __asm("r0");
    __asm volatile(".inst.w 0xee300710" : "=r"(r0)); // mrc p7, #1, r0, c0, c0, #0
    return r0;
}

static void rcp_salt(void)
{
    register uint32_t r0 __asm("r0") = 0x12345678;
    register uint32_t r1 __asm("r1") = 0x9abcdef0;
    __asm volatile(".inst.w 0xec410780" :: "r"(r0), "r"(r1)); // mcrr p7, #8, r0, r1, c0
}

// The bootrom functions are called before the pages are locked
static void measure_bootrom(volatile struct otp_results *r)
{
    static uint32_t buffer[24];
    CPACR |= 3u << 14;
    __asm volatile("dsb\nisb");
    r->rcp_status = rcp_canary_status();
    if (r->rcp_status != 0xa500a500u)
    {
        rcp_salt();
    }

    get_sys_info_t get_sys_info = (get_sys_info_t)rom_function('G', 'S');
    r->sys_info_ret = get_sys_info(buffer, 9, 1);
    r->sys_info_flags = buffer[0];
    r->sys_info_package = buffer[1];
    r->sys_info_device = buffer[2] == 0 ? 2 : buffer[2] == REG(DATA);
    r->sys_info_wafer = buffer[3] == 0 ? 2 : buffer[3] == REG(DATA + 4);

    otp_access_t otp_access = (otp_access_t)rom_function('O', 'A');
    r->access_ecc_ret = otp_access((uint8_t *)buffer, 48, OTP_CMD_ECC);
    uint32_t same = 1;
    for (uint32_t i = 0; i < 12; ++i)
    {
        same &= buffer[i] == REG(DATA + 4 * i);
    }
    r->access_ecc_same = same;
    r->access_raw_ret = otp_access((uint8_t *)buffer, 96, 0);
    same = 1;
    for (uint32_t i = 0; i < 24; ++i)
    {
        same &= buffer[i] == REG(RAW + 4 * i);
    }
    r->access_raw_same = same;
}

static void measure_bootrom_locked(volatile struct otp_results *r)
{
    static uint32_t buffer[2];
    otp_access_t otp_access = (otp_access_t)rom_function('O', 'A');
    r->access_locked_ret = otp_access((uint8_t *)buffer, 4, OTP_CMD_ECC | 59 * 64);
}

void otp_measure(volatile struct otp_results *r)
{
    results = r;
    for (uint32_t i = 0; i < sizeof(*r) / 4; ++i)
    {
        ((volatile uint32_t *)r)[i] = 0;
    }
    for (uint32_t i = 1; i < 80; ++i)
    {
        vectors[i] = (uint32_t)fault_entry | 1;
    }
    REG(0xe000ed08) = (uint32_t)vectors;
    __asm volatile("dsb");
    r->cpuid = REG(0xe000ed00);

    // Q7, before anything else is touched
    r->usr = REG(OTP + 0x128);
    r->dbg = REG(OTP + 0x12c);
    r->bist = REG(OTP + 0x134);
    r->sbpi_status = REG(OTP + 0x124);
    r->critical = REG(OTP + 0x148);
    r->key_valid = REG(OTP + 0x14c);
    r->debugen = REG(OTP + 0x150);
    r->debugen_lock = REG(OTP + 0x154);
    r->archsel = REG(OTP + 0x158);
    r->archsel_status = REG(OTP + 0x15c);
    r->bootdis = REG(OTP + 0x160);
    r->intr = REG(OTP + 0x164);
    r->inte = REG(OTP + 0x168);
    r->intf = REG(OTP + 0x16c);
    r->ints = REG(OTP + 0x170);

    // Q1
    for (uint32_t i = 0; i < 64; ++i)
    {
        r->sw_lock[i] = REG(OTP + 4 * i);
        r->ecc[i] = load(DATA + 4 * i);
    }
    for (uint32_t i = 0; i < 128; ++i)
    {
        r->raw[i] = load(RAW + 4 * i);
        r->locks[i] = load(RAW + 4 * (0xf80 + i));
    }
    r->other_first = 0xffffffff;
    for (uint32_t row = 0x80; row < 0xf40; ++row)
    {
        if (load(RAW + 4 * row) != 0)
        {
            if (r->other_rows++ == 0)
            {
                r->other_first = row;
            }
        }
    }

    // Q2
    READ(blank_ecc, DATA + 2 * 0xf00);
    READ(blank_raw, RAW + 4 * 0xf00);
    READ(blank_guarded, GUARDED + 2 * 0xf00);
    READ(blank_raw_guarded, RAW_GUARDED + 4 * 0xf00);
    r->narrow_ecc = half(DATA + 2 * NUM_GPIOS) | half(DATA + 2 * NUM_GPIOS + 2) << 16;
    r->narrow_ecc_bytes = bytes(DATA + 2 * NUM_GPIOS);
    r->narrow_raw = half(RAW + 4 * NUM_GPIOS) | half(RAW + 4 * NUM_GPIOS + 2) << 16;
    r->narrow_raw_bytes = bytes(RAW + 4 * NUM_GPIOS);
    READ(single_ecc, DATA + 2 * 0xf82);
    READ(single_guarded, GUARDED + 2 * 0xf82);

    // Q4: the lock rows are not ECC data, so the ones of the factory are words with one or two wrong bits
    READ(double_f80, DATA + 2 * 0xf80);
    READ(double_f80_guarded, GUARDED + 2 * 0xf80);
    READ(double_fff, DATA + 2 * 0xffe);
    READ(double_fff_guarded, GUARDED + 2 * 0xffe);

    // Q5
    READ(hole_4000, 0x40124000);
    READ(hole_4128, 0x40124128);
    READ(hole_8128, 0x40128128);
    READ(hole_fffc, 0x4012fffc);
    READ(register_130, OTP + 0x130);
    READ(register_174, OTP + 0x174);
    READ(ecc_end, DATA + 0x2000);
    READ(ecc_end_gpios, DATA + 0x2000 + 2 * NUM_GPIOS);
    READ(guarded_end_gpios, GUARDED + 0x2000 + 2 * NUM_GPIOS);

    measure_bootrom(r);

    // Q6
    clear_intr();
    r->intr_before = REG(OTP + INTR);
    r->lock_ro = lock(60, 0, 1);
    READ(ro_ecc, DATA + 2 * 60 * 64);
    r->lock_back = lock(60, 0, 0);
    r->lock_2 = lock(59, 0, 2);
    READ(lock_2_raw, RAW + 4 * 59 * 64);
    lock(58, 0, 1);
    r->lock_xor = lock(58, XOR, 5);
    r->lock_clear = lock(58, CLEAR, 0xf);
    lock(59, 0, 3);
    measure_bootrom_locked(r);
    clear_intr();

    r->locked = lock(0, 0, 3);
    READ(locked_ecc, DATA + 2 * NUM_GPIOS);
    r->locked_ecc_intr = REG(OTP + INTR);
    r->locked_intr_clear = clear_intr();
    READ(locked_raw, RAW + 4 * NUM_GPIOS);
    READ(locked_guarded, GUARDED + 2 * NUM_GPIOS);
    READ(locked_raw_guarded, RAW_GUARDED + 4 * NUM_GPIOS);

    lock(62, 0, 3);
    lock(63, 0, 3);
    READ(lock63_raw, RAW + 4 * 0xf82);

    r->done = OTP_QUESTIONS_DONE;
}
