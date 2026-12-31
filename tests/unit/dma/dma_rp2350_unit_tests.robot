*** Settings ***
Documentation    What is different in the DMA of RP2350: registers, more channels and interrupts, new modes and the abort

Resource        dma_common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Create DMA
Test Timeout    120 seconds

*** Variables ***

# EN, 32-bit, both addresses increment, CHAIN_TO = 0 (channel 0: none), no request
${COPY}                 0x7E0059
${COPY_BYTES}           0x7E0051
# Channel 1 and 15
${COPY_CH1}             0x7E2059
${COPY_CH15}            0x7FE059
${REVERSE_READ}         0x20
${REVERSE_WRITE}        0x80
${BSWAP}                0x1000000
${SNIFF_EN}             0x2000000
${BUSY}                 0x4000000
# TREQ_SEL = 32 (PWM_WRAP0, not driven by any model here)
${DREQ}                 32
${COPY_PACED}           0x400059
${CHAIN_TO_1}           0x2000
${COMMON}               0x450
${CHAN_ABORT}           0x464

*** Keywords ***

Create DMA
    Execute Command    include @${CURDIR}/dma_rp2350_unit_tests.resc
    Execute Command    sysbus.dma Frequency 150000000

Send DREQ
    [Arguments]    ${count}
    Repeat Keyword    ${count} times    Execute Command    sysbus.dma OnGPIO ${DREQ} true

Flag After Write
    [Documentation]    Sets the flag by a transfer from ${read} to ${write}, then writes value to the register or to its alias
    [Arguments]    ${register}    ${flag}    ${alias}    ${value}    ${expected}    ${read}=${SOURCE}    ${write}=${DESTINATION}
    Write DMA      ${INTE0}       1
    Write DMA      ${AL1_CTRL}    0x80000000
    Write DMA      ${INTR}        0xFFFF
    Copy           1    ${COPY}    read=${read}    write=${write}
    DMA Should Be  ${register}    ${flag}    ${flag}
    Write DMA      ${alias} + ${register}    ${value}
    DMA Should Be  ${register}    ${expected}    ${flag}

*** Test Cases ***

Channel 15 And Four Interrupts Work
    Fill Memory                1    2    3
    Set Channel                15    ${SOURCE}    ${DESTINATION}    3    ${COPY_CH15}
    Write DMA                  ${INTE0} + 0x20    0x8000
    Write DMA                  ${INTF0} + 0x30    1
    # MULTI_CHAN_TRIGGER
    Write DMA                  ${COMMON}    0x8000
    Execute Command            emulation RunFor "0.00001"
    Destination Should Be      1    2    3    ${UNTOUCHED}
    DMA Should Be              ${INTR}      0x8000
    Interrupt Should Be        0    False
    Interrupt Should Be        1    False
    Interrupt Should Be        2    True
    Interrupt Should Be        3    True
    # N_CHANNELS
    DMA Should Be              0x468        16
    FOR    ${core}    IN    0    1
        ${value}=    Execute Command    sysbus ReadDoubleWord 0xE000E200 sysbus.cpu${core}
        ${value}=    Evaluate    ${value.strip()} >> 10 & 15
        Should Be Equal As Integers    ${value}    12
    END

Addresses Can Go Down
    Fill Memory                1    2    3    4
    Copy                       4    ${COPY} | ${REVERSE_READ}    read=${SOURCE} + 12
    Destination Should Be      4    3    2    1    ${UNTOUCHED}
    Fill Memory                1    2    3    4
    Copy                       4    ${COPY} | ${REVERSE_WRITE}    write=${DESTINATION} + 12
    Destination Should Be      4    3    2    1    ${UNTOUCHED}

Data Are Swapped
    Fill Memory                0x33221100
    Copy                       1    ${COPY} | ${BSWAP}
    Destination Should Be      0x00112233

Self Triggered Channel Starts Again
    [Documentation]            Mode 1 of TRANS_COUNT
    Fill Memory                1    2    3    4    5
    Set Channel                0    ${SOURCE}    ${DESTINATION}    0x10000002    ${COPY_PACED}
    Write DMA                  ${CTRL_TRIG}    ${COPY_PACED}
    Send DREQ                  5
    Destination Should Be      1    2    3    4    5    ${UNTOUCHED}
    DMA Should Be              ${INTR}           1
    DMA Should Be              ${TRANS_COUNT}    0x10000001

Endless Channel Doesn't Count
    [Documentation]            Mode 15 of TRANS_COUNT
    Fill Memory                1    2    3    4    5
    Set Channel                0    ${SOURCE}    ${DESTINATION}    0xF0000002    ${COPY_PACED}
    Write DMA                  ${CTRL_TRIG}    ${COPY_PACED}
    Send DREQ                  5
    Destination Should Be      1    2    3    4    5    ${UNTOUCHED}
    DMA Should Be              ${INTR}           0
    DMA Should Be              ${TRANS_COUNT}    0xF0000002
    Write DMA                  ${CHAN_ABORT}     1
    DMA Should Be              ${AL1_CTRL}       0    ${BUSY}

