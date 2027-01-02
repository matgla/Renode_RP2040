*** Settings ***
Resource        resets_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Released
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            resets_rp2040_unit_tests.resc
${RESETS_BASE}      0x4000c000
${ALL_BITS}         0x01ffffff
${ALWAYS_DONE}      0x00100000
${XOSC_BASE}        0x40024000
${CLOCKS_BASE}      0x40008000
${REF_CTRL}         0x30
${ADC_CTRL}         0x60
${WATCHDOG_BASE}    0x40058000
${PSM_BASE}         0x40010000
${PSM_WDSEL_OF_SDK}  0x0001fff3
${ADC_BASE}         0x4004c000
${DMA_BASE}         0x50000000
${DMA_BIT}          2
${IO_BASE}          0x40014000
${IO_BIT}           5
${PADS_BASE}        0x4001c000
${PADS_BIT}         8
${PLL_BASE}         0x40028000
${PLL_BIT}          12
${PWM_BASE}         0x40050000
${PWM_BIT}          14
${SPI0_BASE}        0x4003c000
${SPI0_BIT}         16
${TIMER}            timer
${TIMER_BASE}       0x40054000
${TIMER_BIT}        21
${UART0_BASE}       0x40034000
${UART0_BIT}        22
${SIO_BASE}         0xd0000000
${PIO0_BASE}        0x50200000
${PIO0_TXF0}        0x50200010
${PIO0_BIT}         10
${IO_IRQ}           13
${I2C0_BASE}        0x40044000

# The model has no SCHMITT, DRIVE and IE after a reset
${PAD_RESET}        0x56
${IO_INTR}          0xf0
${IO_INTE}          0x100
${SIO_OUT}          0x10
${SIO_OUT_SET}      0x14
${SIO_OE}           0x20
${SIO_OE_SET}       0x24
${SIO_OE_CLR}       0x28
${PWM_INTR}         0xa4
${PWM_INTE}         0xa8
${PWM_IRQ}          IRQ
${TIMER_INTR}       0x34
${TIMER_INTE}       0x38
# EN, words, increment of the write address, CHAIN_TO = 0, TREQ of timer 0
${DMA_TIMER_CTRL}   0x1d8029
# The same with a fixed write address
${DMA_FIXED_CTRL}   0x1d8009
# EN, bytes, TREQ 20, UART0 TX
${DMA_UART_CTRL}    0xa0001
${DMA_BUSY}         0x01000000
${DMA_TIMER0}       0x420

# Bit of RESET, a register, a value, and the value of the register after a reset
@{BLOCKS}
...    0    0x4004c010    0x1000    0x0
...    2    0x50000000    0x20000000    0x0
...    3    0x40044004    0x33    0x55
...    4    0x40048004    0x33    0x55
...    5    0x4001401c    0x5    0x1f
...    10    0x502000c8    0x20000    0x10000
...    11    0x503000c8    0x20000    0x10000
...    12    0x40028008    0x64    0x0
...    13    0x4002c008    0x64    0x0
...    14    0x40050010    0x1234    0xffff
...    16    0x4003c010    0x2    0x0
...    17    0x40040010    0x2    0x0
...    21    0x40054038    0x1    0x0
...    22    0x40034028    0x5    0x0
...    23    0x40038028    0x5    0x0

*** Keywords ***
Start Ticks
    # 1 MHz for the timer and the watchdog
    Write    ${WATCHDOG_BASE}    0x2c    0x20c

Stop Ticks
    Write    ${WATCHDOG_BASE}    0x2c    0

I2c Device Is Open
    # The address of a cell and its value, without STOP
    Execute Command    machine LoadPlatformDescriptionFromString "eeprom: I2C.I2CEEPROM @ i2c0 0x50"
    Start I2c
    Write    ${I2C0_BASE}    0x10    0x10
    Write    ${I2C0_BASE}    0x10    0xab
    Execute Command    emulation RunFor "0.002"

Start I2c
    Write    ${I2C0_BASE}    0x04    0x50
    Write    ${I2C0_BASE}    0x6c    1

Eeprom Should Have
    [Arguments]    ${cell}    ${expected}
    Write    ${I2C0_BASE}    0x10    ${cell}
    # Repeated START, read, STOP
    Write    ${I2C0_BASE}    0x10    0x700
    Execute Command    emulation RunFor "0.002"
    ${value}=    Read    ${I2C0_BASE}    0x10
    ${value}=    Evaluate    int("${value}", 0) & 0xff
    Should Be Equal As Integers    ${value}    ${expected}    cell ${cell}

Start Core In Sram
    [Documentation]    Writes r1 to r0, counts r4 down and writes r3 to r2
    [Arguments]    ${r0}    ${r1}    ${r2}    ${r3}    ${r4}
    Execute Command    sysbus WriteDoubleWord 0x20000000 0x3c016001
    Execute Command    sysbus WriteDoubleWord 0x20000004 0x6013d1fd
    Execute Command    sysbus WriteDoubleWord 0x20000008 0xe7fe
    Execute Command    sysbus.cpu0 PerformanceInMips 125
    Execute Command    sysbus.cpu0 PC 0x20000000
    Execute Command    sysbus.cpu0 SP 0x20040000
    Execute Command    sysbus.cpu0 SetRegister 0 ${r0}
    Execute Command    sysbus.cpu0 SetRegister 1 ${r1}
    Execute Command    sysbus.cpu0 SetRegister 2 ${r2}
    Execute Command    sysbus.cpu0 SetRegister 3 ${r3}
    Execute Command    sysbus.cpu0 SetRegister 4 ${r4}
    Execute Command    sysbus.cpu0 IsHalted false

