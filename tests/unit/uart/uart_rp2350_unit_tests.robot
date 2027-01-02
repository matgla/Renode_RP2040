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
${SETUP}            uart_rp2350_unit_tests.resc
${UART0}            0x40070000
${UART1}            0x40078000
${IRQ0}             33
${IRQ1}             34
${DREQ0_TX}         28
${DREQ1_TX}         30
${CLOCKS_BASE}      0x40010000
${XOSC_BASE}        0x40048000
${GPIO_BASE}        0x40028000
${PADS_BASE}        0x40038000
${DMA_INCR_WRITE}   6
${DMA_CHAIN_TO}     13
${DMA_TREQ}         17
${DMA_BUSY}         26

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

# --- Expected behaviour, each was a bug once ---

Baud Rate Comes From The Peripheral Clock
    [Tags]    U1
    Baud Rate Comes From The Peripheral Clock

Busy Lasts One Character
    [Tags]    U2
    Busy Lasts One Character

Transmit FIFO Has 32 Places
    [Tags]    U2
    Transmit FIFO Has 32 Places

Receive FIFO Has 32 Places
    [Tags]    U3
    Receive FIFO Has 32 Places

Receive Interrupt Follows The Level
    [Tags]    U3
    Receive Interrupt Follows The Level

Overrun Loses The New Character
    [Tags]    U4
    Overrun Loses The New Character

Receive Timeout Comes After 32 Bits
    [Tags]    U5
    Receive Timeout Comes After 32 Bits

No Interrupt Is Set After Reset
    [Tags]    U6
    No Interrupt Is Set After Reset

Enabling The Uart Sets No Interrupt
    [Tags]    U6
    Enabling The Uart Sets No Interrupt

Transmit Interrupt Comes At The Trigger
    [Tags]    U6
    Transmit Interrupt Comes At The Trigger

Receive Interrupt Is Cleared Above The Trigger
    [Tags]    U7
    Receive Interrupt Is Cleared Above The Trigger

Transmit DMA Keeps The Time Of The Line
    [Tags]    U8
    Transmit DMA Keeps The Time Of The Line

Loopback Receives The Character
    [Tags]    U9
    Loopback Receives The Character

Short Words Lose The Upper Bits
    [Tags]    U10
    Short Words Lose The Upper Bits

Integer Divisor Is Zero After Reset
    [Tags]    U12
    Integer Divisor Is Zero After Reset

Integer Divisor Waits For Line Control
    [Tags]    U13
    Integer Divisor Waits For Line Control

Fractional Divisor Works At Once
    [Tags]    U13
    Fractional Divisor Works At Once

Interrupts Reach Both Cores
    [Tags]    U15
    Interrupts Reach Both Cores

Transmit Pin Is High On An Idle Line
    [Tags]    U16
    Transmit Pin Is High On An Idle Line

Request To Send Pin Follows Control
    [Tags]    U17
    Request To Send Pin Follows Control

Modem Flags Are Set After Reset
    [Tags]    U19
    Modem Flags Are Set After Reset

Characters Wait While Transmit Is Disabled
    [Tags]    U20
    Characters Wait While Transmit Is Disabled

Disabling The FIFO Flushes It
    [Tags]    U21
    Disabling The FIFO Flushes It

Transmit DMA Needs Enabled Transmitter
    [Tags]    U22
    Transmit DMA Needs Enabled Transmitter

Receive DMA Needs Enabled Uart
    [Tags]    U22
    Receive DMA Needs Enabled Uart

# --- Errors, pins and details found in the review of the model ---

Receive Timeout Interrupts The Core Without Polling
    [Tags]    U5
    Receive Timeout Interrupts The Core Without Polling

Framing Error Comes With Its Character
    [Tags]    U11
    Framing Error Comes With Its Character

Parity Error Comes With Its Character
    [Tags]    U11
    Parity Error Comes With Its Character

Break Comes As One Character
    [Tags]    U11
    Break Comes As One Character

Write Of The Level Sets The Transmit Interrupt
    [Tags]    U6
    Write Of The Level Sets The Transmit Interrupt

Write Of The Level Sets The Receive Interrupt
    [Tags]    U3
    Write Of The Level Sets The Receive Interrupt

Transmit Interrupt Without The FIFO After One Character
    [Tags]    U6
    Transmit Interrupt Without The FIFO After One Character

Transmit Interrupt Without The FIFO After Two Characters
    [Tags]    U6
    Transmit Interrupt Without The FIFO After Two Characters

Disabling The FIFO Empties The Transmit FIFO
    [Tags]    U21
    Disabling The FIFO Empties The Transmit FIFO

CTS Released Starts The Waiting Character
    [Tags]    U17
    CTS Released Starts The Waiting Character

CTS Pin Is In FR
    [Tags]    U17
    CTS Pin Is In FR

Transmit DMA Keeps The Time With A Long Quantum
    [Tags]    U8
    Transmit DMA Keeps The Time With A Long Quantum

Transmit DMA Keeps The Time With A Short Quantum
    [Tags]    U8
    Transmit DMA Keeps The Time With A Short Quantum

Pasted Line Overruns Without Reader
    [Tags]    U4
    Pasted Line Overruns Without Reader

DMAONERR Continues After ICR
    [Tags]    U22
    DMAONERR Continues After ICR

Receive DMA Starts With UARTEN
    [Tags]    U22
    Receive DMA Starts With UARTEN

ICR Before The Timeout Does Not Restart It
    [Tags]    U5
    ICR Before The Timeout Does Not Restart It

Loopback Connects RTS To CTS
    [Tags]    U9
    Loopback Connects RTS To CTS

Busy Lasts As Long As BRK
    [Tags]    U17
    Busy Lasts As Long As BRK

BRK Pulls The Pin Low
    [Tags]    U17
    BRK Pulls The Pin Low

Loopback DMA 256 Characters
    [Tags]    U9
    Loopback DMA 256 Characters

Receive Works After Reset In A Character
    [Tags]    U2
    Receive Works After Reset In A Character

BRK Waits For The End Of The Character
    [Tags]    U17
    BRK Waits For The End Of The Character

Write Of RSR Keeps The Interrupt
    [Tags]    U4
    Write Of RSR Keeps The Interrupt
