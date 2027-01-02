*** Comments ***
What the PIO of RP2350 has more than the one of RP2040. The expected values come from the register descriptions of pico-sdk.

*** Settings ***
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Create Machine
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Keywords ***
Create Machine
    Execute Command             include @${CURDIR}/pio_rp2350.resc

Command Should Print
    [Arguments]                 ${command}  ${expected}
    ${result}=                  Execute Command  ${command}
    Should Be Equal             ${result.strip()}  ${expected}

Pin Should Be Visible After
    [Documentation]             Cycles with the synchronizer and with the synchronizer bypassed, the same for both edges
    [Arguments]                 ${instruction}  ${synchronized}  ${bypassed}
    Command Should Print        pin_visible_after "${instruction}" 0  ${synchronized} ${synchronized}
    Command Should Print        pin_visible_after "${instruction}" 1  ${bypassed} ${bypassed}

*** Test Cases ***
Program Sees Its Own Pins
    [Documentation]             Measured on a Pico 2 H by OyasanBa2. Without the synchronizer JMP PIN and WAIT GPIO are slower than on RP2040
    Execute Command             include @${CURDIR}/pio_input_latency.py
    Pin Should Be Visible After  in         4  2
    Pin Should Be Visible After  mov        4  2
    Pin Should Be Visible After  wait_pin   4  2
    Pin Should Be Visible After  jmp_pin    3  2
    Pin Should Be Visible After  wait_gpio  3  2

Registers After Reset And Mask Of GPIOBASE
    Command Should Print        registers  0x10200404 0xf000f00 0xf0 0x0 0x10

Every Flag Can Interrupt A Core
    Command Should Print        flag_interrupts 0  0x1 0x2 0x4 0x8 0x10 0x20 0x40 0x80
    Command Should Print        flag_interrupts 2  0x1 0x2 0x4 0x8 0x10 0x20 0x40 0x80

State Machine Writes Entries Of The RX FIFO
    Command Should Print        put  0x3 0x5 0x9 0x11 0x1000100 0x0

State Machine Reads Entries Of The RX FIFO
    Command Should Print        get  0x11111111 0x22222222 0x33333333 0x44444444 0x33333333

Storage Of The RX FIFO Keeps Its Words
    [Documentation]             This and the next three measured on a Pico 2 H by OyasanBa2. Changes of the mode do not restart the position
    Command Should Print        storage  0x5 0x6 0x3 0x4 0x5 0x6 0x9 0x4 0x12 0x13 0x14 0x15 0x55 0x56 0x42 0x43

PUSH Does Not Stall While The RX FIFO Is Used As Registers
    Command Should Print        push_to_entries 0x8000  0x100 0x0 0x0 0x0 0x42 0x6 0x41 0x42 0x43
    Command Should Print        push_to_entries 0x4000  0x100 0x0 0x0 0x0 0x40 0x40 0x41 0x42 0x43
    Command Should Print        push_to_entries 0xc000  0x100 0x0 0x0 0x0 0x6 0x6 0x41 0x42 0x43

Processor Reads The Entry Selected By Y With FJOIN_RX_GET
    Command Should Print        read_entries 0x8000 2  0x40 0x41 0x42 0x43
    Command Should Print        read_entries 0x4000 2  0x42 0x42 0x42 0x42
    Command Should Print        read_entries 0xc000 1  0x41 0x41 0x41 0x41

INLINE_OUT_EN Applies To Pin Directions
    Command Should Print        inline_out_en  0xf 0x3 0xf 0x3 0xf 0x3 0xf 0x3

FJOIN_RX_PUT And FJOIN_RX_GET Clear The Other Joins
    Command Should Print        join_bits  0x80000000 0x8000 0x4000 0xc000

IN_COUNT Masks The Pins
    Command Should Print        in_count  0x1f 0x1f 0x0 0x1

