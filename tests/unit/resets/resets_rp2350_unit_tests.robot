*** Settings ***
Resource        resets_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Released
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            resets_rp2350_unit_tests.resc
${RESETS_BASE}      0x40020000
${ALL_BITS}         0x1fffffff
${ALWAYS_DONE}      0x00400000
${XOSC_BASE}        0x40048000
${CLOCKS_BASE}      0x40010000
${REF_CTRL}         0x30
${ADC_CTRL}         0x6c
${WATCHDOG_BASE}    0x400d8000
${TICKS_BASE}       0x40108000
${PSM_BASE}         0x40018000
${PSM_WDSEL_OF_SDK}  0x01fffff3
${ADC_BASE}         0x400a0000
${DMA_BASE}         0x50000000
${DMA_BIT}          2
${IO_BASE}          0x40028000
${IO_BIT}           6
${PADS_BASE}        0x40038000
${PADS_BIT}         9
${PLL_BASE}         0x40050000
${PLL_BIT}          14
${PWM_BASE}         0x400a8000
${PWM_BIT}          16
${SPI0_BASE}        0x40080000
${SPI0_BIT}         18
${TIMER}            timer0
${TIMER_BASE}       0x400b0000
${TIMER_BIT}        23
${UART0_BASE}       0x40070000
${UART0_BIT}        26
${SIO_BASE}         0xd0000000
${PIO0_BASE}        0x50200000
${PIO0_TXF0}        0x50200010
${PIO0_BIT}         11
${IO_IRQ}           21

# Q8: a pad reset by RESETS with ISO = 0
${PAD_RESET}        0x16
${IO_INTR}          0x230
${IO_INTE}          0x248
${SIO_OUT}          0x10
${SIO_OUT_SET}      0x18
${SIO_OE}           0x30
${SIO_OE_SET}       0x38
${SIO_OE_CLR}       0x40
${PWM_INTR}         0xf4
${PWM_INTE}         0xf8
${PWM_IRQ}          IRQ0
${TIMER_INTR}       0x3c
${TIMER_INTE}       0x40
# EN, words, increment of the write address, CHAIN_TO = 0, TREQ of timer 0
${DMA_TIMER_CTRL}   0x760049
# The same with a fixed write address
${DMA_FIXED_CTRL}   0x760009
# EN, bytes, TREQ 28, UART0 TX
${DMA_UART_CTRL}    0x380001
${DMA_BUSY}         0x04000000
${DMA_TIMER0}       0x440

# Bit of RESET, a register, a value, and the value of the register after a reset
@{BLOCKS}
...    0    0x400a0010    0x1000    0x0
...    2    0x50000000    0x20000000    0x0
...    6    0x4002801c    0x5    0x1f
...    14    0x40050008    0x64    0x0
...    15    0x40058008    0x64    0x0
...    16    0x400a8010    0x1234    0xffff
...    18    0x40080010    0x2    0x0
...    19    0x40088010    0x2    0x0
...    23    0x400b0040    0x1    0x0
...    24    0x400b8040    0x1    0x0
...    26    0x40070028    0x5    0x0
...    27    0x40078028    0x5    0x0

*** Keywords ***
Start Ticks
    # 1 MHz for the timer and the watchdog
    Write    ${TICKS_BASE}    0x1c    12
    Write    ${TICKS_BASE}    0x18    1
    Write    ${TICKS_BASE}    0x34    12
    Write    ${TICKS_BASE}    0x30    1

Stop Ticks
    Write    ${TICKS_BASE}    0x30    0

Use The Next Pio
    # irq next set 2, then NEXTPREV_SM_ENABLE and NEXT_PIO_MASK
    Write    ${PIO0_BASE}    0xd8    0xc01a
    Run For    0.000002
    Write    ${PIO0_BASE}    0x00    0x01100000
    Run For    0.000002

