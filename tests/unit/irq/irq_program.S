/**
 * irq_program.S
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

// Program of both cores for "Start Program" in irq_common.resource, which holds it as words. The keyword puts a vector table at
// 0x20020000, every exception enters the handler.
//
// 0x20030000 + 0x400 * core: number of entries of each exception. An interrupt is disabled by its handler, the NMI is not.
// 0x20030800: 1 to enable interrupts (PRIMASK)
// 0x20030804: order for core 0: 1 writes to the FIFO of core 1, 2 executes SEV
// 0x20030808: how often core 1 left WFE, only when 0x2003080c is 1
//
//   arm-none-eabi-gcc -mcpu=cortex-m0plus -nostdlib -Wl,-Ttext=0x20020200 -Wl,-e,0 irq_program.S -o irq_program.elf
//   arm-none-eabi-objcopy -O binary irq_program.elf irq_program.bin

    .syntax unified
    .cpu cortex-m0plus
    .thumb

    .thumb_func
start:
    cpsid i
    ldr r4, =0x20030800
    ldr r0, [r4]
    cmp r0, #0
    beq 1f
    cpsie i
1:  ldr r6, =0xd0000000
    ldr r5, [r6]
    cmp r5, #0
    bne core1
core0:
    ldr r0, [r4, #4]
    movs r1, #0
    cmp r0, #1
    beq fifo
    cmp r0, #2
    bne core0
    str r1, [r4, #4]
    sev
    b core0
fifo:
    str r1, [r4, #4]
    str r1, [r6, #0x54]
    b core0

core1:
    ldr r0, [r4, #12]
    cmp r0, #0
    beq .
    sev                         // the first WFE takes this event
    wfe
    wfe
    movs r0, #1
    str r0, [r4, #8]
    b .

    .balign 4
    .thumb_func
    .global handler
handler:
    mrs r0, ipsr
    ldr r1, =0xd0000000
    ldr r1, [r1]
    lsls r1, r1, #10
    ldr r2, =0x20030000
    adds r2, r2, r1
    lsls r1, r0, #2
    ldr r3, [r2, r1]
    adds r3, r3, #1
    str r3, [r2, r1]
    subs r0, r0, #16
    blo 1f
    lsrs r1, r0, #5
    lsls r1, r1, #2
    movs r3, #31
    ands r0, r0, r3
    movs r3, #1
    lsls r3, r3, r0
    ldr r2, =0xe000e180         // ICER
    str r3, [r2, r1]
    dsb
1:  bx lr
    .pool
