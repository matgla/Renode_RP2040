*** Settings ***
Resource        irq_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***
${SETUP}            irq_rp2350_unit_tests.resc
${LINES_COUNT}      52
${PRIORITY_BITS}    0xf0
${RESETS_BASE}      0x40020000
${PSM_BASE}         0x40018000
${PROC1}            24
${XOSC_BASE}        0x40048000
${CLOCKS_BASE}      0x40010000
${ADC_CTRL}         0x4001006c
${TIMER_BASE}       0x400b0000
${TIMER_INTE}       0x400b0040
${TIMER_INTF}       0x400b0044
${GPIO_IRQ}         21
${GPIO_INTF_CORE0}  0x40028260
${GPIO_INTF_CORE1}  0x400282a8
${EPPB_BASE}        0xe0080000
${SLEEPCTRL}        0xe0080008
${START_TICKS}      0x4010801c=12 0x40108018=1

@{SPARE}            46    47    48    49    50    51

# name | IRQ | cores | bit of RESETS | steps that force the interrupt | steps that clear it
@{LINES}
...    Timer0 0 | 0 | 0 1 | 23 | 0x400b0044=0x1 | 0x400b0044=0
...    Timer0 1 | 1 | 0 1 | 23 | 0x400b0044=0x2 | 0x400b0044=0
...    Timer0 2 | 2 | 0 1 | 23 | 0x400b0044=0x4 | 0x400b0044=0
...    Timer0 3 | 3 | 0 1 | 23 | 0x400b0044=0x8 | 0x400b0044=0
...    Timer1 0 | 4 | 0 1 | 24 | 0x400b8044=0x1 | 0x400b8044=0
...    Timer1 1 | 5 | 0 1 | 24 | 0x400b8044=0x2 | 0x400b8044=0
...    Timer1 2 | 6 | 0 1 | 24 | 0x400b8044=0x4 | 0x400b8044=0
...    Timer1 3 | 7 | 0 1 | 24 | 0x400b8044=0x8 | 0x400b8044=0
...    PWM 0 | 8 | 0 1 | 16 | 0x400a80fc=0x1 | 0x400a80fc=0
...    PWM 1 | 9 | 0 1 | 16 | 0x400a8108=0x1 | 0x400a8108=0
...    DMA 0 | 10 | 0 1 | 2 | 0x50000408=0x1 | 0x50000408=0
...    DMA 1 | 11 | 0 1 | 2 | 0x50000418=0x1 | 0x50000418=0
...    DMA 2 | 12 | 0 1 | 2 | 0x50000428=0x1 | 0x50000428=0
...    DMA 3 | 13 | 0 1 | 2 | 0x50000438=0x1 | 0x50000438=0
...    PIO0 0 | 15 | 0 1 | 11 | 0x50200174=0x1 | 0x50200174=0
...    PIO0 1 | 16 | 0 1 | 11 | 0x50200180=0x1 | 0x50200180=0
...    PIO1 0 | 17 | 0 1 | 12 | 0x50300174=0x1 | 0x50300174=0
...    PIO1 1 | 18 | 0 1 | 12 | 0x50300180=0x1 | 0x50300180=0
...    PIO2 0 | 19 | 0 1 | 13 | 0x50400174=0x1 | 0x50400174=0
...    PIO2 1 | 20 | 0 1 | 13 | 0x50400180=0x1 | 0x50400180=0
...    GPIO of core 0 | 21 | 0 | 6 | 0x40028260=0x1 | 0x40028260=0
...    GPIO of core 1 | 21 | 1 | 6 | 0x400282a8=0x1 | 0x400282a8=0
...    QSPI of core 0 | 23 | 0 | 7 | 0x40030220=0x1 | 0x40030220=0
...    QSPI of core 1 | 23 | 1 | 7 | 0x4003022c=0x1 | 0x4003022c=0
...    SIO FIFO of core 0 | 25 | 0 | - | 1:0xd0000054=1 | 0:0xd0000058=?
...    SIO FIFO of core 1 | 25 | 1 | - | 0:0xd0000054=1 | 1:0xd0000058=?
...    SIO doorbell of core 0 | 26 | 0 | - | 1:0xd0000180=1 | 0:0xd000018c=1
...    SIO doorbell of core 1 | 26 | 1 | - | 0:0xd0000180=1 | 1:0xd000018c=1
...    Clocks | 30 | 0 1 | - | 0x400100cc=0x1 | 0x400100cc=0
...    SPI0 | 31 | 0 1 | 18 | 0x40080004=2 0x40080014=8 | 0x40080014=0
...    SPI1 | 32 | 0 1 | 19 | 0x40088004=2 0x40088014=8 | 0x40088014=0
...    UART0 | 33 | 0 1 | 26 | 0x40070024=0x1 0x4007002c=0x60 0x40070030=0x381 0x40070038=0x20 0x40070000=0x55 | 0x40070038=0
...    UART1 | 34 | 0 1 | 27 | 0x40078024=0x1 0x4007802c=0x60 0x40078030=0x381 0x40078038=0x20 0x40078000=0x55 | 0x40078038=0
...    ADC | 35 | 0 1 | 0 | 0x400a001c=0x1 | 0x400a001c=0
...    I2C0 | 36 | 0 1 | 4 | 0x4009006c=0 0x40090030=0x10 0x4009006c=1 | 0x40090030=0
...    I2C1 | 37 | 0 1 | 5 | 0x4009806c=0 0x40098030=0x10 0x4009806c=1 | 0x40098030=0
...    OTP | 38 | 0 1 | - | 0x4012016c=0x1 | 0x4012016c=0
...    PLL_SYS | 42 | 0 1 | 14 | 0x40050018=0x1 | 0x40050018=0
...    PLL_USB | 43 | 0 1 | 15 | 0x40058018=0x1 | 0x40058018=0
...    POWMAN timer | 45 | 0 1 | - | 0x401000e8=0x2 | 0x401000e8=0

