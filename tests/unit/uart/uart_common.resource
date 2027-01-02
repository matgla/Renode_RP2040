*** Variables ***

# Registers, offsets are the same on both chips
${UARTDR}           0x00
${UARTRSR}          0x04
${UARTFR}           0x18
${UARTIBRD}         0x24
${UARTFBRD}         0x28
${UARTLCR_H}        0x2c
${UARTCR}           0x30
${UARTIFLS}         0x34
${UARTIMSC}         0x38
${UARTRIS}          0x3c
${UARTMIS}          0x40
${UARTICR}          0x44
${UARTDMACR}        0x48

# FR
${BUSY}             0x08
${RXFE}             0x10
${TXFF}             0x20
${RXFF}             0x40
${TXFE}             0x80

# RIS, MIS, IMSC, ICR
${RXI}              0x10
${TXI}              0x20
${RTI}              0x40
${OEI}              0x400

# LCR_H: 8N1 with and without the FIFOs
${FIFO}             0x70
${NO_FIFO}          0x60

# CR: UARTEN | TXE | RXE, and LBE
${ENABLED}          0x301
${LOOPBACK}         0x381

# clk_peri is the crystal: 4 * 12 MHz / (64 * 6 + 33) = 115107 baud, a character of 8N1 lasts 86.9 us
${XOSC_ENABLE}      0xfabaa0
${DIVINT}           6
${DIVFRAC}          33
${EXPECTED_BAUD}    115107

${DMA}              0x50000000
${DESTINATION}      0x20011000
${BUFFER}           0x20012000

*** Keywords ***

# Shared helpers and test bodies for the UART suites. The chip-specific .robot file defines ${SETUP}, ${UART0},
# ${UART1}, ${IRQ0}, ${IRQ1}, ${DREQ0_TX}, ${DREQ1_TX}, ${CLOCKS_BASE}, ${XOSC_BASE}, ${GPIO_BASE}, ${PADS_BASE}, ${DMA_INCR_WRITE},
# ${DMA_CHAIN_TO}, ${DMA_TREQ} and ${DMA_BUSY}.
# [HW Qn] is an answer of tests/hardware/uart_questions, measured on RP2350. RP2040 is assumed to be the same.

Prepare UART
    Execute Command    include @${CURDIR}/${SETUP}
    Prepare Clock
    Configure UART    ${UART0}

Prepare Clock
    # The crystal and clk_peri from it
    Write    ${XOSC_BASE}    0    ${XOSC_ENABLE}
    Write    ${CLOCKS_BASE}    0x48    0x880

Configure UART
    [Arguments]    ${uart}    ${lcr}=${FIFO}    ${cr}=${ENABLED}
    Write    ${uart}    ${UARTIBRD}    ${DIVINT}
    Write    ${uart}    ${UARTFBRD}    ${DIVFRAC}
    Write    ${uart}    ${UARTLCR_H}    ${lcr}
    Write    ${uart}    ${UARTCR}    ${cr}

Write
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Read
    [Arguments]    ${base}    ${offset}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    RETURN    ${value.strip()}

Write UART
    [Arguments]    ${offset}    ${value}
    Write    ${UART0}    ${offset}    ${value}

UART Should Be
    [Arguments]    ${offset}    ${expected}    ${message}=${EMPTY}
    ${value}=    Read    ${UART0}    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}    ${message}

Bits Should Be
    [Arguments]    ${offset}    ${mask}    ${expected}    ${message}=${EMPTY}
    ${value}=    Read    ${UART0}    ${offset}
    ${bits}=    Evaluate    int("${value}", 0) & int("${mask}", 0)
    Should Be Equal As Integers    ${bits}    ${expected}    ${message}

Receive
    [Arguments]    @{characters}
    FOR    ${character}    IN    @{characters}
        Execute Command    sysbus.uart0 WriteChar ${character}
    END

Receive Slowly
    [Documentation]    Every character has its own time on the line.
    [Arguments]    ${count}    ${first}=0
    FOR    ${i}    IN RANGE    ${count}
        ${character}=    Evaluate    ${first} + ${i}
        Execute Command    sysbus.uart0 WriteChar ${character}
        Run For    0.0001
    END

Send
    [Arguments]    ${count}    ${first}=0
    FOR    ${i}    IN RANGE    ${count}
        ${character}=    Evaluate    ${first} + ${i}
        Write UART    ${UARTDR}    ${character}
    END

Drain
    [Documentation]    Reads DR until RXFE is set, returns the list of values.
    @{values}=    Create List
    FOR    ${i}    IN RANGE    50
        ${flags}=    Read    ${UART0}    ${UARTFR}
        ${empty}=    Evaluate    int("${flags}", 0) & ${RXFE}
        IF    ${empty}    BREAK
        ${value}=    Read    ${UART0}    ${UARTDR}
        ${value}=    Convert To Integer    ${value}
        Append To List    ${values}    ${value}
    END
    RETURN    ${values}

Should Drain
    [Arguments]    @{expected}
    ${values}=    Drain
    ${expected}=    Evaluate    [int(str(v), 0) for v in $expected]
    Should Be Equal    ${values}    ${expected}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

Run For Paused
    [Documentation]    RunFor fails while a terminal tester keeps the emulation started.
    [Arguments]    ${seconds}
    Execute Command    machine Pause
    Execute Command    emulation RunFor "${seconds}"

Wait
    Run For    0.005

