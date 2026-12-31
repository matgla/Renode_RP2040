*** Settings ***
Documentation    Registers, interrupts, data formats, pacing timers and checksums of the RP2040 DMA, without firmware

Resource        dma_common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Create DMA
Test Timeout    120 seconds

*** Variables ***

# EN, 32-bit, both addresses increment, CHAIN_TO = 0 (channel 0: none), no request
${COPY}                 0x1F8039
${COPY_BYTES}           0x1F8031
${COPY_HALVES}          0x1F8035
# The same for channel 1, CHAIN_TO = 1
${COPY_CH1}             0x1F8839
${BSWAP}                0x400000
${QUIET}                0x200000
${SNIFF_EN}             0x800000
${BUSY}                 0x1000000
# TREQ_SEL = 0x3B, the first timer of the DMA
${COPY_TIMER0}          0x1D8039
# TREQ_SEL = 24 (PWM_WRAP0, not driven by any model here)
${COPY_PACED}           0x0C0039
${COMMON}               0x430
${TIMER0}               0x420

*** Keywords ***

Create DMA
    Execute Command    include @${CURDIR}/dma_unit_tests.resc
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true
    Execute Command    emulation SetGlobalQuantum "0.00001"
    Execute Command    sysbus.dma Frequency 125000000

Pending Interrupts Should Be
    [Documentation]    DMA_IRQ_0 and DMA_IRQ_1 in the ISPR of both cores
    [Arguments]    ${expected}
    FOR    ${core}    IN    0    1
        ${value}=    Execute Command    sysbus ReadDoubleWord 0xE000E200 sysbus.cpu${core}
        ${value}=    Evaluate    ${value.strip()} >> 11 & 3
        Should Be Equal As Integers    ${value}    ${expected}
    END

*** Test Cases ***

Interrupts Are Masked And Forced
    Fill Memory                1    2
    Set Channel                1    ${SOURCE}    ${DESTINATION}    1    ${COPY_CH1}
    Copy                       1    ${COPY}
    Write DMA                  ${COMMON}    2
    Execute Command            emulation RunFor "0.00001"
    DMA Should Be              ${INTR}     3
    DMA Should Be              ${INTS0}    0
    Interrupt Should Be        0    False
    Pending Interrupts Should Be    0

    Write DMA                  ${INTE0}    1
    Interrupt Should Be        0    True
    Interrupt Should Be        1    False
    Write DMA                  ${INTE0} + 0x10    2
    DMA Should Be              ${INTS0}    1
    DMA Should Be              ${INTS0} + 0x10    2
    Pending Interrupts Should Be    3

    # Written ones clear the flags, in every INTS
    Write DMA                  ${INTS0}    1
    Interrupt Should Be        0    False
    Interrupt Should Be        1    True
    Write DMA                  ${INTS0}    2
    Interrupt Should Be        1    False
    DMA Should Be              ${INTR}     0

    Write DMA                  ${INTF0}    0x10
    Interrupt Should Be        0    True
    DMA Should Be              ${INTR}     0
    DMA Should Be              ${INTS0}    0x10
    Write DMA                  ${INTF0}    0
    Interrupt Should Be        0    False

Quiet Channel Raises The Interrupt On A Null Trigger
    Fill Memory                1
    Copy                       1    ${COPY} | ${QUIET}
    Destination Should Be      1    ${UNTOUCHED}
    DMA Should Be              ${INTR}    0
    # AL1_TRANS_COUNT_TRIG
    Write DMA                  0x1C    0
    DMA Should Be              ${INTR}    1

Channel Registers Have Atomic Aliases
    Write DMA                  ${AL1_CTRL}    ${COPY}
    Write DMA                  0x2000 + ${AL1_CTRL}    ${BSWAP}
    DMA Should Be              ${AL1_CTRL}    ${COPY} | ${BSWAP}
    Write DMA                  0x3000 + ${AL1_CTRL}    ${BSWAP} | 1
    DMA Should Be              ${AL1_CTRL}    ${COPY} - 1
    Write DMA                  0x1000 + ${AL1_CTRL}    3
    DMA Should Be              ${AL1_CTRL}    ${COPY} + 2
    Write DMA                  0x2000 + ${READ_ADDR}    0x20000004
    DMA Should Be              ${READ_ADDR}    0x20000004

Data Are Swapped
    [Template]    Swapped Word Should Be
    ${COPY}           0x00112233
    ${COPY_HALVES}    0xEEEE0011
    ${COPY_BYTES}     0xEEEEEE00