Start Pio On Gpio3
    # set pindirs, 1; set pins, 1; jmp 2
    Write    ${IO_BASE}    0x1c    6
    Write    ${PIO0_BASE}    0x48    0xe081
    Write    ${PIO0_BASE}    0x4c    0xe001
    Write    ${PIO0_BASE}    0x50    0x0002
    Write    ${PIO0_BASE}    0xdc    0x04000060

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

Done Of Rtc Waits For Clk Rtc
    [Documentation]    Assumed from the blocks above and from rtc_init of the SDK, RP2350 has no RTC
    Done Waits For The Clock    15    0x6c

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

Qspi Blocks
    [Tags]    R3    R4
    # The BOOTSEL button holds CSn low
    Execute Command    sysbus.gpio_qspi OnGPIO 1 false
    Write    0x4001800c    0    5
    Pulse    6
    Should Read    0x4001800c    0    0x1f
    ${level}=    Execute Command    sysbus.gpio_qspi GetGpioState 1
    Should Be Equal As Strings    ${level.strip()}    False
    Write    0x40020018    0    0x34
    Pulse    9
    # Reset value of SS [SDK pads_qspi.h]
    Should Read    0x40020018    0    0x5a

Pio Is Reset While It Drives A Pin
    [Tags]    R5    Q12
    Start Pio On Gpio3
    Write    ${PIO0_BASE}    0x12c    0x100
    Write    ${PIO0_BASE}    0x34    1
    Write    ${PIO0_BASE}    0x00    1
    Run For    0.0001
    Pin Should Be    3    True
    Line Should Be    pio0 IRQ0    True
    Pulse    10
    Line Should Be    pio0 IRQ0    False
    Pin Should Be    3    False
    Run For    0.0001
    Should Read    ${PIO0_BASE}    0    0
    Should Read    ${PIO0_BASE}    0x48    0
    Should Read    ${PIO0_BASE}    0x134    0
    Line Should Be    pio0 IRQ0    False
    Pin Should Be    3    False
    # The same program works again
    Start Pio On Gpio3
    Write    ${PIO0_BASE}    0x00    1
    Run For    0.0001
    Pin Should Be    3    True

Pio Does Its Work Before The Reset
    [Documentation]    A core starts the PIO and resets it 8 us later, in the same quantum. The pin was high in between
    [Tags]    R5
    Execute Command    emulation SetGlobalQuantum "0.0001"
    Start Pio On Gpio3
    Write    ${IO_BASE}    0xf0    0xffffffff
    Start Core In Sram    ${PIO0_BASE}    1    0x4000e000    0x400    500
    Run For    0.0003
    Resets Should Be    ${RESET}    0x400
    Pin Should Be    3    False
    ${raw}=    Read    ${IO_BASE}    0xf0
    ${edges}=    Evaluate    int("${raw}", 0) >> 14 & 3
    Should Be Equal As Integers    ${edges}    3    edges of GPIO3

Pio Blocks Are Reset By Both Cores
    [Documentation]    Blocks that read pins of each other, with a DMA. No lock may be waited for forever
    [Tags]    R5
    Execute Command    include @${CURDIR}/resets_pio_cores.py
    Execute Command    emulation SetGlobalQuantum "0.00001"
    Execute Command    resets_pio_cores
    Run For    0.03
    ${result}=    Execute Command    resets_pio_result
    Should Contain    ${result}    enough True close True
    Execute Command    sysbus.cpu0 IsHalted true
    Execute Command    sysbus.cpu1 IsHalted true
    Pulse    10
    Start Pio On Gpio3
    Write    ${PIO0_BASE}    0x00    1
    Run For    0.0001
    Pin Should Be    3    True

I2c Is Reset In A Transfer
    [Documentation]    The device has got the bytes. The next START begins a new transfer with an address of a cell
    [Tags]    R5
    I2c Device Is Open
    Write    ${I2C0_BASE}    0x30    0x10
    Line Should Be    i2c0 IRQ    True
    Pulse    3
    Line Should Be    i2c0 IRQ    False
    Should Read    ${I2C0_BASE}    0x6c    0
    Should Read    ${I2C0_BASE}    0x34    0
    Should Read    ${I2C0_BASE}    0x04    0x55
    Should Read    ${I2C0_BASE}    0x10    0
    Start I2c
    Eeprom Should Have    0x10    0xab
    Eeprom Should Have    0x11    0xff

I2c Is Reset After A Read Without Stop
    [Tags]    R5
    I2c Device Is Open
    Write    ${I2C0_BASE}    0x10    0x500
    Execute Command    emulation RunFor "0.002"
    Should Read    ${I2C0_BASE}    0x78    1
    Pulse    3
    Should Read    ${I2C0_BASE}    0x78    0
    # Command bits of the last write
    Should Read    ${I2C0_BASE}    0x10    0
    Start I2c
    Eeprom Should Have    0x10    0xab

I2c Keeps Its Pins And Devices
    [Documentation]    Functions belong to IO_BANK0
    [Tags]    R5
    Write    ${IO_BASE}    0x24    3
    Write    ${IO_BASE}    0x2c    3
    I2c Device Is Open
    Pulse    3
    Should Read    ${IO_BASE}    0x24    3
    Should Read    ${IO_BASE}    0x2c    3
    Start I2c
    Eeprom Should Have    0x10    0xab