Nvic Pending Bit Should Be
    [Arguments]    ${core}    ${irq}    ${expected}
    ${address}=    Evaluate    hex(0xe000e200 + 4 * (int(${irq}) // 32))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address} sysbus.cpu${core}
    ${bit}=    Evaluate    (int("${value.strip()}", 0) >> (int(${irq}) % 32)) & 1
    Should Be Equal As Integers    ${bit}    ${expected}    IRQ ${irq} on core ${core}

Select UART Pins
    # GPIO0 TX, GPIO1 RX, GPIO2 CTS, GPIO3 RTS, and the same of UART1 on GPIO4-7
    [Arguments]    ${count}=4
    FOR    ${pin}    IN RANGE    ${count}
        ${offset}=    Evaluate    hex(8 * ${pin} + 4)
        ${pad}=    Evaluate    hex(4 * ${pin} + 4)
        # As gpio_set_function: input enabled, no isolation on RP2350
        Write    ${PADS_BASE}    ${pad}    0x56
        Write    ${GPIO_BASE}    ${offset}    2
    END

Pin Should Be
    [Arguments]    ${pin}    ${expected}
    ${state}=    Execute Command    sysbus.gpio GetGpioState ${pin}
    Should Be Equal    ${state.strip()}    ${expected}    pin ${pin}

# --- DMA ---

Start Channel
    [Documentation]    Bytes. Even channels read memory and write to the UART, odd ones the other way.
    [Arguments]    ${channel}    ${read}    ${write}    ${count}    ${dreq}
    ${base}=    Evaluate    hex(${DMA} + 0x40 * ${channel})
    ${increment}=    Evaluate    ${DMA_INCR_WRITE} if ${channel} % 2 else 4
    ${ctrl}=    Evaluate    hex(1 | 1 << ${increment} | ${channel} << ${DMA_CHAIN_TO} | ${dreq} << ${DMA_TREQ})
    Write    ${base}    0x0    ${read}
    Write    ${base}    0x4    ${write}
    Write    ${base}    0x8    ${count}
    Write    ${base}    0xc    ${ctrl}

Start Receive Channel
    [Arguments]    ${count}
    Execute Command    sysbus WriteDoubleWord ${DESTINATION} 0
    Execute Command    sysbus WriteDoubleWord ${${DESTINATION} + 4} 0
    Start Channel    1    ${UART0}    ${DESTINATION}    ${count}    ${${DREQ0_TX} + 1}

Transfers Left
    [Arguments]    ${channel}
    ${offset}=    Evaluate    hex(0x40 * ${channel} + 8)
    ${value}=    Read    ${DMA}    ${offset}
    ${value}=    Convert To Integer    ${value}
    RETURN    ${value}

Transfers Left Should Be
    [Arguments]    ${channel}    ${expected}
    ${value}=    Transfers Left    ${channel}
    Should Be Equal As Integers    ${value}    ${expected}    transfers left

Memory Should Be
    [Arguments]    ${expected}
    ${value}=    Execute Command    sysbus ReadDoubleWord ${DESTINATION}
    Should Be Equal As Integers    ${value.strip()}    ${expected}

Channel Should Be Busy
    [Arguments]    ${expected}
    ${value}=    Read    ${DMA}    0x4c
    ${busy}=     Evaluate    bool(int("${value}", 0) >> ${DMA_BUSY} & 1)
    Should Be Equal    ${busy}    ${expected}

# --- Test bodies ---

Write To Data Should Keep Received Characters
    [Arguments]    ${write}
    Create Terminal Tester    sysbus.uart0
    Receive    0x31    0x32
    Execute Command    sysbus ${write} ${UART0} 0x41
    Execute Command    sysbus ${write} ${UART0} 0x42
    Wait For Prompt On Uart    AB    timeout=1
    Should Drain    0x31    0x32

Narrow Reads Take One Character
    Receive    0x31    0x32
    Run For    0.001
    ${value}=    Execute Command    sysbus ReadByte ${UART0}
    Should Be Equal As Integers    ${value.strip()}    0x31
    ${value}=    Execute Command    sysbus ReadWord ${UART0}
    Should Be Equal As Integers    ${value.strip()}    0x32
    Bits Should Be    ${UARTFR}    ${RXFE}    ${RXFE}

Narrow Write Is Copied To The Whole Register
    [Documentation]    RP2040 datasheet, 2.1.4: a narrow write is replicated and the register takes all 32 bits.
    Execute Command    sysbus WriteByte ${${UART0} + ${UARTIBRD}} 0x12
    UART Should Be    ${UARTIBRD}    0x1212

Narrow Write At Any Offset Of Data Sends The Character
    [Documentation]    The two lowest address bits don't matter, measured on a Pico H.
    Create Terminal Tester    sysbus.uart0
    Execute Command    sysbus WriteByte ${${UART0} + 1} 0x41
    Execute Command    sysbus WriteByte ${${UART0} + 3} 0x42
    Execute Command    sysbus WriteWord ${${UART0} + 2} 0x43
    Wait For Prompt On Uart    ABC    timeout=1

Receive DMA Transfers Characters That Arrive Later
    Write UART    ${UARTDMACR}    1
    Start Receive Channel    4
    Receive    0x31    0x32    0x33    0x34
    Wait
    Memory Should Be    0x34333231
    Channel Should Be Busy    ${False}

Receive DMA Transfers Characters That Already Wait
    [Documentation]    [HW Q17] also with RXDMAE set long before the channel is started.
    Write UART    ${UARTDMACR}    1
    Receive    0x31    0x32    0x33    0x34
    Wait
    Start Receive Channel    4
    Wait
    Memory Should Be    0x34333231
    Channel Should Be Busy    ${False}
    Bits Should Be    ${UARTFR}    ${RXFE}    ${RXFE}

Receive DMA Starts When Requests Are Enabled Last
    [Documentation]    [HW Q17]
    Receive    0x31
    Start Receive Channel    1
    Wait
    Channel Should Be Busy    ${True}
    Write UART    ${UARTDMACR}    1
    Wait
    Memory Should Be    0x31
    Channel Should Be Busy    ${False}

Receive DMA Waits For Missing Characters
    [Documentation]    Characters that waited for a long time don't leave extra requests behind.
    Write UART    ${UARTDMACR}    1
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
    Write UART    ${UARTDMACR}    1
    Receive    0x31    0x32    0x33
    Start Receive Channel    2
    Wait
    Memory Should Be    0x3231
    Channel Should Be Busy    ${False}
    Should Drain    0x33

Receive Interrupt Works Again After Reset
    [Documentation]    Without the FIFO one character is enough, [HW Q5].
    Configure UART    ${UART0}    ${NO_FIFO}
    Write UART    ${UARTIMSC}    ${RXI}
    Receive    0x61
    Run For    0.0001
    UART Should Be    ${UARTMIS}    ${RXI}
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    UART Should Be    ${UARTIMSC}    0
    # The firmware writes the same values as before the reset
    Prepare Clock
    Configure UART    ${UART0}    ${NO_FIFO}
    Write UART    ${UARTIMSC}    ${RXI}
    UART Should Be    ${UARTMIS}    0
    Receive    0x62
    Run For    0.0001
    UART Should Be    ${UARTMIS}    ${RXI}

Registers Have Datasheet Values After Reset
    FOR    ${offset}    ${reset}    IN
    ...    ${UARTFBRD}    0    ${UARTLCR_H}    0    ${UARTCR}    0x300    ${UARTIFLS}    0x12    ${UARTIMSC}    0    ${UARTDMACR}    0
        Write UART    ${offset}    0x1
        Execute Command    machine Reset
        Execute Command    sysbus.resets ReleaseAll
        UART Should Be    ${offset}    ${reset}    register ${offset}
    END

Uart1 Has Its Own Interrupt
    Configure UART    ${UART1}    ${NO_FIFO}
    Write    ${UART1}    ${UARTIMSC}    ${RXI}
    Nvic Pending Bit Should Be    0    ${IRQ1}    0
    Execute Command    sysbus.uart1 WriteChar 0x61
    Run For    0.0001
    Nvic Pending Bit Should Be    0    ${IRQ1}    1
    Nvic Pending Bit Should Be    0    ${IRQ0}    0

Uart1 Requests Dma
    Create Terminal Tester    sysbus.uart1    timeout=1    defaultPauseEmulation=true
    Configure UART    ${UART1}
    Write    ${UART1}    ${UARTDMACR}    3
    # "DMA\n"
    Execute Command    sysbus WriteDoubleWord ${BUFFER} 0x0a414d44
    Start Channel    0    ${BUFFER}    ${UART1}    4    ${DREQ1_TX}
    Wait For Line On Uart    DMA
    Execute Command    sysbus WriteDoubleWord ${DESTINATION} 0
    Start Channel    1    ${UART1}    ${DESTINATION}    2    ${${DREQ1_TX} + 1}
    Execute Command    sysbus.uart1 WriteChar 0x68
    Execute Command    sysbus.uart1 WriteChar 0x69
    Run For    0.001
    Memory Should Be    0x6968

Aliases Of Data Take A Character
    [Documentation]    [HW Q8] An alias reads DR and writes the result back, so one character is taken and one is sent.
    Create Terminal Tester    sysbus.uart0
    FOR    ${alias}    ${sent}    IN    0x1000    D    0x2000    E    0x3000    @
        # 0x41 waits. XOR, SET and CLEAR with 0x05, 0x04 and 0x01
        ${value}=    Set Variable    ${{ {"0x1000": 0x05, "0x2000": 0x04, "0x3000": 0x01}[$alias] }}
        Receive    0x41    0x42
        Run For Paused    0.001
        Write UART    ${alias}    ${value}
        Wait For Prompt On Uart    ${sent}    timeout=1    pauseEmulation=true
        Should Drain    0x42
    END
    Receive    0x41    0x42
    Run For Paused    0.001
    UART Should Be    0x2000    0x41
    Should Drain    0x42

Characters Are Lost While Receive Is Disabled
    [Documentation]    [HW Q11]
    FOR    ${cr}    IN    0x300    0x101
        Write UART    ${UARTCR}    ${cr}
        Receive    0x41
        Run For    0.0002
        Write UART    ${UARTCR}    ${ENABLED}
        Bits Should Be    ${UARTFR}    ${RXFE}    ${RXFE}    CR ${cr}
    END

Received Characters Are Kept While The Uart Is Disabled
    [Documentation]    [HW Q10]
    Receive    0x41    0x42    0x43
    Run For    0.001
    Write UART    ${UARTCR}    0x300
    Run For    0.001
    Write UART    ${UARTCR}    ${ENABLED}
    Should Drain    0x41    0x42    0x43

Empty Data Register Reads Zero
    [Documentation]    [HW] The last character is not repeated.
    UART Should Be    ${UARTDR}    0
    Receive    0x5a
    Run For    0.0001
    UART Should Be    ${UARTDR}    0x5a
    UART Should Be    ${UARTDR}    0

# --- Expected behaviour, each was a bug once ---
# Un is the number of the bug in plans/generalization/PLAN_uart.txt

Baud Rate Comes From The Peripheral Clock
    [Documentation]    U1 [DS, HW Q3]
    ${baud}=    Execute Command    sysbus.uart0 BaudRate
    Should Be Equal As Integers    ${baud.strip()}    ${EXPECTED_BAUD}

Busy Lasts One Character
    [Documentation]    U2 [HW Q1, Q3] BUSY from the write to the end of the stop bit, 86.9 us.
    Write UART    ${UARTDR}    0x55
    # The character is in the shift register at once
    Bits Should Be    ${UARTFR}    0x88    0x88    after the write
    Run For    0.00008
    Bits Should Be    ${UARTFR}    0x88    0x88    after 80 us
    Run For    0.00002
    Bits Should Be    ${UARTFR}    0x88    0x80    after 100 us

Transmit FIFO Has 32 Places
    [Documentation]    U2 [HW Q2] One more character is in the shift register.
    Send    32
    Bits Should Be    ${UARTFR}    ${TXFF}    0    32 characters
    Send    1
    Bits Should Be    ${UARTFR}    ${TXFF}    ${TXFF}    33 characters

Receive FIFO Has 32 Places
    [Documentation]    U3 [DS, HW Q7]
    Receive Slowly    1
    Bits Should Be    ${UARTFR}    ${RXFF}    0    1 character
    Receive Slowly    30
    Bits Should Be    ${UARTFR}    ${RXFF}    0    31 characters
    Receive Slowly    1
    Bits Should Be    ${UARTFR}    ${RXFF}    ${RXFF}    32 characters

Receive Interrupt Follows The Level
    [Documentation]    U3 [HW Q5] The reserved levels never interrupt.
    FOR    ${select}    ${level}    IN    0    4    1    8    2    16    3    24    4    28
        ${ifls}=    Evaluate    ${select} << 3
        Write UART    ${UARTIFLS}    ${ifls}
        Receive Slowly    ${{int($level) - 1}}
        Bits Should Be    ${UARTRIS}    ${RXI}    0    RXIFLSEL ${select}, below the trigger
        Receive Slowly    1
        Bits Should Be    ${UARTRIS}    ${RXI}    ${RXI}    RXIFLSEL ${select}, at the trigger
        # Reading below the trigger clears it
        ${value}=    Read    ${UART0}    ${UARTDR}
        Bits Should Be    ${UARTRIS}    ${RXI}    0    RXIFLSEL ${select}, 1 read
        Drain
    END

Overrun Loses The New Character
    [Documentation]    U4 [HW Q7] RSR and RIS show it at once. OE is in DR of the next stored character.
    Receive Slowly    32
    Bits Should Be    ${UARTRIS}    ${OEI}    0    32 characters
    Receive Slowly    1    0x40
    ${values}=    Drain
    ${expected}=    Evaluate    list(range(32))
    Should Be Equal    ${values}    ${expected}
    Bits Should Be    ${UARTRIS}    ${OEI}    ${OEI}
    UART Should Be    ${UARTRSR}    0x8
    Receive Slowly    2    0x5a
    Should Drain    0x85a    0x5b
    UART Should Be    ${UARTRSR}    0x8
    Write UART    ${UARTRSR}    0
    UART Should Be    ${UARTRSR}    0

Receive Timeout Comes After 32 Bits
    [Documentation]    U5 [HW Q6] 278 us after the character. RTIM enables the timeout: without it RTRIS stays 0.
    Receive    0x41
    Run For    0.001
    Bits Should Be    ${UARTRIS}    ${RTI}    0    RTIM = 0
    Write UART    ${UARTIMSC}    ${RTI}
    Run For    0.00025
    Bits Should Be    ${UARTRIS}    ${RTI}    0    after 250 us
    Run For    0.00006
    Bits Should Be    ${UARTRIS}    ${RTI}    ${RTI}    after 310 us
    # It comes again after ICR as long as a character waits
    Write UART    ${UARTICR}    ${RTI}
    Bits Should Be    ${UARTRIS}    ${RTI}    0    after ICR
    Run For    0.00031
    Bits Should Be    ${UARTRIS}    ${RTI}    ${RTI}    310 us after ICR
    UART Should Be    ${UARTDR}    0x41
    Bits Should Be    ${UARTRIS}    ${RTI}    0    FIFO empty

No Interrupt Is Set After Reset
    [Documentation]    U6 [HW]
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    UART Should Be    ${UARTRIS}    0

Enabling The Uart Sets No Interrupt
    [Documentation]    U6 [HW Q4]
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Prepare Clock
    # RIS may be wrong after the reset, that is another test
    Write UART    ${UARTICR}    0x7ff
    Write UART    ${UARTLCR_H}    ${FIFO}
    Write UART    ${UARTCR}    ${ENABLED}
    UART Should Be    ${UARTRIS}    0

Transmit Interrupt Comes At The Trigger
    [Documentation]    U6 [HW Q4] 33 characters, one is in the shift register. 16 are left after 16 characters, 1.39 ms.
    Write UART    ${UARTICR}    0x7ff
    Send    33
    Bits Should Be    ${UARTRIS}    ${TXI}    0    32 in the FIFO
    Run For    0.0013
    Bits Should Be    ${UARTRIS}    ${TXI}    0    after 1.3 ms
    Run For    0.0002
    Bits Should Be    ${UARTRIS}    ${TXI}    ${TXI}    after 1.5 ms
    Write UART    ${UARTICR}    ${TXI}
    Run For    0.003
    Bits Should Be    ${UARTRIS}    ${TXI}    0    FIFO empty after ICR
    Send    1
    Run For    0.0002
    Bits Should Be    ${UARTRIS}    ${TXI}    0    1 character

Receive Interrupt Is Cleared Above The Trigger
    [Documentation]    U7 [HW Q5] The next character does not set it, crossing the trigger again does.
    Receive Slowly    16
    Write UART    ${UARTICR}    ${RXI}
    Bits Should Be    ${UARTRIS}    ${RXI}    0    after ICR
    Receive Slowly    1
    Bits Should Be    ${UARTRIS}    ${RXI}    0    17 characters
    ${value}=    Read    ${UART0}    ${UARTDR}
    ${value}=    Read    ${UART0}    ${UARTDR}
    Receive Slowly    1
    Bits Should Be    ${UARTRIS}    ${RXI}    ${RXI}    from 15 to 16

Transmit DMA Keeps The Time Of The Line
    [Documentation]    U8 [HW Q17] After 40 ms 461 characters have left the FIFO and 32 wait in it.
    Write UART    ${UARTDMACR}    2
    Start Channel    0    ${BUFFER}    ${UART0}    1000    ${DREQ0_TX}
    Run For    0.04
    ${left}=    Transfers Left    0
    Should Be True    505 <= ${left} <= 509    transfers left ${left}, not 507

Loopback Receives The Character
    [Documentation]    U9 [HW Q14]
    Write UART    ${UARTCR}    ${LOOPBACK}
    Write UART    ${UARTDR}    0x55
    Run For    0.0001
    Should Drain    0x55

Short Words Lose The Upper Bits
    [Documentation]    U10 [HW]
    FOR    ${lcr}    ${expected}    IN    0x10    0x1f    0x30    0x3f    0x50    0x7f    0x70    0xff
        Write UART    ${UARTLCR_H}    ${lcr}
        Receive    0xff
        Run For    0.0001
        UART Should Be    ${UARTDR}    ${expected}    LCR_H ${lcr}
    END

Integer Divisor Is Zero After Reset
    [Documentation]    U12 [DS, HW]
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    UART Should Be    ${UARTIBRD}    0

Integer Divisor Waits For Line Control
    [Documentation]    U13 [HW Q9] 4 * 12 MHz / (64 * 100 + 33) = 7461
    Write UART    ${UARTIBRD}    100
    UART Should Be    ${UARTIBRD}    100
    ${baud}=    Execute Command    sysbus.uart0 BaudRate
    Should Be Equal As Integers    ${baud.strip()}    ${EXPECTED_BAUD}    without LCR_H
    Write UART    ${UARTLCR_H}    ${FIFO}
    ${baud}=    Execute Command    sysbus.uart0 BaudRate
    Should Be Equal As Integers    ${baud.strip()}    7461    after LCR_H

Fractional Divisor Works At Once
    [Documentation]    U13 [HW Q9] Not as in the datasheet. 4 * 12 MHz / (64 * 6) = 125000
    Write UART    ${UARTFBRD}    0
    ${baud}=    Execute Command    sysbus.uart0 BaudRate
    Should Be Equal As Integers    ${baud.strip()}    125000

Interrupts Reach Both Cores
    [Documentation]    U15 [DS]
    FOR    ${name}    ${uart}    ${irq}    IN    uart0    ${UART0}    ${IRQ0}    uart1    ${UART1}    ${IRQ1}
        Configure UART    ${uart}    ${NO_FIFO}
        Write    ${uart}    ${UARTIMSC}    ${RXI}
        Execute Command    sysbus.${name} WriteChar 0x61
        Run For    0.0001
        Nvic Pending Bit Should Be    0    ${irq}    1
        Nvic Pending Bit Should Be    1    ${irq}    1
    END

Transmit Pin Is High On An Idle Line
    [Documentation]    U16 [HW Q15] Also with UARTEN = 0.
    Select UART Pins
    Pin Should Be    0    True
    Write UART    ${UARTCR}    0x300
    Pin Should Be    0    True

Request To Send Pin Follows Control
    [Documentation]    U17 [HW Q15] CR.RTS = 1 makes the pin low.
    Select UART Pins
    Pin Should Be    3    True
    Write UART    ${UARTCR}    0xb01
    Pin Should Be    3    False

Modem Flags Are Set After Reset
    [Documentation]    U19 [HW] CTS, DSR, DCD and RI are 1, the inputs without a pin are low.
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    UART Should Be    ${UARTFR}    0x197

Characters Wait While Transmit Is Disabled
    [Documentation]    U20 [HW Q1, Q10, Q18] 32 places, the other two are lost.
    Create Terminal Tester    sysbus.uart0
    FOR    ${cr}    IN    0x300    0x201
        Write UART    ${UARTCR}    ${cr}
        Send    34    0x40
        Run For Paused    0.005
        # BUSY, TXFF, TXFE
        Bits Should Be    ${UARTFR}    0xa8    0x28    CR ${cr}
        Write UART    ${UARTCR}    ${ENABLED}
        # "!" comes right after the 32nd character
        Run For Paused    0.005
        Send    1    0x21
        Wait For Prompt On Uart    @ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_!    timeout=1    pauseEmulation=true
        Run For Paused    0.0002
    END

Disabling The FIFO Flushes It
    [Documentation]    U21 [HW Q10]
    Receive    0x41    0x42    0x43
    Run For    0.001
    Write UART    ${UARTLCR_H}    ${NO_FIFO}
    Bits Should Be    ${UARTFR}    ${RXFE}    ${RXFE}    FEN = 0
    Write UART    ${UARTLCR_H}    ${FIFO}
    Bits Should Be    ${UARTFR}    ${RXFE}    ${RXFE}    FEN = 1

Transmit DMA Needs Enabled Transmitter
    [Documentation]    U22 [HW Q17] Nothing is moved with UARTEN = 0 or TXE = 0, also with an empty FIFO.
    Write UART    ${UARTDMACR}    2
    FOR    ${cr}    IN    0x300    0x201
        Write UART    ${UARTCR}    ${cr}
        Start Channel    0    ${BUFFER}    ${UART0}    4    ${DREQ0_TX}
        Wait
        Transfers Left Should Be    0    4
        Write UART    ${UARTCR}    ${ENABLED}
        Wait
        Transfers Left Should Be    0    0
    END

Receive DMA Needs Enabled Uart
    [Documentation]    U22 [HW Q17]
    Receive    0x31    0x32    0x33    0x34
    Run For    0.001
    Write UART    ${UARTCR}    0x300
    Write UART    ${UARTDMACR}    1
    Start Receive Channel    4
    Wait
    Transfers Left Should Be    1    4

# --- Errors, pins and details found in the review of the model ---

Receive Timeout Interrupts The Core Without Polling
    [Documentation]    U5 [HW Q6] No register is read before the interrupt.
    Write UART    ${UARTIMSC}    ${RTI}
    Receive    0x41
    Run For    0.002
    Nvic Pending Bit Should Be    0    ${IRQ0}    1

Framing Error Comes With Its Character
    [Documentation]    U11 [HW Q12, Q13] FERIS at once, RSR with the read of DR.
    Execute Command    sysbus.uart0 WriteFrame 0x41 true false
    Run For    0.0002
    UART Should Be    ${UARTRSR}    0
    Bits Should Be    ${UARTRIS}    0x780    0x80
    UART Should Be    ${UARTDR}    0x141
    UART Should Be    ${UARTRSR}    0x1

Parity Error Comes With Its Character
    [Documentation]    U11 [HW Q12, Q13]
    Execute Command    sysbus.uart0 WriteFrame 0x41 false true
    Run For    0.0002
    Bits Should Be    ${UARTRIS}    0x780    0x100
    UART Should Be    ${UARTDR}    0x241
    UART Should Be    ${UARTRSR}    0x2

Break Comes As One Character
    [Documentation]    U11 [HW Q12]
    Execute Command    sysbus.uart0 SendBreakToReceiver
    Run For    0.0002
    Bits Should Be    ${UARTRIS}    0x780    0x280
    UART Should Be    ${UARTDR}    0x500
    UART Should Be    ${UARTRSR}    0x5
    # Odd parity, PE too
    Write UART    ${UARTLCR_H}    0x72
    Execute Command    sysbus.uart0 SendBreakToReceiver
    Run For    0.0002
    UART Should Be    ${UARTDR}    0x700

Write Of The Level Sets The Transmit Interrupt
    [Documentation]    U6 [HW Q4] 10 characters in the FIFO, the trigger goes from 8 to 16.
    Write UART    ${UARTIFLS}    0x11
    Send    11
    Bits Should Be    ${UARTRIS}    ${TXI}    0
    Write UART    ${UARTIFLS}    0x12
    Bits Should Be    ${UARTRIS}    ${TXI}    ${TXI}

Write Of The Level Sets The Receive Interrupt
    [Documentation]    U3 [HW Q5] 5 characters, the trigger goes from 16 to 4 and back.
    Receive Slowly    5
    Write UART    ${UARTIFLS}    0x02
    Bits Should Be    ${UARTRIS}    ${RXI}    ${RXI}
    Write UART    ${UARTIFLS}    0x12
    Bits Should Be    ${UARTRIS}    ${RXI}    0

Transmit Interrupt Without The FIFO After One Character
    [Documentation]    U6 [HW Q4]
    Configure UART    ${UART0}    ${NO_FIFO}
    Write UART    ${UARTICR}    0x7ff
    Send    1
    Run For    0.0002
    Bits Should Be    ${UARTRIS}    ${TXI}    ${TXI}

Transmit Interrupt Without The FIFO After Two Characters
    [Documentation]    U6 [HW Q4]
    Configure UART    ${UART0}    ${NO_FIFO}
    Write UART    ${UARTICR}    0x7ff
    Send    2
    Run For    0.0003
    Bits Should Be    ${UARTRIS}    ${TXI}    ${TXI}

Disabling The FIFO Empties The Transmit FIFO
    [Documentation]    U21 [HW Q10]
    Write UART    ${UARTCR}    0x201
    Send    5
    Write UART    ${UARTLCR_H}    ${NO_FIFO}
    Bits Should Be    ${UARTFR}    ${TXFE}    ${TXFE}

CTS Released Starts The Waiting Character
    [Documentation]    U17 [HW Q16]
    Select UART Pins
    Execute Command    sysbus.gpio OnGPIO 2 true
    Write UART    ${UARTCR}    0x8301
    Send    1
    Run For    0.001
    Bits Should Be    ${UARTFR}    0x88    0x08    CTS high
    Execute Command    sysbus.gpio OnGPIO 2 false
    Run For    0.001
    Bits Should Be    ${UARTFR}    0x88    0x80    CTS low

CTS Pin Is In FR
    [Documentation]    U17 [HW Q16] A high pin reads 0. Every change sets CTSRIS.
    Select UART Pins
    Bits Should Be    ${UARTFR}    0x1    1
    FOR    ${level}    ${flag}    IN    true    0    false    1
        Write UART    ${UARTICR}    0x7ff
        Execute Command    sysbus.gpio OnGPIO 2 ${level}
        Bits Should Be    ${UARTFR}    0x1    ${flag}
        UART Should Be    ${UARTRIS}    0x2
    END

Transmit DMA Keeps The Time With A Long Quantum
    [Documentation]    U8 100 us, longer than a character.
    Execute Command    emulation SetGlobalQuantum "0.0001"
    Transmit DMA Keeps The Time Of The Line

Transmit DMA Keeps The Time With A Short Quantum
    [Documentation]    U8 1 us.
    Execute Command    emulation SetGlobalQuantum "0.000001"
    Transmit DMA Keeps The Time Of The Line

Pasted Line Overruns Without Reader
    [Documentation]    U4 WriteChar of 100 characters at once, nobody reads.
    FOR    ${i}    IN RANGE    100
        Receive    ${i}
    END
    Run For    0.01
    Bits Should Be    ${UARTRIS}    ${OEI}    ${OEI}
    ${v}=    Drain
    ${e}=    Evaluate    list(range(32))
    Should Be Equal    ${v}    ${e}

DMAONERR Continues After ICR
    [Documentation]    U22 [HW Q17]
    Write UART    ${UARTDMACR}    5
    Execute Command    sysbus.uart0 WriteFrame 0x31 true false
    Receive    0x32    0x33
    Run For    0.001
    Start Receive Channel    3
    Wait
    Transfers Left Should Be    1    3
    Write UART    ${UARTICR}    0x7ff
    Wait
    Transfers Left Should Be    1    0

Receive DMA Starts With UARTEN
    [Documentation]    U22 [HW Q17]
    Receive    0x31    0x32    0x33    0x34
    Run For    0.001
    Write UART    ${UARTCR}    0x300
    Write UART    ${UARTDMACR}    1
    Start Receive Channel    4
    Wait
    Write UART    ${UARTCR}    ${ENABLED}
    Wait
    Transfers Left Should Be    1    0

ICR Before The Timeout Does Not Restart It
    [Documentation]    U5 [HW Q6]
    Write UART    ${UARTIMSC}    ${RTI}
    Receive    0x41
    Run For    0.0002
    Write UART    ${UARTICR}    ${RTI}
    Run For    0.00012
    Bits Should Be    ${UARTRIS}    ${RTI}    ${RTI}

Loopback Connects RTS To CTS
    [Documentation]    U9 [HW Q14] Also DTR to DSR, OUT1 to DCD and OUT2 to RI.
    # DTR, RTS, OUT1, OUT2 in CR and the modem bits of FR
    FOR    ${cr}    ${flags}    IN    0    0    0x400    0x2    0x800    0x1    0x1000    0x4    0x2000    0x100
        ${value}=    Evaluate    hex(${LOOPBACK} | ${cr})
        Write UART    ${UARTCR}    ${value}
        Bits Should Be    ${UARTFR}    0x107    ${flags}    CR ${value}
    END

Busy Lasts As Long As BRK
    [Documentation]    U17 [HW Q15]
    Write UART    ${UARTLCR_H}    0x71
    Run For    0.001
    Bits Should Be    ${UARTFR}    0x8    0x8
    Write UART    ${UARTLCR_H}    ${FIFO}
    Bits Should Be    ${UARTFR}    0x8    0

BRK Pulls The Pin Low
    [Documentation]    U17 [HW Q15] No effect with UARTEN = 0.
    Select UART Pins
    Write UART    ${UARTLCR_H}    0x71
    Pin Should Be    0    False
    Write UART    ${UARTLCR_H}    ${FIFO}
    Pin Should Be    0    True
    Write UART    ${UARTCR}    0x300
    Write UART    ${UARTLCR_H}    0x71
    Pin Should Be    0    True

Loopback DMA 256 Characters
    [Documentation]    U9 The DMA in both directions.
    Write UART    ${UARTCR}    ${LOOPBACK}
    Write UART    ${UARTDMACR}    3
    FOR    ${i}    IN RANGE    64
        ${w}=    Evaluate    hex(sum(((4*${i}+k)&0xff)<<(8*k) for k in range(4)))
        Execute Command    sysbus WriteDoubleWord ${${BUFFER}+4*${i}} ${w}
    END
    Start Channel    1    ${UART0}    ${DESTINATION}    256    ${${DREQ0_TX} + 1}
    Start Channel    0    ${BUFFER}    ${UART0}    256    ${DREQ0_TX}
    Run For    0.03
    Transfers Left Should Be    1    0
    FOR    ${i}    IN RANGE    64
        ${w}=    Evaluate    sum(((4*${i}+k)&0xff)<<(8*k) for k in range(4))
        ${v}=    Execute Command    sysbus ReadDoubleWord ${${DESTINATION}+4*${i}}
        Should Be Equal As Integers    ${v.strip()}    ${w}
    END

Receive Works After Reset In A Character
    Send    3
    Run For    0.00004
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Prepare Clock
    Configure UART    ${UART0}
    Bits Should Be    ${UARTFR}    0x98    0x90
    Receive    0x42
    Run For    0.0002
    UART Should Be    ${UARTDR}    0x42

BRK Waits For The End Of The Character
    [Documentation]    U17 [HW Q15] Then the second character waits until one bit after the break.
    Select UART Pins
    Send    2    0x55
    Write UART    ${UARTLCR_H}    0x71
    Pin Should Be    0    False    # start bit
    Run For    0.00008
    Pin Should Be    0    True    # stop bit
    Run For    0.00002
    Pin Should Be    0    False
    Bits Should Be    ${UARTFR}    0x88    0x8    in the break
    Write UART    ${UARTLCR_H}    ${FIFO}
    Pin Should Be    0    True
    Run For    0.00009
    Bits Should Be    ${UARTFR}    0x88    0x88    a character takes 86.9 us and the gap 8.7 us
    Run For    0.00002
    Bits Should Be    ${UARTFR}    0x88    0x80    sent

Write Of RSR Keeps The Interrupt
    [Documentation]    U4 [HW Q7] RSR is cleared, OERIS stays until ICR.
    Receive Slowly    33
    UART Should Be    ${UARTRSR}    0x8
    Write UART    ${UARTRSR}    0
    UART Should Be    ${UARTRSR}    0
    Bits Should Be    ${UARTRIS}    ${OEI}    ${OEI}
    Write UART    ${UARTICR}    ${OEI}
    Bits Should Be    ${UARTRIS}    ${OEI}    0

# --- Limits of the FIFOs, formats and changes in a transfer ---

Receive Trigger Should Be
    [Arguments]    ${select}    ${trigger}    ${lcr}=${FIFO}
    Configure UART    ${UART0}    ${lcr}
    Write UART    ${UARTIFLS}    ${${select} * 8}
    Receive Slowly    ${${trigger} - 1}
    Bits Should Be    ${UARTRIS}    ${RXI}    0    below ${trigger}
    Receive Slowly    1
    Bits Should Be    ${UARTRIS}    ${RXI}    ${RXI}    at ${trigger}
    Drain

Receive Trigger Of Every Level
    [Documentation]    U4 [HW Q4]
    Receive Trigger Should Be    0    4
    Receive Trigger Should Be    1    8
    Receive Trigger Should Be    2    16
    Receive Trigger Should Be    3    24
    Receive Trigger Should Be    4    28
    Receive Trigger Should Be    2    1    ${NO_FIFO}

Transmit Trigger Of Every Level
    [Documentation]    U4 [HW Q4] One more character is in the shift register.
    FOR    ${select}    ${trigger}    IN    0    4    1    8    2    16    3    24    4    28
        Write UART    ${UARTIFLS}    ${select}
        # A disabled transmitter keeps them
        Write UART    ${UARTCR}    0x201
        Send    ${${trigger} + 2}
        Write UART    ${UARTICR}    0x7ff
        Write UART    ${UARTCR}    ${ENABLED}
        Bits Should Be    ${UARTRIS}    ${TXI}    0    above ${trigger}
        Run For    0.0001
        Bits Should Be    ${UARTRIS}    ${TXI}    ${TXI}    at ${trigger}
        Run For    0.003
    END

Character Time Of Every Format
    [Documentation]    U2 [HW Q3] 1 + 5-8 bits + parity + 1-2 stop bits. BUSY just before and after the end.
    FOR    ${lcr}    IN    0x10    0x30    0x50    0x70    0x12    0x76    0x78    0x1a    0x7e
        ${end}=    Evaluate    (1 + 5 + (${lcr} >> 5 & 3) + (${lcr} >> 1 & 1) + 1 + (${lcr} >> 3 & 1)) * 417 / 48e6
        ${before}=    Evaluate    f"{${end} - 2e-6:.9f}"
        Write UART    ${UARTLCR_H}    ${lcr}
        Write UART    ${UARTDR}    0x55
        Run For    ${before}
        Bits Should Be    ${UARTFR}    ${BUSY}    ${BUSY}    LCR_H ${lcr}
        Run For    0.000004
        Bits Should Be    ${UARTFR}    ${BUSY}    0    LCR_H ${lcr}
    END

Waiting Characters Survive A Disabled Uart
    [Documentation]    U14 [HW Q9] UARTEN and TXE only stop the line, the character in the shift register is finished.
    FOR    ${off}    IN    0x300    0x201
        Send    3
        Write UART    ${UARTCR}    ${off}
        Run For    0.001
        Bits Should Be    ${UARTFR}    0x88    0x08    CR ${off}
        Write UART    ${UARTCR}    ${ENABLED}
        Run For    0.0001
        Bits Should Be    ${UARTFR}    0x88    0x88    the last one is sent
        Run For    0.0002
        Bits Should Be    ${UARTFR}    0x88    0x80
    END

Transfer Waits For The Peripheral Clock
    [Documentation]    U3 clk_peri is stopped with characters in the FIFO and started again.
    Send    3
    Write    ${CLOCKS_BASE}    0x48    0
    Run For    0.01
    Bits Should Be    ${UARTFR}    0x88    0x08    stopped
    Write    ${CLOCKS_BASE}    0x48    0x880
    Run For    0.0005
    Bits Should Be    ${UARTFR}    0x88    0x80    sent

Pasted Line Arrives Completely With A Reader
    [Documentation]    U4 WriteChar of 100 characters at once, read every 20 characters.
    FOR    ${i}    IN RANGE    100
        Receive    ${i}
    END
    @{all}=    Create List
    FOR    ${i}    IN RANGE    6
        Run For    0.0017
        ${part}=    Drain
        @{all}=    Combine Lists    ${all}    ${part}
    END
    ${expected}=    Evaluate    list(range(100))
    Should Be Equal    ${all}    ${expected}
    Bits Should Be    ${UARTRIS}    ${OEI}    0

# --- Pins ---

Connect UARTs
    [Documentation]    UART0 on GPIO0-3, UART1 on GPIO4-7, TX to RX and RTS to CTS in both directions.
    [Arguments]    ${lcr}=${FIFO}    ${cr0}=${ENABLED}    ${cr1}=${ENABLED}
    Execute Command    machine LoadPlatformDescriptionFromString "gpio: { 0 -> gpio@5; 4 -> gpio@1; 3 -> gpio@6; 7 -> gpio@2 }"
    Configure UART    ${UART0}    ${lcr}    ${cr0}
    Configure UART    ${UART1}    ${lcr}    ${cr1}
    Select UART Pins    8

Fill Buffer
    FOR    ${i}    IN RANGE    64
        ${w}=    Evaluate    hex(sum(((4*${i}+k)&0xff)<<(8*k) for k in range(4)))
        Execute Command    sysbus WriteDoubleWord ${${BUFFER}+4*${i}} ${w}
    END

Buffer Should Be At
    [Arguments]    ${address}
    FOR    ${i}    IN RANGE    64
        ${w}=    Evaluate    sum(((4*${i}+k)&0xff)<<(8*k) for k in range(4))
        ${v}=    Execute Command    sysbus ReadDoubleWord ${${address}+4*${i}}
        Should Be Equal As Integers    ${v.strip()}    ${w}
    END

Connected UARTs Exchange 256 Characters
    [Documentation]    U17 Both directions at once by the DMA.
    Connect UARTs
    Fill Buffer
    Write    ${UART0}    ${UARTDMACR}    3
    Write    ${UART1}    ${UARTDMACR}    3
    Start Channel    1    ${UART1}    ${DESTINATION}    256    ${${DREQ1_TX} + 1}
    Start Channel    3    ${UART0}    ${${DESTINATION} + 0x400}    256    ${${DREQ0_TX} + 1}
    Start Channel    0    ${BUFFER}    ${UART0}    256    ${DREQ0_TX}
    Start Channel    2    ${BUFFER}    ${UART1}    256    ${DREQ1_TX}
    Run For    0.0235
    Transfers Left Should Be    1    0
    Transfers Left Should Be    3    0
    Buffer Should Be At    ${DESTINATION}
    Buffer Should Be At    ${${DESTINATION} + 0x400}
    Bits Should Be    ${UARTRIS}    0x780    0    no errors

Connected UARTs Exchange 256 Characters With A Long Quantum
    Execute Command    emulation SetGlobalQuantum "0.0001"
    Connected UARTs Exchange 256 Characters

Every Format Passes The Pins
    [Documentation]    U17 WLEN 5-8, no, odd, even and both stick parities, 1 and 2 stop bits.
    Connect UARTs
    FOR    ${word}    IN RANGE    4
        FOR    ${format}    IN    0    0x8    0x2    0x6    0x82    0x86    0xe
            ${lcr}=    Evaluate    hex(0x10 | ${word} << 5 | ${format})
            Write    ${UART0}    ${UARTLCR_H}    ${lcr}
            Write    ${UART1}    ${UARTLCR_H}    ${lcr}
            FOR    ${character}    IN    0xa5    0x5b    0x00    0xff
                Write    ${UART1}    ${UARTDR}    ${character}
            END
            Run For    0.0006
            ${expected}=    Evaluate    [c & (32 << ${word}) - 1 for c in (0xa5, 0x5b, 0x00, 0xff)]
            Should Drain    @{expected}
        END
    END

Character Comes In The Last Stop Bit
    [Documentation]    [HW Q3] 9.5 bits after the start, 10.5 with two stop bits.
    Connect UARTs
    FOR    ${lcr}    ${before}    ${after}    IN    0x70    0.000080    0.000005    0x78    0.000089    0.000005
        Write    ${UART0}    ${UARTLCR_H}    ${lcr}
        Write    ${UART1}    ${UARTLCR_H}    ${lcr}
        Write    ${UART1}    ${UARTDR}    0x00
        Run For    ${before}
        Bits Should Be    ${UARTFR}    ${RXFE}    ${RXFE}    LCR_H ${lcr}
        Run For    ${after}
        Bits Should Be    ${UARTFR}    ${RXFE}    0    LCR_H ${lcr}
        Drain
        Run For    0.0001
    END

Different Formats Give Errors
    [Documentation]    U12 [HW Q12] PE with the other parity, FE when a data bit is in the place of the stop bit.
    Connect UARTs
    Write    ${UART0}    ${UARTLCR_H}    0x72
    Write    ${UART1}    ${UARTLCR_H}    0x76
    Write    ${UART1}    ${UARTDR}    0xa5
    Run For    0.0002
    UART Should Be    ${UARTDR}    0x2a5
    Write    ${UART0}    ${UARTLCR_H}    0x50
    Write    ${UART1}    ${UARTLCR_H}    0x70
    Write    ${UART1}    ${UARTDR}    0x25
    Run For    0.0002
    UART Should Be    ${UARTDR}    0x125
    Bits Should Be    ${UARTRIS}    0x780    0x180

Break Passes The Pins
    [Documentation]    U12 [HW Q12] One character, then a normal one.
    Connect UARTs
    Write    ${UART1}    ${UARTLCR_H}    0x71
    Run For    0.001
    Should Drain    0x500
    Write    ${UART1}    ${UARTLCR_H}    ${FIFO}
    Write    ${UART1}    ${UARTDR}    0x42
    Run For    0.0002
    Should Drain    0x42

Low Line From Outside
    [Documentation]    [HW Q12] 9.3 bits give 0, 10.5 bits a break. Less than a half of the start bit gives nothing.
    Select UART Pins
    Execute Command    sysbus.gpio OnGPIO 1 true
    Run For    0.001
    FOR    ${seconds}    ${expected}    IN    0.000003    ${None}    0.000081    0x0    0.000091    0x500
        Execute Command    sysbus.gpio OnGPIO 1 false
        Run For    ${seconds}
        Execute Command    sysbus.gpio OnGPIO 1 true
        Run For    0.0002
        @{values}=    Create List
        IF    $expected is not None    Append To List    ${values}    ${expected}
        Should Drain    @{values}
    END

Selected Receive Pin Is No Break
    [Documentation]    D7 A pin that nobody drives is low.
    Run For    0.001
    Select UART Pins
    Run For    0.001
    Bits Should Be    ${UARTFR}    ${RXFE}    ${RXFE}
    UART Should Be    ${UARTRIS}    0

Receiver Changed In A Character
    [Documentation]    U14 [HW Q9] The state at the start bit decides.
    Connect UARTs
    FOR    ${first}    ${second}    ${character}    ${expected}    IN
    ...    0x101    0x301    0xff    ${None}
    ...    0x300    0x301    0xff    ${None}
    ...    0x301    0x101    0x5a    0x5a
        Write UART    ${UARTCR}    ${first}
        Write    ${UART1}    ${UARTDR}    ${character}
        Run For    0.00004
        Write UART    ${UARTCR}    ${second}
        Run For    0.0002
        @{values}=    Create List
        IF    $expected is not None    Append To List    ${values}    ${expected}
        Should Drain    @{values}
    END

Loopback Disconnects The Receive Pin
    [Documentation]    U9 [HW Q14] TX still changes its pin.
    Connect UARTs    cr0=${LOOPBACK}
    Write    ${UART1}    ${UARTDR}    0x11
    Write    ${UART0}    ${UARTDR}    0x22
    Run For    0.0002
    Should Drain    0x22
    ${received}=    Read    ${UART1}    ${UARTDR}
    Should Be Equal As Integers    ${received}    0x22

Characters From The Pin And From WriteChar
    [Documentation]    D3 Both are received.
    Connect UARTs
    Write    ${UART1}    ${UARTDR}    0x11
    Receive    0x22
    Run For    0.0002
    ${values}=    Drain
    Sort List    ${values}
    ${expected}=    Evaluate    [0x11, 0x22]
    Should Be Equal    ${values}    ${expected}

Transmit Pin Latches Edges For The Pin Interrupt
    [Documentation]    D6 Nobody watches the pin, its edges are in INTR.
    Select UART Pins
    Write    ${GPIO_BASE}    ${GPIO_INTR0}    0xc
    Write UART    ${UARTDR}    0x55
    Run For    0.0002
    ${value}=    Read    ${GPIO_BASE}    ${GPIO_INTR0}
    ${edges}=    Evaluate    int("${value}", 0) & 0xc
    Should Be Equal As Integers    ${edges}    0xc
    Pin Should Be    0    True

RTSEN Follows The Receive FIFO
    [Documentation]    U17 [HW Q16] High from RXIFLSEL on, CR.RTS has no effect. Levels 5-7 never stop.
    Select UART Pins
    FOR    ${select}    ${trigger}    IN    0    4    1    8    2    16    3    24    4    28
        Write UART    ${UARTIFLS}    ${${select} * 8}
        Write UART    ${UARTCR}    0x4b01
        Receive Slowly    ${${trigger} - 1}
        Pin Should Be    3    False
        Receive Slowly    1
        Pin Should Be    3    True
        Read    ${UART0}    ${UARTDR}
        Pin Should Be    3    False
        Drain
    END
    Write UART    ${UARTIFLS}    0x28
    Receive Slowly    32
    Pin Should Be    3    False

RTSEN Without The FIFO
    [Documentation]    [HW Q16] The level is 1.
    Configure UART    ${UART0}    ${NO_FIFO}    0x4301
    Select UART Pins
    Pin Should Be    3    False
    Receive Slowly    1
    Pin Should Be    3    True

Read 256 Characters Slowly
    [Documentation]    UART1 sends by the DMA, UART0 is read every 3 ms, the time of 34 characters.
    Fill Buffer
    Write    ${UART1}    ${UARTDMACR}    2
    Start Channel    2    ${BUFFER}    ${UART1}    256    ${DREQ1_TX}
    @{all}=    Create List
    FOR    ${i}    IN RANGE    17
        Run For    0.003
        ${part}=    Drain
        @{all}=    Combine Lists    ${all}    ${part}
    END
    RETURN    ${all}

Flow Control Prevents An Overrun
    [Documentation]    U17 RTSEN of the receiver and CTSEN of the transmitter.
    Connect UARTs    cr0=0x4301    cr1=0x8301
    ${all}=    Read 256 Characters Slowly
    ${expected}=    Evaluate    list(range(256))
    Should Be Equal    ${all}    ${expected}
    Bits Should Be    ${UARTRIS}    ${OEI}    0

Slow Reader Overruns Without Flow Control
    Connect UARTs
    ${all}=    Read 256 Characters Slowly
    ${count}=    Get Length    ${all}
    Should Be True    ${count} < 256
    Bits Should Be    ${UARTRIS}    ${OEI}    ${OEI}
