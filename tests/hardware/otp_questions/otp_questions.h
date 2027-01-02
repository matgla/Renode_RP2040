/**
 * otp_questions.h
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

#pragma once

#include <stdint.h>

#define OTP_QUESTIONS_DONE 0x600dd00du

// The order is the one of the words in struct otp_results. Single values first, then the dumps.
// Every FAULT word is CFSR with bit 31 set when the access ended with a fault, 0 otherwise.
#define OTP_RESULTS(X)                                                                      \
    X(other_rows, "Q1 rows 0x080-0xf3f that are not 0")                                     \
    X(other_first, "Q1 the first of them, 0xffffffff: none")                                \
    X(blank_ecc, "Q2 blank row 0xf00, OTP_DATA")                                            \
    X(blank_ecc_fault, "Q2 blank row 0xf00, OTP_DATA: FAULT")                               \
    X(blank_raw, "Q2 blank row 0xf00, OTP_DATA_RAW")                                        \
    X(blank_raw_fault, "Q2 blank row 0xf00, OTP_DATA_RAW: FAULT")                           \
    X(blank_guarded, "Q2 blank row 0xf00, OTP_DATA_GUARDED")                                \
    X(blank_guarded_fault, "Q2 blank row 0xf00, OTP_DATA_GUARDED: FAULT")                   \
    X(blank_raw_guarded, "Q2 blank row 0xf00, OTP_DATA_RAW_GUARDED")                        \
    X(blank_raw_guarded_fault, "Q2 blank row 0xf00, OTP_DATA_RAW_GUARDED: FAULT")           \
    X(narrow_ecc, "Q2 NUM_GPIOS: 16 bits of OTP_DATA at 0x30, at 0x32 << 16")               \
    X(narrow_ecc_bytes, "Q2 NUM_GPIOS: bytes of OTP_DATA 0x30-0x33")                        \
    X(narrow_raw, "Q2 NUM_GPIOS: 16 bits of OTP_DATA_RAW at 0x60, at 0x62 << 16")           \
    X(narrow_raw_bytes, "Q2 NUM_GPIOS: bytes of OTP_DATA_RAW 0x60-0x63")                    \
    X(single_ecc, "Q4 rows 0xf82 (blank), 0xf83 (one error) through OTP_DATA")              \
    X(single_ecc_fault, "Q4 rows 0xf82 (blank), 0xf83 (one error) through OTP_DATA: FAULT") \
    X(single_guarded, "Q4 rows 0xf82 (blank), 0xf83 (one error) through OTP_DATA_GUARDED")  \
    X(single_guarded_fault, "Q4 rows 0xf82 (blank), 0xf83 (one error) through OTP_DATA_GUARDED: FAULT")\
    X(double_f80, "Q4 rows 0xf80 (two errors), 0xf81 (one error), OTP_DATA")                \
    X(double_f80_fault, "Q4 rows 0xf80 (two errors), 0xf81 (one error), OTP_DATA: FAULT")   \
    X(double_f80_guarded, "Q4 rows 0xf80, 0xf81, OTP_DATA_GUARDED")                         \
    X(double_f80_guarded_fault, "Q4 rows 0xf80, 0xf81, OTP_DATA_GUARDED: FAULT")            \
    X(double_fff, "Q4 rows 0xffe (blank), 0xfff (two errors), OTP_DATA")                    \
    X(double_fff_fault, "Q4 rows 0xffe (blank), 0xfff (two errors), OTP_DATA: FAULT")       \
    X(double_fff_guarded, "Q4 rows 0xffe, 0xfff, OTP_DATA_GUARDED")                         \
    X(double_fff_guarded_fault, "Q4 rows 0xffe, 0xfff, OTP_DATA_GUARDED: FAULT")            \
    X(hole_4000, "Q5 0x40124000")                                                           \
    X(hole_4000_fault, "Q5 0x40124000: FAULT")                                              \
    X(hole_4128, "Q5 0x40124128 (USR + 0x4000)")                                            \
    X(hole_4128_fault, "Q5 0x40124128: FAULT")                                              \
    X(hole_8128, "Q5 0x40128128 (USR + 0x8000)")                                            \
    X(hole_8128_fault, "Q5 0x40128128: FAULT")                                              \
    X(hole_fffc, "Q5 0x4012fffc")                                                           \
    X(hole_fffc_fault, "Q5 0x4012fffc: FAULT")                                              \
    X(register_130, "Q5 0x40120130, no register")                                           \
    X(register_130_fault, "Q5 0x40120130: FAULT")                                           \
    X(register_174, "Q5 0x40120174, after the registers")                                   \
    X(register_174_fault, "Q5 0x40120174: FAULT")                                           \
    X(ecc_end, "Q5 0x40132000, after the ECC window")                                       \
    X(ecc_end_fault, "Q5 0x40132000: FAULT")                                                \
    X(ecc_end_gpios, "Q5 0x40132030, NUM_GPIOS + 0x2000")                                   \
    X(ecc_end_gpios_fault, "Q5 0x40132030: FAULT")                                          \
    X(guarded_end_gpios, "Q5 0x4013a030, NUM_GPIOS + 0x2000, guarded")                      \
    X(guarded_end_gpios_fault, "Q5 0x4013a030: FAULT")                                      \
    X(intr_before, "Q6 INTR before the locked reads")                                       \
    X(lock_ro, "Q6 SW_LOCK60 after SEC = 1")                                                \
    X(ro_ecc, "Q6 page 60 read only, OTP_DATA")                                             \
    X(ro_ecc_fault, "Q6 page 60 read only, OTP_DATA: FAULT")                                \
    X(lock_back, "Q6 SW_LOCK60 after a write of 0")                                         \
    X(lock_2, "Q6 SW_LOCK59 after SEC = 2")                                                 \
    X(lock_2_raw, "Q6 page 59 with SEC = 2, OTP_DATA_RAW")                                  \
    X(lock_2_raw_fault, "Q6 page 59 with SEC = 2, OTP_DATA_RAW: FAULT")                     \
    X(lock_xor, "Q6 SW_LOCK58 = 1, then XOR alias 5")                                       \
    X(lock_clear, "Q6 SW_LOCK58, then CLEAR alias 0xf")                                     \
    X(locked, "Q6 SW_LOCK0 after SEC = 3")                                                  \
    X(locked_ecc, "Q6 page 0 inaccessible, OTP_DATA of NUM_GPIOS")                          \
    X(locked_ecc_fault, "Q6 page 0 inaccessible, OTP_DATA: FAULT")                          \
    X(locked_ecc_intr, "Q6 page 0 inaccessible, INTR after OTP_DATA")                       \
    X(locked_intr_clear, "Q6 INTR after a write of 0x1e")                                   \
    X(locked_raw, "Q6 page 0 inaccessible, OTP_DATA_RAW of NUM_GPIOS")                      \
    X(locked_raw_fault, "Q6 page 0 inaccessible, OTP_DATA_RAW: FAULT")                      \
    X(locked_guarded, "Q6 page 0 inaccessible, OTP_DATA_GUARDED")                           \
    X(locked_guarded_fault, "Q6 page 0 inaccessible, OTP_DATA_GUARDED: FAULT")              \
    X(locked_raw_guarded, "Q6 page 0 inaccessible, OTP_DATA_RAW_GUARDED")                   \
    X(locked_raw_guarded_fault, "Q6 page 0 inaccessible, OTP_DATA_RAW_GUARDED: FAULT")      \
    X(lock63_raw, "Q6 SW_LOCK62 and 63 = 3, OTP_DATA_RAW of row 0xf82")                     \
    X(lock63_raw_fault, "Q6 SW_LOCK62 and 63 = 3, OTP_DATA_RAW of row 0xf82: FAULT")        \
    X(usr, "Q7 USR")                                                                        \
    X(dbg, "Q7 DBG")                                                                        \
    X(bist, "Q7 BIST")                                                                      \
    X(sbpi_status, "Q7 SBPI_STATUS")                                                        \
    X(critical, "Q7 CRITICAL")                                                              \
    X(key_valid, "Q7 KEY_VALID")                                                            \
    X(debugen, "Q7 DEBUGEN")                                                                \
    X(debugen_lock, "Q7 DEBUGEN_LOCK")                                                      \
    X(archsel, "Q7 ARCHSEL")                                                                \
    X(archsel_status, "Q7 ARCHSEL_STATUS")                                                  \
    X(bootdis, "Q7 BOOTDIS")                                                                \
    X(intr, "Q7 INTR")                                                                      \
    X(inte, "Q7 INTE")                                                                      \
    X(intf, "Q7 INTF")                                                                      \
    X(ints, "Q7 INTS")                                                                      \
    X(rcp_status, "Q8 RCP canary status before the calls")                                  \
    X(sys_info_ret, "Q8 get_sys_info(CHIP_INFO): returned")                                 \
    X(sys_info_flags, "Q8 get_sys_info(CHIP_INFO): word 0, flags")                          \
    X(sys_info_package, "Q8 get_sys_info(CHIP_INFO): word 1, package")                      \
    X(sys_info_device, "Q8 word 2 is CHIPID1:CHIPID0 (1: yes, 2: 0)")                       \
    X(sys_info_wafer, "Q8 word 3 is CHIPID3:CHIPID2 (1: yes, 2: 0)")                        \
    X(access_ecc_ret, "Q8 otp_access(ECC read of rows 0x000-0x017): returned")              \
    X(access_ecc_same, "Q8 the same as OTP_DATA (1: yes)")                                  \
    X(access_raw_ret, "Q8 otp_access(raw read of rows 0x000-0x017): returned")              \
    X(access_raw_same, "Q8 the same as OTP_DATA_RAW (1: yes)")                              \
    X(access_locked_ret, "Q8 otp_access(ECC read) of the page 59 (SEC = 3): returned")      \
    X(unexpected_faults, "faults outside of the probes")

struct otp_results
{
    uint32_t cpuid;
#define X(name, text) uint32_t name;
    OTP_RESULTS(X)
#undef X
    uint32_t sw_lock[64];
    uint32_t raw[128];   // rows 0x000-0x07f
    uint32_t ecc[64];    // the same rows through OTP_DATA
    uint32_t locks[128]; // rows 0xf80-0xfff, raw
    uint32_t done;
};

void otp_measure(volatile struct otp_results *r);