# Inputs without a model. A new model moves its row to the table above
@{NOT_MODELLED}
...    USB | 14
...    GPIO, Non-secure | 22
...    QSPI, Non-secure | 24
...    SIO FIFO, Non-secure | 27
...    SIO doorbell, Non-secure | 28
...    SIO MTIMECMP | 29
...    TRNG | 39
...    CTI of core 0 | 40
...    CTI of core 1 | 41
...    POWMAN power states | 44

*** Keywords ***
Set Nmi Mask
    [Arguments]    ${core}    ${mask}
    Write    ${EPPB_BASE}    ${{ hex(${mask} & 0xffffffff) }}    ${core}
    Write    ${EPPB_BASE} + 4    ${{ hex(${mask} >> 32) }}    ${core}

Nmi Mask Should Be
    [Arguments]    ${core}    ${expected}
    Should Read    ${EPPB_BASE}    ${{ ${expected} & 0xffffffff }}    ${core}
    Should Read    ${EPPB_BASE} + 4    ${{ ${expected} >> 32 }}    ${core}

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

NMI Mask Is Core Local And Is Reset With The Core
    [Documentation]    Q5, Q6
    Prepare Interrupts
    Set Nmi Mask    0    0xffffffffffffffff
    Nmi Mask Should Be    0    0xfffffffffffff
    Nmi Mask Should Be    1    0
    Set Nmi Mask    1    0x100000001
    Reset Core 1
    Nmi Mask Should Be    0    0xfffffffffffff
    Nmi Mask Should Be    1    0
    # The bootrom of core 1 has written to the FIFO, which raised the NMI of core 0
    Set Nmi Mask    0    0
    Clear Nmi
    # IRQ 33 is in the second register
    Set Nmi Mask    1    0x200000000
    Execute Steps    0x40070024=0x1 0x4007002c=0x60 0x40070030=0x381 0x40070038=0x20 0x40070000=0x55
    Run For    0.0002
    Nmi Should Be Pending    0    0
    Nmi Should Be Pending    1    1

Sleep Control
    [Documentation]    Q7: WICENACK follows WICENREQ after one read. A reset of the core restores both
    Prepare Interrupts
    FOR    ${core}    IN    0    1
        Should Read    ${SLEEPCTRL}    6    ${core}
        Write    ${SLEEPCTRL}    0    ${core}
        Should Read    ${SLEEPCTRL}    4    ${core}
        Should Read    ${SLEEPCTRL}    0    ${core}
        Should Read    ${SLEEPCTRL}    0    ${core}
        Write    ${SLEEPCTRL}    2    ${core}
        Should Read    ${SLEEPCTRL}    2    ${core}
        Should Read    ${SLEEPCTRL}    6    ${core}
        Write    ${SLEEPCTRL}    0xffffffff    ${core}
        Should Read    ${SLEEPCTRL}    7    ${core}
        Write    ${SLEEPCTRL}    0    ${core}
    END
    Reset Core 1
    Should Read    ${SLEEPCTRL}    6    1
    Should Read    ${SLEEPCTRL}    4    0
    Should Read    ${SLEEPCTRL}    0    0

Priorities Of Non-secure Interrupts
    [Documentation]    Q1, the alias of the Non-secure registers
    Prepare Interrupts
    Write    0xe002e400    0xffffffff    0
    Nvic Should Read    0    ${IPR}    0
    Write Nvic    0    0x380    0xf
    Write    0xe002e400    0xffffffff    0
    Should Read    0xe002e400    0xf0f0f0f0    0
    Nvic Should Read    0    ${IPR}    0xf0f0f0f0
    Write Nvic    0    0x384    0xffffffff
    Nvic Should Read    0    0x384    0xfffff
