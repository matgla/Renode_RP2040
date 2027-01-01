*** Settings ***

Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***

${UARTDR}           0x40034000
${UARTFR}           0x40034018
${UARTIBRD}         0x40034024
${UARTFBRD}         0x40034028
${UARTLCR_H}        0x4003402C
${UARTCR}           0x40034030
${UARTDMACR}        0x40034048
${RXFE}             0x10

${CH1_READ_ADDR}    0x50000040
${CH1_WRITE_ADDR}   0x50000044
${CH1_COUNT}        0x50000048
${CH1_CTRL_TRIG}    0x5000004C
# EN, 8-bit transfers, increment the write address, CHAIN_TO = 1, TREQ_SEL = 21 (UART0 RX)
${CTRL_UART_RX}     0x000A8821
${BUSY}             0x01000000

${DESTINATION}      0x20011000
${BUFFER}           0x20012000

${UART0}            0x40034000
${UART1}            0x40038000
${NVIC_ISPR}        0xE000E200
${DMA}              0x50000000

*** Keywords ***

Prepare UART
    Execute Command    include @${CURDIR}/uart_unit_tests.resc
    Execute Command    sysbus.cpu0 IsHalted true
    Execute Command    sysbus.cpu1 IsHalted true
    Execute Command    sysbus WriteDoubleWord ${UARTIBRD} 6
    Execute Command    sysbus WriteDoubleWord ${UARTFBRD} 33
    # 8 bits, FIFO enabled
    Execute Command    sysbus WriteDoubleWord ${UARTLCR_H} 0x70
    # UARTEN | TXE | RXE
    Execute Command    sysbus WriteDoubleWord ${UARTCR} 0x301
    FOR    ${i}    IN RANGE    2
        ${address}=        Evaluate    hex(${DESTINATION} + 4 * ${i})
        Execute Command    sysbus WriteDoubleWord ${address} 0
    END

Receive
    [Arguments]    @{characters}
    FOR    ${character}    IN    @{characters}
        Execute Command    sysbus.uart0 WriteChar ${character}
    END

Start Receive Channel
    [Arguments]    ${count}
    Execute Command    sysbus WriteDoubleWord ${CH1_READ_ADDR} ${UARTDR}
    Execute Command    sysbus WriteDoubleWord ${CH1_WRITE_ADDR} ${DESTINATION}
    Execute Command    sysbus WriteDoubleWord ${CH1_COUNT} ${count}
    Execute Command    sysbus WriteDoubleWord ${CH1_CTRL_TRIG} ${CTRL_UART_RX}

Enable Receive Requests
    Execute Command    sysbus WriteDoubleWord ${UARTDMACR} 1

Wait
    Execute Command    emulation RunFor "0.005"

Memory Should Be
    [Arguments]    ${expected}
    ${value}=    Execute Command    sysbus ReadDoubleWord ${DESTINATION}
    Should Be Equal As Integers    ${value.strip()}    ${expected}

Channel Should Be Busy
    [Arguments]    ${expected}
    ${value}=    Execute Command    sysbus ReadDoubleWord ${CH1_CTRL_TRIG}
    ${busy}=     Evaluate    (int(${value.strip()}) & ${BUSY}) != 0
    Should Be Equal    ${busy}    ${expected}

Data Should Be
    [Arguments]    ${expected}
    ${value}=    Execute Command    sysbus ReadDoubleWord ${UARTDR}
    Should Be Equal As Integers    ${value.strip()}    ${expected}

Receive FIFO Should Be Empty
    ${value}=    Execute Command    sysbus ReadDoubleWord ${UARTFR}
    ${empty}=    Evaluate    int(${value.strip()}) & ${RXFE}
    Should Be Equal As Integers    ${empty}    ${RXFE}

Write To Data Should Keep Received Characters
    [Arguments]    ${write}
    Prepare UART
    Create Terminal Tester    sysbus.uart0
    Receive    0x31    0x32
    Execute Command    sysbus ${write} ${UARTDR} 0x41
    Execute Command    sysbus ${write} ${UARTDR} 0x42
    Wait For Prompt On Uart    AB    timeout=1
    Data Should Be    0x31
    Data Should Be    0x32
    Receive FIFO Should Be Empty