*** Test Cases ***
All Blocks Are In Reset After Loading
    [Tags]    Q1
    [Setup]    Prepare Resets
    All Blocks Are In Reset After Loading

Registers Keep What Was Written
    [Tags]    R1    Q1
    [Setup]    Prepare Resets
    Registers Keep What Was Written

Aliases And Narrow Writes Of Wdsel
    [Tags]    R1    R8    Q7
    [Setup]    Prepare Resets
    Aliases And Narrow Writes

Every Bit Of Reset Has Its Own Done
    [Tags]    R1    Q2
    [Setup]    Prepare Resets
    Every Bit Of Reset Has Its Own Done

Only The Selected Block Is Reset
    [Tags]    R2    Q11
    Only The Selected Block Is Reset

Block In Reset Can Not Be Reached
    [Tags]    R6    Q3
    Blocks In Reset Can Not Be Reached

Second Write Of The Same Bit
    [Tags]    R2
    A Second Write Of The Same Bit Does Not Matter

Machine Reset
    [Tags]    Q1
    Machine Reset Puts All Blocks In Reset

Snapshot
    [Tags]    R6
    Snapshot Keeps A Block In Reset

Done Of Uart Waits For Clk Peri
    [Tags]    Q4
    Done Waits For The Clock    ${UART0_BIT}    0x48

Done Of Spi Waits For Clk Peri
    [Tags]    Q4
    Done Waits For The Clock    ${SPI0_BIT}    0x48

Done Of Adc Waits For Clk Adc
    [Tags]    Q4
    Done Waits For The Clock    0    ${ADC_CTRL}

Uart Is Reset While It Works
    [Tags]    R5    Q5
    Uart Is Reset While It Sends

Spi Is Reset While It Works
    [Tags]    R5    Q5
    Spi Is Reset While It Sends

Pwm Is Reset While It Works
    [Tags]    R5    Q5
    Pwm Is Reset While It Drives A Pin

Timer Is Reset While It Works
    [Tags]    R5    Q5
    Timer Is Reset While It Counts

Adc Is Reset While It Works
    [Tags]    R5    Q5
    Adc Is Reset While It Converts

Dma Is Reset While It Works
    [Tags]    R5    Q5
    Dma Is Reset While A Channel Is Busy

Dma Paced By A Block In Reset
    [Tags]    Q6
    Dma Waits For A Block In Reset

Dma Paced By A Pio In Reset
    [Tags]    Q12
    Dma Does Not Write To A Pio In Reset

Dma Started After The Reset Of A Pio
    [Tags]    Q12
    Dma Fills A Pio After Its Reset

Dma And Its Target In One Write
    [Tags]    R5
    Dma And Its Target Are Reset Together

Io Bank Alone
    [Tags]    R3    R4    Q9
    Io Bank Is Reset Alone

Io Bank With A Level Interrupt
    [Tags]    Q14
    Reset Of Io Bank Leaves No Interrupt    0x1000

Io Bank With An Edge Interrupt
    [Tags]    Q14
    Reset Of Io Bank Leaves No Interrupt    0x4000

Edge Of A Pin Is Pending
    [Tags]    Q14
    Gpio Interrupt Is Seen By The Nvic

Pads Alone
    [Tags]    R3    Q8
    Pads Are Reset Alone

Pads In Reset
    [Tags]    R6    Q3    Q8
    Pads In Reset Read Their Reset Values

Device Keeps Its Pin
    [Tags]    R4
    A Device Keeps Its Pin After The Output Is Released

System Pll In Use
    [Tags]    R5
    System Pll Is Reset While It Is Used

Watchdog Trigger
    [Tags]    R7    Q10
    Watchdog Trigger Resets The Selected Block

Watchdog Timeout
    [Tags]    R7    Q10
    Watchdog Timeout Resets The Selected Block

Watchdog With Two Blocks
    [Tags]    R7    Q10
    Watchdog Resets Two Blocks