Request That Stays Active Doesn't Stop The Emulation
    [Documentation]            The channel waits for UART0 RX, but doesn't read UARTDR. One word in a clock is moved, until the abort
    Fill Memory                1
    Execute Command            sysbus WriteDoubleWord 0x40070030 0x301
    Execute Command            sysbus WriteDoubleWord 0x40070048 1
    Execute Command            sysbus.uart0 WriteChar 65
    # ENDLESS, 32-bit, fixed addresses, TREQ_SEL = 29
    Set Channel                0    ${SOURCE}    ${DESTINATION}    0xF0000001    0x3A0009
    Write DMA                  ${CTRL_TRIG}      0x3A0009
    Execute Command            emulation RunFor "0.0001"
    DMA Should Be              ${AL1_CTRL}       ${BUSY}    ${BUSY}
    Destination Should Be      1    ${UNTOUCHED}
    Execute Command            sysbus WriteDoubleWord ${DESTINATION} 0
    Execute Command            emulation RunFor "0.0001"
    Destination Should Be      1
    Write DMA                  ${CHAN_ABORT}     1
    DMA Should Be              ${AL1_CTRL}       0    ${BUSY}
    # A normal count ends, 15000 clocks are enough for 10000 words
    Set Channel                0    ${SOURCE}    ${DESTINATION}    10000    0x3A0009
    Write DMA                  ${CTRL_TRIG}      0x3A0009
    DMA Should Be              ${AL1_CTRL}       ${BUSY}    ${BUSY}
    Execute Command            emulation RunFor "0.0001"
    DMA Should Be              ${AL1_CTRL}       0    ${BUSY}
    DMA Should Be              ${INTR}           1

Abort Doesn't Raise The Interrupt
    [Documentation]            Measured on a Pico 2 H, RP2040 raises it. The chained channel is started after at least one transfer
    Fill Memory                1    2    3
    Set Channel                1    ${SOURCE}    ${DESTINATION} + 16    1    ${COPY_CH1}
    Set Channel                0    ${SOURCE}    ${DESTINATION}    3    ${COPY_PACED} | ${CHAIN_TO_1}
    Write DMA                  ${CTRL_TRIG}     ${COPY_PACED} | ${CHAIN_TO_1}
    Write DMA                  ${CHAN_ABORT}    1
    Execute Command            emulation RunFor "0.00001"
    DMA Should Be              ${AL1_CTRL}      0    ${BUSY}
    DMA Should Be              ${INTR}          0
    Destination Should Be      ${UNTOUCHED}    ${UNTOUCHED}    ${UNTOUCHED}    ${UNTOUCHED}    ${UNTOUCHED}

    Write DMA                  ${CTRL_TRIG}     ${COPY_PACED} | ${CHAIN_TO_1}
    Send DREQ                  1
    Write DMA                  ${CHAN_ABORT}    1
    Execute Command            emulation RunFor "0.00001"
    DMA Should Be              ${AL1_CTRL}      0    ${BUSY}
    # Only channel 1
    DMA Should Be              ${INTR}          2
    Destination Should Be      1    ${UNTOUCHED}    ${UNTOUCHED}    ${UNTOUCHED}    1

Aliases Read The Register And Write It Back
    [Documentation]            Flags cleared by writing 1, measured on two Pico Plus 2 with tests/hardware/dma_questions
    [Template]                 Flag After Write
    # XOR, SET and CLEAR of the flag, then of another bit
    ${INTR}        1             0x1000    1             1
    ${INTR}        1             0x2000    1             0
    ${INTR}        1             0x3000    1             1
    ${INTR}        1             0x1000    0x20          0
    ${INTR}        1             0x2000    0x20          0
    ${INTR}        1             0x3000    0x20          0
    ${INTS0}       1             0x1000    1             1
    ${INTS0}       1             0x2000    1             0
    ${INTS0}       1             0x3000    1             1
    ${INTS0}       1             0x1000    0x20          0
    ${INTS0}       1             0x2000    0x20          0
    ${INTS0}       1             0x3000    0x20          0
    # AHB_ERROR is written back as 1 and clears READ_ERROR and WRITE_ERROR
    ${AL1_CTRL}    0x40000000    0x1000    0x40000000    0             read=0x30000000
    ${AL1_CTRL}    0x40000000    0x2000    0x40000000    0             read=0x30000000
    ${AL1_CTRL}    0x40000000    0x3000    0x40000000    0             read=0x30000000
    ${AL1_CTRL}    0x40000000    0x2000    ${SNIFF_EN}   0             read=0x30000000
    ${AL1_CTRL}    0x40000000    0x3000    ${SNIFF_EN}   0             read=0x30000000
    ${AL1_CTRL}    0x40000000    0         0x80000000    0             read=0x30000000
    ${AL1_CTRL}    0x40000000    0         ${COPY}       0x40000000    read=0x30000000
    ${AL1_CTRL}    0x20000000    0x2000    0x20000000    0             write=0x30000000
    ${AL1_CTRL}    0x20000000    0x3000    0x20000000    0             write=0x30000000
    ${AL1_CTRL}    0x20000000    0         0x80000000    0             write=0x30000000
    ${AL1_CTRL}    0x20000000    0         ${COPY}       0x20000000    write=0x30000000

Checksums Are Correct
    [Documentation]            Known check values, also measured on a Pico 2 H
    [Template]                 Checksum Should Be
    0xC21           0xFFFFFFFF    0xCBF43926    ${COPY_BYTES} | ${SNIFF_EN}    ${COMMON}
    0x461           0             0x21890000    ${COPY_BYTES} | ${SNIFF_EN}    ${COMMON}
