*** Settings ***
Resource        irq_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***
${SETUP}            irq_rp2040_unit_tests.resc
${LINES_COUNT}      32
${PRIORITY_BITS}    0xc0
${RESETS_BASE}      0x4000c000
${PSM_BASE}         0x40010000
${PROC1}            16
${XOSC_BASE}        0x40024000
${CLOCKS_BASE}      0x40008000
${ADC_CTRL}         0x40008060
${TIMER_BASE}       0x40054000
${TIMER_INTE}       0x40054038
${TIMER_INTF}       0x4005403c
${GPIO_IRQ}         13
${GPIO_INTF_CORE0}  0x40014110
${GPIO_INTF_CORE1}  0x40014140
${SYSCFG_RESET}     18
${SSI}              0x18000000
${START_TICKS}      0x4005802c=0x20c

@{SPARE}            26    27    28    29    30    31

# name | IRQ | cores | bit of RESETS | steps that force the interrupt | steps that clear it
@{LINES}
...    Timer 0 | 0 | 0 1 | 21 | 0x4005403c=0x1 | 0x4005403c=0
...    Timer 1 | 1 | 0 1 | 21 | 0x4005403c=0x2 | 0x4005403c=0
...    Timer 2 | 2 | 0 1 | 21 | 0x4005403c=0x4 | 0x4005403c=0
...    Timer 3 | 3 | 0 1 | 21 | 0x4005403c=0x8 | 0x4005403c=0
...    PWM | 4 | 0 1 | 14 | 0x400500ac=0x1 | 0x400500ac=0
...    SSI | 6 | 0 1 | - | 0x18000008=0 0x1800002c=1 0x18000008=1 | 0x1800002c=0
...    PIO0 0 | 7 | 0 1 | 10 | 0x50200130=0x1 | 0x50200130=0
...    PIO0 1 | 8 | 0 1 | 10 | 0x5020013c=0x1 | 0x5020013c=0
...    PIO1 0 | 9 | 0 1 | 11 | 0x50300130=0x1 | 0x50300130=0
...    PIO1 1 | 10 | 0 1 | 11 | 0x5030013c=0x1 | 0x5030013c=0
...    DMA 0 | 11 | 0 1 | 2 | 0x50000408=0x1 | 0x50000408=0
...    DMA 1 | 12 | 0 1 | 2 | 0x50000418=0x1 | 0x50000418=0
...    GPIO of core 0 | 13 | 0 | 5 | 0x40014110=0x1 | 0x40014110=0
...    GPIO of core 1 | 13 | 1 | 5 | 0x40014140=0x1 | 0x40014140=0
...    QSPI of core 0 | 14 | 0 | 6 | 0x40018038=0x1 | 0x40018038=0
...    QSPI of core 1 | 14 | 1 | 6 | 0x40018044=0x1 | 0x40018044=0
...    SIO FIFO of core 0 | 15 | 0 1 | - | 1:0xd0000054=1 | 0:0xd0000058=?
...    SIO FIFO of core 1 | 16 | 0 1 | - | 0:0xd0000054=1 | 1:0xd0000058=?
...    Clocks | 17 | 0 1 | - | 0x400080c0=0x1 | 0x400080c0=0
...    SPI0 | 18 | 0 1 | 16 | 0x4003c004=2 0x4003c014=8 | 0x4003c014=0
...    SPI1 | 19 | 0 1 | 17 | 0x40040004=2 0x40040014=8 | 0x40040014=0
...    UART0 | 20 | 0 1 | 22 | 0x40034024=0x1 0x4003402c=0x60 0x40034030=0x381 0x40034038=0x20 0x40034000=0x55 | 0x40034038=0
...    UART1 | 21 | 0 1 | 23 | 0x40038024=0x1 0x4003802c=0x60 0x40038030=0x381 0x40038038=0x20 0x40038000=0x55 | 0x40038038=0
...    ADC | 22 | 0 1 | 0 | 0x4004c01c=0x1 | 0x4004c01c=0
...    I2C0 | 23 | 0 1 | 3 | 0x4004406c=0 0x40044030=0x10 0x4004406c=1 | 0x40044030=0
...    I2C1 | 24 | 0 1 | 4 | 0x4004806c=0 0x40048030=0x10 0x4004806c=1 | 0x40048030=0
...    RTC | 25 | 0 1 | 15 | 0x4005c028=0x1 | 0x4005c028=0

# Inputs without a model. A new model moves its row to the table above
@{NOT_MODELLED}
...    USB | 5

*** Keywords ***
Start Ssi
    [Arguments]    ${tx_threshold}=0    ${rx_threshold}=15
    Write    ${SSI} + 0x08    0
    Should Read    ${SSI} + 0x34    0
    # 8-bit frames, transmit and receive
    Write    ${SSI} + 0x00    0x00070000
    Write    ${SSI} + 0x14    4
    Write    ${SSI} + 0x18    ${tx_threshold}
    Write    ${SSI} + 0x1c    ${rx_threshold}
    Write    ${SSI} + 0x08    1

Ssi Should Raise
    [Arguments]    ${raw}
    Should Read    ${SSI} + 0x34    ${raw}    message=RISR