Enable Receive Interrupt
    # UARTCR: UARTEN, TXE, RXE, UARTIMSC: RXIM
    Execute Command    sysbus WriteDoubleWord ${${UART0} + 0x30} 0x301
    Execute Command    sysbus WriteDoubleWord ${${UART0} + 0x38} 0x10

Receive Interrupt Should Be
    [Arguments]    ${expected}
    ${masked}=    Execute Command    sysbus ReadDoubleWord ${${UART0} + 0x40}
    Should Be Equal As Integers    ${masked.strip()}    ${expected}

*** Test Cases ***

Byte Write To Data Keeps Received Characters
    Write To Data Should Keep Received Characters    WriteByte

Halfword Write To Data Keeps Received Characters
    Write To Data Should Keep Received Characters    WriteWord

Word Write To Data Keeps Received Characters
    Write To Data Should Keep Received Characters    WriteDoubleWord

Narrow Reads Take One Character
    Prepare UART
    Receive    0x31    0x32
    ${value}=    Execute Command    sysbus ReadByte ${UARTDR}
    Should Be Equal As Integers    ${value.strip()}    0x31
    ${value}=    Execute Command    sysbus ReadWord ${UARTDR}
    Should Be Equal As Integers    ${value.strip()}    0x32
    Receive FIFO Should Be Empty

Narrow Write Is Copied To The Whole Register
    [Documentation]    RP2040 datasheet, 2.1.4: a narrow write is replicated and the register takes all 32 bits.
    Prepare UART
    Execute Command    sysbus WriteByte ${UARTIBRD} 0x12
    ${value}=    Execute Command    sysbus ReadDoubleWord ${UARTIBRD}
    Should Be Equal As Integers    ${value.strip()}    0x1212

Narrow Write At Any Offset Of Data Sends The Character
    [Documentation]    The two lowest address bits don't matter, measured on a Pico H.
    Prepare UART
    Create Terminal Tester    sysbus.uart0
    Execute Command    sysbus WriteByte 0x40034001 0x41
    Execute Command    sysbus WriteByte 0x40034003 0x42
    Execute Command    sysbus WriteWord 0x40034002 0x43
    Wait For Prompt On Uart    ABC    timeout=1

Receive DMA Transfers Characters That Arrive Later
    Prepare UART
    Enable Receive Requests
    Start Receive Channel    4
    Receive    0x31    0x32    0x33    0x34
    Wait
    Memory Should Be    0x34333231
    Channel Should Be Busy    ${False}

Receive DMA Transfers Characters That Already Wait
    Prepare UART
    Enable Receive Requests
    Receive    0x31    0x32    0x33    0x34
    Wait
    Start Receive Channel    4
    Wait
    Memory Should Be    0x34333231
    Channel Should Be Busy    ${False}
    Receive FIFO Should Be Empty

Receive DMA Starts When Requests Are Enabled Last
    Prepare UART
    Receive    0x31
    Start Receive Channel    1
    Wait
    Channel Should Be Busy    ${True}
    Enable Receive Requests
    Wait
    Memory Should Be    0x31
    Channel Should Be Busy    ${False}

Receive DMA Waits For Missing Characters
    [Documentation]    Characters that waited for a long time don't leave extra requests behind.
    Prepare UART
    Enable Receive Requests
    Receive    0x31    0x32
    Wait
    Start Receive Channel    4
    Wait
    Memory Should Be    0x3231
    Channel Should Be Busy    ${True}
    Receive    0x33    0x34
    Wait
    Memory Should Be    0x34333231
    Channel Should Be Busy    ${False}

Receive DMA Leaves Characters After The Last Transfer
    Prepare UART
    Enable Receive Requests
    Receive    0x31    0x32    0x33
    Start Receive Channel    2
    Wait
    Memory Should Be    0x3231
    Channel Should Be Busy    ${False}
    Data Should Be    0x33
    Receive FIFO Should Be Empty

Receive Interrupt Works Again After Reset
    Prepare UART
    Enable Receive Interrupt
    Execute Command    sysbus.uart0 WriteChar 0x61
    Receive Interrupt Should Be    0x10

    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    ${mask}=    Execute Command    sysbus ReadDoubleWord ${${UART0} + 0x38}
    Should Be Equal As Integers    ${mask.strip()}    0
    # The firmware writes the same values as before the reset
    Enable Receive Interrupt
    Receive Interrupt Should Be    0
    Execute Command    sysbus.uart0 WriteChar 0x62
    Receive Interrupt Should Be    0x10

