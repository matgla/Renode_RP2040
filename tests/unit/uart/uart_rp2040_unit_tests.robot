*** Settings ***
Library         Collections
Resource        uart_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare UART
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            uart_rp2040_unit_tests.resc
${UART0}            0x40034000
${UART1}            0x40038000
${IRQ0}             20
${IRQ1}             21
${DREQ0_TX}         20
${DREQ1_TX}         22
${CLOCKS_BASE}      0x40008000
${XOSC_BASE}        0x40024000
${GPIO_BASE}        0x40014000
${DMA_INCR_WRITE}   5
${DMA_CHAIN_TO}     11
${DMA_TREQ}         15
${DMA_BUSY}         24

*** Test Cases ***

Byte Write To Data Keeps Received Characters
    Write To Data Should Keep Received Characters    WriteByte

Halfword Write To Data Keeps Received Characters
    Write To Data Should Keep Received Characters    WriteWord

Word Write To Data Keeps Received Characters
    Write To Data Should Keep Received Characters    WriteDoubleWord

Narrow Reads Take One Character
    Narrow Reads Take One Character

Narrow Write Is Copied To The Whole Register
    Narrow Write Is Copied To The Whole Register

Narrow Write At Any Offset Of Data Sends The Character
    Narrow Write At Any Offset Of Data Sends The Character

Receive DMA Transfers Characters That Arrive Later
    Receive DMA Transfers Characters That Arrive Later

Receive DMA Transfers Characters That Already Wait
    Receive DMA Transfers Characters That Already Wait

Receive DMA Starts When Requests Are Enabled Last
    Receive DMA Starts When Requests Are Enabled Last

Receive DMA Waits For Missing Characters
    Receive DMA Waits For Missing Characters

Receive DMA Leaves Characters After The Last Transfer
    Receive DMA Leaves Characters After The Last Transfer

Receive Interrupt Works Again After Reset
    Receive Interrupt Works Again After Reset

Registers Have Datasheet Values After Reset
    Registers Have Datasheet Values After Reset

Uart1 Has Its Own Interrupt
    Uart1 Has Its Own Interrupt

Uart1 Requests Dma
    Uart1 Requests Dma

Aliases Of Data Take A Character
    Aliases Of Data Take A Character

Characters Are Lost While Receive Is Disabled
    Characters Are Lost While Receive Is Disabled

Received Characters Are Kept While The Uart Is Disabled
    Received Characters Are Kept While The Uart Is Disabled

Empty Data Register Reads Zero
    Empty Data Register Reads Zero

# --- Reproductions: expected behaviour, tagged robot:skip-on-failure ---

Baud Rate Comes From The Peripheral Clock
    [Tags]    U1    robot:skip-on-failure
    Baud Rate Comes From The Peripheral Clock

Busy Lasts One Character
    [Tags]    U2    robot:skip-on-failure
    Busy Lasts One Character

Transmit FIFO Has 32 Places
    [Tags]    U2    robot:skip-on-failure
    Transmit FIFO Has 32 Places

Receive FIFO Has 32 Places
    [Tags]    U3    robot:skip-on-failure
    Receive FIFO Has 32 Places

Receive Interrupt Follows The Level
    [Tags]    U3    robot:skip-on-failure
    Receive Interrupt Follows The Level

Overrun Loses The New Character
    [Tags]    U4    robot:skip-on-failure
    Overrun Loses The New Character

Receive Timeout Comes After 32 Bits
    [Tags]    U5    robot:skip-on-failure
    Receive Timeout Comes After 32 Bits

No Interrupt Is Set After Reset
    [Tags]    U6    robot:skip-on-failure
    No Interrupt Is Set After Reset

Enabling The Uart Sets No Interrupt
    [Tags]    U6    robot:skip-on-failure
    Enabling The Uart Sets No Interrupt

Transmit Interrupt Comes At The Trigger
    [Tags]    U6    robot:skip-on-failure
    Transmit Interrupt Comes At The Trigger

Receive Interrupt Is Cleared Above The Trigger
    [Tags]    U7    robot:skip-on-failure
    Receive Interrupt Is Cleared Above The Trigger

Transmit DMA Keeps The Time Of The Line
    [Tags]    U8    robot:skip-on-failure
    Transmit DMA Keeps The Time Of The Line

Loopback Receives The Character
    [Tags]    U9    robot:skip-on-failure
    Loopback Receives The Character

Short Words Lose The Upper Bits
    [Tags]    U10    robot:skip-on-failure
    Short Words Lose The Upper Bits

Integer Divisor Is Zero After Reset
    [Tags]    U12    robot:skip-on-failure
    Integer Divisor Is Zero After Reset

Integer Divisor Waits For Line Control
    [Tags]    U13    robot:skip-on-failure
    Integer Divisor Waits For Line Control

Fractional Divisor Works At Once
    [Tags]    U13    robot:skip-on-failure
    Fractional Divisor Works At Once

Interrupts Reach Both Cores
    [Tags]    U15    robot:skip-on-failure
    Interrupts Reach Both Cores

Transmit Pin Is High On An Idle Line
    [Tags]    U16    robot:skip-on-failure
    Transmit Pin Is High On An Idle Line

Request To Send Pin Follows Control
    [Tags]    U17    robot:skip-on-failure
    Request To Send Pin Follows Control

Modem Flags Are Set After Reset
    [Tags]    U19    robot:skip-on-failure
    Modem Flags Are Set After Reset

Characters Wait While Transmit Is Disabled
    [Tags]    U20    robot:skip-on-failure
    Characters Wait While Transmit Is Disabled

Disabling The FIFO Flushes It
    [Tags]    U21    robot:skip-on-failure
    Disabling The FIFO Flushes It

Transmit DMA Needs Enabled Transmitter
    [Tags]    U22    robot:skip-on-failure
    Transmit DMA Needs Enabled Transmitter

Receive DMA Needs Enabled Uart
    [Tags]    U22    robot:skip-on-failure
    Receive DMA Needs Enabled Uart
