/**
 * reset_core1.S
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Program of core 0 for "Set Reset Core 1 Program" in boot_common.resource, which holds it as
// words. It does what multicore_reset_core1 and multicore_launch_core1 of the SDK do, three
// times. Core 1 counts its starts at 0x20030000, the result is at 0x20030004: the number of
// starts, or 0xbad when the first word from core 1 is not 0.
//
//   arm-none-eabi-gcc -mcpu=cortex-m0plus -nostdlib -Wl,-Ttext=0x20020000 -Wl,-e,0 \
//       reset_core1.S -o reset_core1.elf
//   arm-none-eabi-objcopy -O binary reset_core1.elf reset_core1.bin

    .syntax unified
    .cpu cortex-m0plus
    .thumb

    .word 0x20042000
    .word start + 1
frce_off:
    .word 0                     // PSM FRCE_OFF, written by the keyword
    .word 0                     // the bit of PROC1, written by the keyword
sequence:
    .word 0, 0, 1, 0x20020000, 0x20041000, core1 + 1

    .thumb_func
start:
    ldr r0, =frce_off
    ldr r4, [r0]
    ldr r5, [r0, #4]            // proc1
    ldr r6, =0xd0000000
    movs r7, #0
again:
    ldr r0, =0x2000             // SET alias
    str r5, [r4, r0]
1:  ldr r0, [r4]
    tst r0, r5
    beq 1b
    ldr r0, =0x3000             // CLEAR alias
    str r5, [r4, r0]
    bl pop
    cmp r0, #0
    bne failed
restart:
    movs r2, #0
next:
    ldr r3, =sequence
    ldr r3, [r3, r2]
    cmp r3, #0
    bne push
drain:
    ldr r0, [r6, #0x50]
    lsrs r0, r0, #1
    bcc drained
    ldr r0, [r6, #0x58]
    b drain
drained:
    sev
push:
    ldr r0, [r6, #0x50]
    lsrs r0, r0, #2
    bcc push
    str r3, [r6, #0x54]
    sev
    bl pop
    cmp r0, r3
    bne restart
    adds r2, r2, #4
    cmp r2, #24
    bne next
    adds r7, r7, #1
    ldr r1, =0x20030000
2:  ldr r0, [r1]
    cmp r0, r7
    bne 2b
    cmp r7, #3
    bne again
    b done
failed:
    ldr r7, =0xbad
    ldr r1, =0x20030000
done:
    str r7, [r1, #4]
    b .

    .thumb_func
pop:
    ldr r0, [r6, #0x50]
    lsrs r0, r0, #1
    bcs 3f
    wfe
    b pop
3:  ldr r0, [r6, #0x58]
    bx lr

    .thumb_func
core1:
    ldr r1, =0x20030000
    ldr r0, [r1]
    adds r0, r0, #1
    str r0, [r1]
    b .
    .pool