Registers Have Datasheet Values After Reset
    Prepare UART
    # UARTLCR_H, UARTCR, UARTIFLS, UARTIMSC, UARTDMACR
    FOR    ${offset}    ${reset}    IN    0x2c  0    0x30  0x300    0x34  0x12    0x38  0    0x48  0
        ${address}=    Evaluate    ${UART0} + ${offset}
        Execute Command    sysbus WriteDoubleWord ${address} 0x1
        Execute Command    machine Reset
        Execute Command    sysbus.resets ReleaseAll
        ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
        Should Be Equal As Integers    ${value.strip()}    ${reset}
    END

Uart1 Has Its Own Interrupt
    Prepare UART
    Execute Command    sysbus WriteDoubleWord ${${UART1} + 0x30} 0x301
    Execute Command    sysbus WriteDoubleWord ${${UART1} + 0x38} 0x10
    ${line}=    Execute Command    sysbus.uart1 IRQ
    Should Contain    ${line}    GPIO: unset
    Execute Command    sysbus.uart1 WriteChar 0x61
    ${line}=    Execute Command    sysbus.uart1 IRQ
    Should Contain    ${line}    GPIO: set
    # UART1_IRQ is 21, UART0_IRQ is 20
    ${pending}=    Execute Command    sysbus ReadDoubleWord ${NVIC_ISPR} cpu0
    Should Be Equal As Integers    ${pending.strip()}    0x200000
    ${line}=    Execute Command    sysbus.uart0 IRQ
    Should Contain    ${line}    GPIO: unset

Uart1 Requests Dma
    Prepare UART
    Create Terminal Tester    sysbus.uart1    timeout=1    defaultPauseEmulation=true
    # 115200 baud from 125 MHz, UARTLCR_H: 8 bits and FIFOs, UARTDMACR: both directions
    Execute Command    sysbus WriteDoubleWord ${${UART1} + 0x24} 67
    Execute Command    sysbus WriteDoubleWord ${${UART1} + 0x28} 52
    Execute Command    sysbus WriteDoubleWord ${${UART1} + 0x2c} 0x70
    Execute Command    sysbus WriteDoubleWord ${${UART1} + 0x30} 0x301
    Execute Command    sysbus WriteDoubleWord ${${UART1} + 0x48} 0x3
    # Channel 0: "DMA\n" to the UART, INCR_READ, TREQ_SEL 22, CHAIN_TO itself, EN
    Execute Command    sysbus WriteDoubleWord ${BUFFER} 0x0a414d44
    Execute Command    sysbus WriteDoubleWord ${${DMA} + 0x00} ${BUFFER}
    Execute Command    sysbus WriteDoubleWord ${${DMA} + 0x04} ${UART1}
    Execute Command    sysbus WriteDoubleWord ${${DMA} + 0x08} 4
    Execute Command    sysbus WriteDoubleWord ${${DMA} + 0x0c} ${{(22 << 15) + 0x11}}
    Wait For Line On Uart    DMA
    # Channel 1: 2 characters from the UART, INCR_WRITE, TREQ_SEL 23, CHAIN_TO itself, EN
    Execute Command    sysbus WriteDoubleWord ${${DMA} + 0x40} ${UART1}
    Execute Command    sysbus WriteDoubleWord ${${DMA} + 0x44} ${${BUFFER} + 0x100}
    Execute Command    sysbus WriteDoubleWord ${${DMA} + 0x48} 2
    Execute Command    sysbus WriteDoubleWord ${${DMA} + 0x4c} ${{(23 << 15) + (1 << 11) + 0x21}}
    Execute Command    sysbus.uart1 WriteChar 0x68
    Execute Command    sysbus.uart1 WriteChar 0x69
    Execute Command    emulation RunFor "0.001"
    ${value}=    Execute Command    sysbus ReadDoubleWord ${${BUFFER} + 0x100}
    Should Be Equal As Integers    ${value.strip()}    0x6968