Address Can Stay
    Fill Memory                7    8    9
    # INCR_READ is 0
    Copy                       3    ${COPY} - 0x10
    Destination Should Be      7    7    7    ${UNTOUCHED}

Transfer Count Is Live
    [Documentation]            The channel shows the remaining transfers, the next start uses the written value
    Fill Memory                1    2    3
    Set Channel                0    ${SOURCE}    ${DESTINATION}    3    ${COPY_PACED}
    DMA Should Be              ${TRANS_COUNT}    0
    DMA Should Be              0x804             3
    Write DMA                  ${CTRL_TRIG}      ${COPY_PACED}
    Execute Command            sysbus.dma OnGPIO 24 true
    DMA Should Be              ${TRANS_COUNT}    2
    Destination Should Be      1    ${UNTOUCHED}

Long Copy Takes Time
    [Documentation]            One transfer per clock: 12500 words take 100 us at 125 MHz. Up to 1024 words are done ahead
    Set Channel                0    0x20000000    0x20020000    12500    ${COPY}
    Write DMA                  ${INTE0}     1
    Write DMA                  ${CTRL_TRIG}    ${COPY}
    Execute Command            emulation RunFor "0.00008"
    DMA Should Be              ${AL1_CTRL}    ${BUSY}    ${BUSY}
    Interrupt Should Be        0    False
    Execute Command            emulation RunFor "0.00003"
    DMA Should Be              ${AL1_CTRL}    0    ${BUSY}
    Interrupt Should Be        0    True

Timer Paces A Transfer
    [Documentation]            1 / 1250 of 125 MHz is 100 kHz
    Write DMA                  ${TIMER0}    0x000104E2
    Set Channel                0    0x20000000    0x20020000    1000    ${COPY_TIMER0}
    Write DMA                  ${CTRL_TRIG}    ${COPY_TIMER0}
    Execute Command            emulation RunFor "0.001"
    ${left}=                   Execute Command    sysbus ReadDoubleWord 0x50000008
    Should Be True             899 <= int(${left.strip()}) <= 901

Channel That Reads Nothing Reports A Bus Error
    [Documentation]            The channel stops, both flags are cleared by writing 1
    Fill Memory                1
    Copy                       2    ${COPY}    read=0x20100000
    DMA Should Be              ${AL1_CTRL}    0xC0000000    0xE1000000
    DMA Should Be              ${INTR}        1
    Write DMA                  ${AL1_CTRL}    0x40000000 | ${COPY}
    DMA Should Be              ${AL1_CTRL}    0    0xE1000000
    Copy                       2    ${COPY}    write=0x20100000
    DMA Should Be              ${AL1_CTRL}    0xA0000000    0xE1000000

Peripheral Without A Model Is Not A Bus Error
    # PWM
    Copy                       2    ${COPY}    write=0x40050000
    DMA Should Be              ${AL1_CTRL}    0    0xE1000000

Checksums Are Correct
    [Documentation]            Known check values, the CRCs were also measured on a Pico H. The last one is a sum
    [Template]                 Checksum Should Be
    # SNIFF_CTRL    seed          expected      CTRL                          registers
    0xC21           0xFFFFFFFF    0xCBF43926    ${COPY_BYTES} | ${SNIFF_EN}    ${COMMON}
    0x801           0xFFFFFFFF    0xFC891918    ${COPY_BYTES} | ${SNIFF_EN}    ${COMMON}
    0x041           0xFFFF        0x29B1        ${COPY_BYTES} | ${SNIFF_EN}    ${COMMON}
    0x461           0             0x21890000    ${COPY_BYTES} | ${SNIFF_EN}    ${COMMON}
    0x1E1           5             0x1E2         ${COPY_BYTES} | ${SNIFF_EN}    ${COMMON}

Checksum Ignores Other Channels
    [Template]                 Checksum Should Be
    # The channel is not enabled, DMACH = 1, EN = 0
    0x1E1           5             5             ${COPY_BYTES}                  ${COMMON}
    0x1E3           5             5             ${COPY_BYTES} | ${SNIFF_EN}    ${COMMON}
    0x1E0           5             5             ${COPY_BYTES} | ${SNIFF_EN}    ${COMMON}

*** Keywords ***

Swapped Word Should Be
    [Arguments]    ${ctrl}    ${expected}
    Fill Memory                0x33221100
    Copy                       1    ${ctrl} | ${BSWAP}
    Destination Should Be      ${expected}
