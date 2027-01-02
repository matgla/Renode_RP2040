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
${PADS_BASE}        0x4001c000
${DMA_INCR_WRITE}   5
${DMA_CHAIN_TO}     11
${DMA_TREQ}         15
${DMA_BUSY}         24
${GPIO_INTR0}       0xf0

*** Test Cases ***

Receive Trigger Of Every Level
    Receive Trigger Of Every Level

Transmit Trigger Of Every Level
    Transmit Trigger Of Every Level

Character Time Of Every Format
    Character Time Of Every Format

Waiting Characters Survive A Disabled Uart
    Waiting Characters Survive A Disabled Uart

Transfer Waits For The Peripheral Clock
    Transfer Waits For The Peripheral Clock

Pasted Line Arrives Completely With A Reader
    Pasted Line Arrives Completely With A Reader

Connected UARTs Exchange 256 Characters
    Connected UARTs Exchange 256 Characters

Connected UARTs Exchange 256 Characters With A Long Quantum
    Connected UARTs Exchange 256 Characters With A Long Quantum

Every Format Passes The Pins
    Every Format Passes The Pins

Character Comes In The Last Stop Bit
    Character Comes In The Last Stop Bit

Different Formats Give Errors
    Different Formats Give Errors

Break Passes The Pins
    Break Passes The Pins

Low Line From Outside
    Low Line From Outside

Selected Receive Pin Is No Break
    Selected Receive Pin Is No Break

Receiver Changed In A Character
    Receiver Changed In A Character

Loopback Disconnects The Receive Pin
    Loopback Disconnects The Receive Pin

Characters From The Pin And From WriteChar
    Characters From The Pin And From WriteChar

Transmit Pin Latches Edges For The Pin Interrupt
    Transmit Pin Latches Edges For The Pin Interrupt

RTSEN Follows The Receive FIFO
    RTSEN Follows The Receive FIFO

RTSEN Without The FIFO
    RTSEN Without The FIFO

Flow Control Prevents An Overrun
    Flow Control Prevents An Overrun

Slow Reader Overruns Without Flow Control
    Slow Reader Overruns Without Flow Control
