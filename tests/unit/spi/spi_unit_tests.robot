*** Settings ***

Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***

${SSPCR0}       0x00
${SSPCR1}       0x04
${SSPDR}        0x08
${SSPSR}        0x0C
${SSPCPSR}      0x10
${SSPIMSC}      0x14
${SSPRIS}       0x18
${SSPMIS}       0x1C
${SSPICR}       0x20

*** Keywords ***

Configure SPI0 Loopback 8 Bit
    Execute Command    include @${CURDIR}/spi_unit_tests.resc
    # clk_peri from clk_sys, ENABLE (0x40008048)
    Execute Command    sysbus WriteDoubleWord 0x40008048 0x800
    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPCPSR} 0x2
    # DSS=7 (8-bit frames), SCR=0
    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPCR0} 0x7
    # LBM | SSE
    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPCR1} 0x3

SPI0 Register Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Execute Command    sysbus.spi0 ReadDoubleWord ${offset}
    Should Be Equal As Integers    ${value.strip()}    ${expected}

SPI0 Should Be Idle
    ${sr}=    Execute Command    sysbus.spi0 ReadDoubleWord ${SSPSR}
    ${busy}=    Evaluate    (int(${sr.strip()}) >> 4) & 1
    Should Be Equal As Integers    ${busy}    0

SPI0 Write Frames
    [Arguments]    @{values}
    FOR    ${value}    IN    @{values}
        Execute Command    sysbus.spi0 WriteDoubleWord ${SSPDR} ${value}
    END

SPI0 Should Receive
    [Arguments]    ${expected}
    ${value}=    Execute Command    sysbus.spi0 ReadDoubleWord ${SSPDR}
    Should Be Equal As Integers    ${value.strip()}    ${expected}

*** Test Cases ***

SPI Write After TX FIFO Ran Dry Starts A Fresh Frame
    [Documentation]    When the TX FIFO empties the SPI goes idle; the next write must be sent as a whole new frame,
    ...                without leftover bits of a phantom frame and without spurious RX entries.
    Configure SPI0 Loopback 8 Bit

    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPDR} 0xA5
    Execute Command    emulation RunFor "0.001"
    SPI0 Should Be Idle

    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPDR} 0x3C
    Execute Command    emulation RunFor "0.001"
    SPI0 Should Be Idle

    SPI0 Should Receive    0xA5
    SPI0 Should Receive    0x3C

SPI Status Register Reflects FIFO State
    [Documentation]    SSPSR: TFE(0) TNF(1) RNE(2) RFF(3) BSY(4), RNE set while RX holds data, RFF when RX is full.
    Configure SPI0 Loopback 8 Bit
    SPI0 Register Should Be    ${SSPSR}    0x3

    SPI0 Write Frames    0x11
    Execute Command    emulation RunFor "0.001"
    SPI0 Register Should Be    ${SSPSR}    0x7

    SPI0 Should Receive    0x11
    SPI0 Register Should Be    ${SSPSR}    0x3
    # Reading an empty RX FIFO returns 0 and leaves the status unchanged
    SPI0 Should Receive    0x0
    SPI0 Register Should Be    ${SSPSR}    0x3

    SPI0 Write Frames    0x1    0x2    0x3    0x4    0x5    0x6    0x7    0x8
    Execute Command    emulation RunFor "0.001"
    SPI0 Register Should Be    ${SSPSR}    0xF

RX Overrun Keeps FIFO Contents And Is Cleared By ICR
    [Documentation]    Frames arriving while RX is full are dropped and raise RORRIS; SSPICR.RORIC clears it.
    Configure SPI0 Loopback 8 Bit
    SPI0 Write Frames    0x1    0x2    0x3    0x4    0x5    0x6    0x7    0x8
    Execute Command    emulation RunFor "0.001"
    SPI0 Write Frames    0x9    0xA
    Execute Command    emulation RunFor "0.001"

    # RORRIS | RTRIS | RXRIS | TXRIS
    SPI0 Register Should Be    ${SSPRIS}    0xF
    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPICR} 0x1
    SPI0 Register Should Be    ${SSPRIS}    0xE

    FOR    ${expected}    IN    0x1    0x2    0x3    0x4    0x5    0x6    0x7    0x8
        SPI0 Should Receive    ${expected}
    END
    SPI0 Register Should Be    ${SSPSR}    0x3

Receive Timeout And Masked Interrupt Status
    [Documentation]    RTRIS is set when the SPI goes idle with unread RX data, cleared by draining RX or SSPICR.RTIC.
    ...                SSPMIS shows only the interrupts enabled in SSPIMSC.
    Configure SPI0 Loopback 8 Bit
    # only TXRIS (TX FIFO at most half full) is raised while idle
    SPI0 Register Should Be    ${SSPRIS}    0x8
    SPI0 Register Should Be    ${SSPMIS}    0x0

    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPIMSC} 0x2
    SPI0 Write Frames    0x42
    Execute Command    emulation RunFor "0.001"
    SPI0 Register Should Be    ${SSPRIS}    0xA
    SPI0 Register Should Be    ${SSPMIS}    0x2

    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPICR} 0x2
    SPI0 Register Should Be    ${SSPMIS}    0x0

    SPI0 Write Frames    0x43
    Execute Command    emulation RunFor "0.001"
    SPI0 Register Should Be    ${SSPMIS}    0x2
    SPI0 Should Receive    0x42
    SPI0 Should Receive    0x43
    SPI0 Register Should Be    ${SSPMIS}    0x0