Ssi Line Should Be
    [Arguments]    ${expected}
    Clear Pending
    Pending Should Be    6    ${{ "0 1" if ${expected} else "none" }}    SSI

Set Nmi Mask
    [Arguments]    ${core}    ${mask}
    Write    0x40004000 + 4 * ${core}    ${mask}

Nmi Mask Should Be
    [Arguments]    ${core}    ${expected}
    Should Read    0x40004000 + 4 * ${core}    ${expected}

*** Test Cases ***
Every Line Reaches Its Cores
    Every Line Should Reach Its Cores

Every Input Is In The Tables
    Every Input Should Be In The Tables

Alarm Enters Only The Core That Enables It
    Alarm Should Enter Only The Core That Enables It

Spare Interrupts Enter Their Handler
    Spare Interrupts Should Enter Their Handler

Priorities Have The Bits Of The Chip
    Priorities Should Have The Bits Of The Chip

Registers End At The Last Line
    Registers Should End At The Last Line

Masked Line Raises The NMI Until It Drops
    Masked Line Should Raise The Nmi Until It Drops

Mask Raises The NMI When The Line Is Already High
    Mask Should Raise The Nmi When The Line Is Already High

NMI Follows Only Its Lines
    Nmi Should Follow Only Its Lines

Core Local Line Raises The NMI Of Core 1
    Core Local Line Should Raise The Nmi Of Core 1

Active Line Is Pending After A Reset Of The Core
    Active Line Should Be Pending After A Reset Of The Core

Machine Reset Clears The NMI
    Machine Reset Should Clear The Nmi

Snapshot Keeps Masks And Lines
    Snapshot Should Keep Masks And Lines

SEV Wakes The Other Core
    Sev Should Wake The Other Core

SSI Interrupts Of The FIFO Levels
    [Documentation]    SSI as a plain SPI master (note of Table 81). Datasheet 4.10.7, not measured
    Prepare Interrupts
    Start Ssi    tx_threshold=2    rx_threshold=1
    Ssi Should Raise    0x1
    # TXE: at or below the threshold. The clock of SSI runs only in Run For
    Write    ${SSI} + 0x2c    0x1
    Ssi Line Should Be    1
    Write    ${SSI} + 0x60    1
    Write    ${SSI} + 0x60    2
    Ssi Line Should Be    1
    Write    ${SSI} + 0x60    3
    Ssi Should Raise    0
    Ssi Line Should Be    0
    # RXF: above the threshold
    Write    ${SSI} + 0x2c    0x10
    Run For    0.0001
    Should Read    ${SSI} + 0x24    3
    Ssi Should Raise    0x11
    Should Read    ${SSI} + 0x30    0x10
    Ssi Line Should Be    1
    Read    ${SSI} + 0x60
    Ssi Line Should Be    1
    Read    ${SSI} + 0x60
    Ssi Line Should Be    0
    Ssi Should Raise    0x1

SSI Interrupts Of FIFO Errors
    [Documentation]    They stay until their clear register is read. Datasheet 4.10.7, not measured
    Prepare Interrupts
    Start Ssi
    Write    ${SSI} + 0x2c    0x2
    FOR    ${i}    IN RANGE    16
        Write    ${SSI} + 0x60    ${i}
    END
    Ssi Should Raise    0
    Write    ${SSI} + 0x60    16
    Ssi Should Raise    0x2
    Ssi Line Should Be    1
    # RXO: one more frame than the FIFO has places
    Run For    0.0001
    Write    ${SSI} + 0x60    17
    Run For    0.0001
    Ssi Should Raise    0x1b
    FOR    ${i}    IN RANGE    16
        Read    ${SSI} + 0x60
    END
    Ssi Should Raise    0xb
    Should Read    ${SSI} + 0x60    0
    Ssi Should Raise    0xf
    # Each register clears its own interrupt, ICR all of them
    Should Read    ${SSI} + 0x40    1
    Should Read    ${SSI} + 0x40    0
    Ssi Should Raise    0xb
    Should Read    ${SSI} + 0x38    1
    Ssi Should Raise    0x9
    Ssi Line Should Be    0
    Write    ${SSI} + 0x2c    0x8
    Ssi Line Should Be    1
    Should Read    ${SSI} + 0x3c    1
    Ssi Should Raise    0x1
    Ssi Line Should Be    0
    Read    ${SSI} + 0x60
    Ssi Should Raise    0x5
    Should Read    ${SSI} + 0x48    1
    Ssi Should Raise    0x1

NMI Mask Belongs To SYSCFG
    [Documentation]    A reset of the core keeps it, unlike on RP2350 (datasheet 2.3.2)
    Prepare Interrupts
    Set Nmi Mask    0    0xffffffff
    Nmi Mask Should Be    0    0xffffffff
    Set Nmi Mask    1    1
    Reset Core 1
    Nmi Mask Should Be    1    1
    Write    ${TIMER_INTF}    1
    Nmi Should Be Pending    1    1
    Write    ${TIMER_INTF}    0
    Hold    ${SYSCFG_RESET}
    Nmi Mask Should Be    0    0
    Nmi Mask Should Be    1    0
    Release    ${SYSCFG_RESET}
    Clear Nmi
    Write    ${TIMER_INTF}    1
    Nmi Should Be Pending    0    0
    Nmi Should Be Pending    1    0
