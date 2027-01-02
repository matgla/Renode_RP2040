*** Settings ***
Resource        spi_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare SPI
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}        spi_rp2350_unit_tests.resc
${CHIP_SELECT_REPL}    spi_rp2350_chip_select.repl
${SPI_BASE}     0x40080000
${SPI1_BASE}    0x40088000
${CLOCKS_BASE}  0x40010000
${GPIO_BASE}    0x40028000
${PADS_BASE}    0x40038000
${SIO_OE_SET}   0xd0000038
${TI_IDLE_TX}   False
${SPI_IRQ}      31
${DREQ_TX}      24
${DREQ_RX}      25
${SPH0_MIN}     0.0016
${SPH0_MAX}     0.0019
${SPH1_MIN}     0.0014
${SPH1_MAX}     0.0016
# Mid-transfer change: PERI_DIV 2 halves clk_peri
${XOSC_BASE}             0x40048000
${PERI_CHANGE_OFFSET}    0x4c
${PERI_CHANGE_VALUE}    0x20000
${PERI_RESTORE_VALUE}    0x10000
${PERI_CHANGE_ENABLE_XOSC}    False
${PERI_CHANGE_MIN}    0.0022
${PERI_CHANGE_MAX}    0.0027
# DMA channel: increment of the write address, CHAIN_TO and TREQ_SEL
${DMA_INCR_WRITE}    6
${DMA_CHAIN_TO}      13
${DMA_TREQ}          17

*** Test Cases ***

Reset Values Hold
    Reset Values Should Hold

Cpsr Reads Even And Zero Divides By 256
    Cpsr Reads Even And Zero Divides By 256

Dmacr Is Stored
    Dmacr Is Stored

Narrow Writes Are Replicated
    Narrow Writes Are Replicated

Bits Above Dss Are Dropped
    Bits Above Dss Are Dropped

Frame Sizes Loop Back
    Frame Sizes Loop Back

Sse Gates Frames And Bsy Follows The Fifo
    Sse Gates Frames And Bsy Follows The Fifo

Sse Cleared In A Frame Drops It
    Sse Cleared In A Frame Drops It

Idle Levels Follow Spo And Cs Stays High
    Idle Levels Follow Spo And Cs Stays High

Waveform Matches The Mode
    Waveform Should Match The Mode

Ti Frame Waveform
    Ti Frame Waveform

Microwire Frame Waveform
    Microwire Frame Waveform

Reserved Frame Format
    Reserved Frame Format

Idle Sck Ignores Spo Outside Motorola
    Idle Sck Should Ignore Spo Outside Motorola

Ti Keeps The Last Bit
    Ti Should Keep The Last Bit

Ti Slave Keeps The Last Bit
    Ti Slave Should Keep The Last Bit

Microwire Changes Tx On Falling Edges
    Microwire Should Change Tx On Falling Edges

Microwire Releases Tx After The Control Packet
    Microwire Should Release Tx After The Control Packet

Timing Does Not Depend On Pins Or Phase
    Timing Should Not Depend On Pins Or Phase

Clk Peri Change Mid Transfer
    Clk Peri Change Mid Transfer

Rtris Comes 32 Periods After Bsy
    Rtris Comes 32 Periods After Bsy

Icr Aliases Clear Only Through Set And Xor
    Icr Aliases Clear Only Through Set And Xor

Dr Alias Takes A Word From The Rx Fifo
    Dr Alias Takes A Word From The Rx Fifo

Interrupt Reaches Both Cores
    Interrupt Reaches Both Cores

No Frame While Clk Peri Is Off
    No Frame While Clk Peri Is Off

Pin Moved Away Is Not Driven
    Pin Moved Away Is Not Driven

Dreq Follows Dmacr And Sse
    Dreq Follows Dmacr And Sse

Reset In The Middle Of A Frame
    Reset In The Middle Of A Frame

Slave Exchanges Frames In All Modes
    Slave Exchanges Frames In All Modes

Slave With Sph 1 Sends All Frames While Selected
    Slave With Sph 1 Sends All Frames While Selected

Slave With Sph 0 Sends One Frame While Selected
    Slave With Sph 0 Sends One Frame While Selected

Slave Drops A Frame When Cs Goes High
    Slave Drops A Frame When Cs Goes High

Slave Sends A Word Written After It Is Selected
    Slave Sends A Word Written After It Is Selected

Slave Raises The Interrupt Without A Register Access
    Slave Raises The Interrupt Without A Register Access

Master And Slave Exchange Frames In All Modes
    Master And Slave Exchange Frames In All Modes

Ti Controllers Exchange
    Connect Controllers
    Two Controllers In One Machine    0x17

Microwire Controllers Exchange
    Connect Controllers
    Two Controllers In One Machine    0x27

Status Register Follows The Fifos
    Status Register Follows The Fifos

Full Tx Fifo Ignores Writes
    Full Tx Fifo Ignores Writes

Overrun Keeps The Fifo
    Overrun Keeps The Fifo

Mis Shows Only Enabled Interrupts
    Mis Shows Only Enabled Interrupts

Frame After The Fifo Ran Dry
    Frame After The Fifo Ran Dry

Tx Is Released When Idle Or Not Selected
    Master Output Enable    True
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Slave Output Enable    True

Chip Select Pin Ends The Transmission
    Chip Select Pin Ends The Transmission

Sixteen Bit Device Frames
    Sixteen Bit Device Frames

Nine Bit Device Frames
    Nine Bit Device Frames

Ti Device Frame
    Ti Device Frame

Microwire Device Frame
    Microwire Device Frame

Finish Transmission Comes Once Per Selection
    Finish Transmission Comes Once Per Selection

Multiplexer Connects Two Devices
    Multiplexer Connects Two Devices

Dma Transfers On Both Controllers
    Dma Transfers On Both Controllers

Ti Long Exchange
    Long Format Exchange    0x17

Microwire Long Exchange
    Long Format Exchange    0x27

Slave Takes A Word When It Is Selected
    Slave Takes A Word When It Is Selected