MOV Writes Pin Directions
    Command Should Print        mov_pindirs  0xa8 0x50 0x0

WAIT JMPPIN Adds The Offset To JMP_PIN
    Command Should Print        wait_jmppin  10 11 11 10

IRQ And WAIT Use Flags Of The Neighbours
    [Documentation]             The blocks form a ring
    Command Should Print        neighbour_flags 0  0x8 0x4 0x2 0x0 0x0 0x0
    Command Should Print        neighbour_flags 1  0x2 0x8 0x4 0x0 0x0 0x0
    Command Should Print        neighbour_flags 2  0x4 0x2 0x8 0x0 0x0 0x0

MOV From STATUS Reads A Flag
    Command Should Print        status_flag 0  100 001 010
    Command Should Print        status_flag 1  010 100 001
    Command Should Print        status_flag 2  001 010 100

GPIOBASE Moves The Pins
    Command Should Print        gpio_base  0x14 0x140000 0x5 0x14

One Write Starts And Stops State Machines Of The Neighbours
    [Documentation]             Cycles between the first edges, CTRL of all blocks, CTRL after the next block is stopped
    Command Should Print        neighbour_start 0  [0, 0, 0] [1, 1, 1] [1, 0, 1]
    Command Should Print        neighbour_start 1  [0, 0, 0] [1, 1, 1] [1, 1, 0]
    Command Should Print        neighbour_start 2  [0, 0, 0] [1, 1, 1] [0, 1, 1]

Flag Set By A Written Instruction Ends A Wait
    Command Should Print        forced_irq_wakes  0x0 0x1

OSR Is Refilled At Once Only If The Threshold Is Met Exactly
    [Documentation]             2: at once, 1: in the next enabled cycle, 0: not refilled (measured on a Pico 2 H)
    Command Should Print        refill 1 1 8 32  0x2 0x1 0x1
    Command Should Print        refill 16 15 16 17 32  0x0 0x2 0x1 0x1
    Command Should Print        refill 32 31 32  0x0 0x2

Empty OSR Is Refilled In The Next Enabled Cycle
    Command Should Print        refill_empty  0x1 0x0

Stalled Written Instruction Does Not Wait For The Divider
    [Documentation]             Stalled before and right after the event, for WAIT IRQ, PULL and OUT
    Command Should Print        written_instruction_ignores_divider  0x1 0x0 0x1 0x0 0x1 0x0

Stalled EXEC Instruction Waits For The Divider
    [Documentation]             Like an instruction of the program, with its delay and without EXEC_STALLED. tests/hardware/pio_exec_questions
    Command Should Print        stalled_exec  0:0 0:3 0:0 0:3 0:0 0:3

Program Is Resumed After IRQ WAIT
    [Documentation]             Addresses and the word that is taken, measured on a Pico 2 H
    Command Should Print        resume_after_irq_wait 32 1  0x2 0x2 0x8 0x3
    Command Should Print        resume_after_irq_wait 16 1  0x2 0x2 0x8 0x99
    Command Should Print        resume_after_irq_wait 32 0  0x2 0x2 0x8 0x10

DMA Serves Every Block
    Command Should Print        move_words 0  32 words
    Command Should Print        move_words 1  32 words
    Command Should Print        move_words 2  32 words

Flags Of The Neighbours Change In The Right Cycle
    [Documentation]             Random programs in all blocks, one of two uses also the pins of the other blocks
    Execute Command             emulation SetGlobalAdvanceImmediately true
    ${result}=                  Execute Command  compare_connected_flags 1 100
    Should Contain              ${result}  100 programs
    Should Contain              ${result}  ${SPACE}0 different

Comparison Detects Blocks Executed One After Another
    Execute Command             emulation SetGlobalAdvanceImmediately true
    ${result}=                  Execute Command  compare_connected_flags 1 20 0
    Should Contain              ${result}  20 programs
    Should Not Contain          ${result}  ${SPACE}0 different
