/**
 * dcp_ops.S
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

// One function for each instruction of the DCP and for each sequence of the SDK.
// r0 points to the operands, results are written to the same place.

#include "hardware/dcp_instr.inc.S"
#include "hardware/dcp_canned.inc.S"

    .syntax unified
    .cpu cortex-m33
    .thumb
    .text

.macro FUNCTION name
    .p2align 2
    .global dcpq_\name
    .type dcpq_\name, %function
    .thumb_func
dcpq_\name:
.endm

// No operands
.macro OP0 name
FUNCTION \name
    \name
    bx lr
.endm

// Two registers to the coprocessor
.macro OPW name
FUNCTION \name
    ldrd r2, r3, [r0]
    \name r2, r3
    bx lr
.endm

// Two registers from the coprocessor
.macro OPR2 name
FUNCTION \name
    \name r2, r3
    strd r2, r3, [r0]
    bx lr
.endm

// One register from the coprocessor
.macro OPR1 name
FUNCTION \name
    \name r2
    str r2, [r0]
    bx lr
.endm

.macro OPS2 name, s
FUNCTION \name\()_\s
    \name r2, r3, \s
    strd r2, r3, [r0]
    bx lr
.endm

OP0 INIT
OP0 ADD0
OP0 ADD1
OP0 SUB1
OP0 SQR0
OP0 NORM
OP0 NRDF
OP0 NRDD
OP0 NTDC
OP0 NRDC

OPW WXMD
OPW WYMD
OPW WEFD
OPW WXUP
OPW WYUP
OPW WXYU
OPW WXMS
OPW WXMO
OPW WXDD
OPW WXDQ
OPW WXUC
OPW WXIC
OPW WXDC
OPW WXFC
OPW WXFM
OPW WXFD
OPW WXFQ

OPR1 RXVD
OPR1 RCMP
OPR1 RDFA
OPR1 RDFS
OPR1 RDFM
OPR1 RDFD
OPR1 RDFQ
OPR1 RDFG
OPR1 RDIC
OPR1 RDUC
OPR2 RXMD
OPR2 RYMD
OPR2 REFD
OPR2 RXYH
OPR2 RYMR
OPR2 RXMQ
OPR2 RDDA
OPR2 RDDS
OPR2 RDDM
OPR2 RDDD
OPR2 RDDQ
OPR2 RDDG

OPR1 PXVD
OPR1 PCMP
OPR1 PDFA
OPR1 PDFS
OPR1 PDFM
OPR1 PDFD
OPR1 PDFQ
OPR1 PDFG
OPR1 PDIC
OPR1 PDUC
OPR2 PXMD
OPR2 PYMD
OPR2 PEFD
OPR2 PXYH
OPR2 PYMR
OPR2 PXMQ
OPR2 PDDA
OPR2 PDDS
OPR2 PDDM
OPR2 PDDD
OPR2 PDDQ
OPR2 PDDG

.irp s, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15
OPS2 RXMS, \s
OPS2 RYMS, \s
OPS2 PXMS, \s
.endr

// State of the coprocessor to and from six words: xm, ym, the rest
FUNCTION save
    PXMD r2, r3
    strd r2, r3, [r0]
    PYMD r2, r3
    strd r2, r3, [r0, #8]
    PEFD r2, r3
    strd r2, r3, [r0, #16]
    bx lr

FUNCTION restore
    ldrd r2, r3, [r0]
    WXMD r2, r3
    ldrd r2, r3, [r0, #8]
    WYMD r2, r3
    ldrd r2, r3, [r0, #16]
    WEFD r2, r3
    bx lr

// The same for the instance of the Non-secure state, which Secure code reaches as p5
FUNCTION save_p5
    mrrc2 p5, #0, r2, r3, c8
    strd r2, r3, [r0]
    mrrc2 p5, #0, r2, r3, c9
    strd r2, r3, [r0, #8]
    mrrc2 p5, #0, r2, r3, c10
    strd r2, r3, [r0, #16]
    bx lr

FUNCTION restore_p5
    ldrd r2, r3, [r0]
    mcrr p5, #0, r2, r3, c0
    ldrd r2, r3, [r0, #8]
    mcrr p5, #0, r2, r3, c1
    ldrd r2, r3, [r0, #16]
    mcrr p5, #0, r2, r3, c2
    bx lr

// Status to the flags of the processor
FUNCTION flags
    RCMP apsr_nzcv
    mrs r2, apsr
    and r2, r2, #0xf0000000
    str r2, [r0]
    bx lr

FUNCTION class_flags
    RXVD apsr_nzcv
    mrs r2, apsr
    and r2, r2, #0xf0000000
    str r2, [r0]
    bx lr

.macro BEGIN name
FUNCTION \name
    push {r0, r4-r11, lr}
    ldm r0, {r0-r3}
.endm

.macro END
    pop {r2, r4-r11, lr}
    strd r0, r1, [r2]
    bx lr
.endm

// Operands in r0-r3, the second word of a single result is 0
.macro END1
    movs r1, #0
    END
.endm

BEGIN dadd
    dcp_dadd_m r0,r1,r0,r1,r2,r3
END
BEGIN dsub
    dcp_dsub_m r0,r1,r0,r1,r2,r3
END
BEGIN dmul
    dcp_dmul_m r0,r1,r0,r1,r2,r3,r4,r5,r6,r7,r8,r9,r10
END
BEGIN ddiv
    dcp_ddiv_m r0,r1,r0,r1,r2,r3,r4,r5,r6,r7,r8
END
BEGIN ddiv_fast
    dcp_ddiv_fast_m r0,r1,r0,r1,r2,r3,r4,r5,r6,r7,r8
END
BEGIN dsqrt
    dcp_dsqrt_m r0,r1,r0,r1,r4,r5,r6,r7,r8
END
BEGIN dsqrt_fast
    dcp_dsqrt_fast_m r0,r1,r0,r1,r4,r5,r6,r7,r8
END
BEGIN dcmp
    dcp_dcmp_m r0,r0,r1,r2,r3
END1
BEGIN dclassify
    dcp_dclassify_m r0,r0,r1
END1

// Single operands are in r0 and r2
BEGIN fadd
    dcp_fadd_m r0,r0,r2
END1
BEGIN fsub
    dcp_fsub_m r0,r0,r2
END1
BEGIN fmul
    dcp_fmul_m r0,r0,r2,r4,r5
END1
BEGIN fxprod
    dcp_fxprod_m r0,r1,r0,r2,r4,r5
END
BEGIN fdiv
    dcp_fdiv_m r0,r0,r2,r4,r5,r6,r7
END1
BEGIN fdiv_fast
    dcp_fdiv_fast_m r0,r0,r2,r4,r5,r6
END1
BEGIN fsqrt
    dcp_fsqrt_m r0,r0,r4,r5,r6,r7
END1
BEGIN fsqrt_fast
    dcp_fsqrt_fast_m r0,r0,r4,r5,r6,r7
END1
BEGIN fcmp
    dcp_fcmp_m r0,r0,r2
END1
BEGIN fclassify
    dcp_fclassify_m r0,r0
END1

BEGIN float2double
    dcp_float2double_m r0,r1,r0
END
BEGIN double2float
    dcp_double2float_m r0,r0,r1
END1
BEGIN int2double
    dcp_int2double_m r0,r1,r0
END
BEGIN uint2double
    dcp_uint2double_m r0,r1,r0
END
BEGIN int2float
    dcp_int2float_m r0,r0
END1
BEGIN uint2float
    dcp_uint2float_m r0,r0
END1
BEGIN double2int
    dcp_double2int_m r0,r0,r1
END1
BEGIN double2uint
    dcp_double2uint_m r0,r0,r1
END1
BEGIN float2int
    dcp_float2int_m r0,r0
END1
BEGIN float2uint
    dcp_float2uint_m r0,r0
END1
BEGIN double2int_r
    dcp_double2int_r_m r0,r0,r1
END1
BEGIN double2uint_r
    dcp_double2uint_r_m r0,r0,r1
END1
BEGIN float2int_r
    dcp_float2int_r_m r0,r0
END1
BEGIN float2uint_r
    dcp_float2uint_r_m r0,r0
END1