Watchdog Without Its Tick
    [Tags]    R7    Q10
    Watchdog Without Its Tick Keeps The Block In Reset

Watchdog Reboot Clears Wdsel
    [Tags]    Q10
    Watchdog Reboot Of The Machine Clears Wdsel

Done And The Other Core
    [Tags]    R1    Q2
    Done Is Set When The Block Can Be Used

Two Cores Use The Aliases
    [Tags]    R1
    Both Cores Use The Aliases

Pads Reset Keeps Isolation
    [Tags]    Q8
    Write    ${PADS_BASE}    0x10    0x1b8
    Pulse    ${PADS_BIT}
    Should Read    ${PADS_BASE}    0x10    0x116
    Write    ${PADS_BASE}    0x10    0xb8
    Pulse    ${PADS_BIT}
    Should Read    ${PADS_BASE}    0x10    0x16

Isolation Can Be Written In Reset
    # The bootrom isolates all pads this way. Nothing else can be written
    [Tags]    R6    Q8
    Hold    ${PADS_BIT}
    Write    ${PADS_BASE}    0x2010    0x138
    Should Read    ${PADS_BASE}    0x10    0x116
    Release    ${PADS_BIT}
    Should Read    ${PADS_BASE}    0x10    0x116
    Hold    ${PADS_BIT}
    Write    ${PADS_BASE}    0x3010    0x100
    Should Read    ${PADS_BASE}    0x10    0x16
    Release    ${PADS_BIT}
    Should Read    ${PADS_BASE}    0x10    0x16

I2c Is Reset In A Transfer
    [Documentation]    The device has got the bytes. The next START begins a new transfer with an address of a cell
    [Tags]    R5
    Execute Command    machine LoadPlatformDescriptionFromString "eeprom: I2C.I2CEEPROM @ i2c1 0x50"
    FOR    ${command}    IN    0x10    0xab
        Write    0x40098000    0x04    0x50
        Write    0x40098000    0x6c    1
        Write    0x40098000    0x10    ${command}
        Execute Command    emulation RunFor "0.002"
    END
    Pulse    5
    Should Read    0x40098000    0x6c    0
    Should Read    0x40098000    0x70    6
    Should Read    0x40098000    0x04    0x55
    Write    0x40098000    0x04    0x50
    Write    0x40098000    0x6c    1
    Write    0x40098000    0x10    0x10
    Write    0x40098000    0x10    0x700
    Execute Command    emulation RunFor "0.002"
    Should Read    0x40098000    0x10    0x8ab

Neighbour Does Not Reach A Pio In Reset
    [Documentation]    PIO0 enables state machine 0 of PIO1 and sets its flag 2, without and with PIO1 in reset
    [Tags]    Q13
    Use The Next Pio
    Should Read    0x50300000    0x00    1
    Should Read    0x50300000    0x30    4
    Pulse    ${PIO0_BIT}
    Pulse    12
    Hold    12
    Use The Next Pio
    Release    12
    Should Read    0x50300000    0x00    0
    Should Read    0x50300000    0x30    0
    # And it works again
    Use The Next Pio
    Should Read    0x50300000    0x00    1
    Should Read    0x50300000    0x30    4

Qspi Blocks
    # Assumed like IO_BANK0 and PADS_BANK0 (Q8, Q9): tests/hardware/resets_questions never resets the QSPI blocks
    Execute Command    sysbus.sio BootselPressed true
    Write    0x4003001c    0    5
    Pulse    7
    Should Read    0x4003001c    0    0x1f
    ${level}=    Execute Command    sysbus.gpio_qspi GetGpioState 3
    Should Be Equal As Strings    ${level.strip()}    False
    # ISO = 0 is kept, the rest gets the reset value of SS [SDK pads_qspi.h]
    Write    0x40040018    0    0x34
    Pulse    10
    Should Read    0x40040018    0    0x5a
