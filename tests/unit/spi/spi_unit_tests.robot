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

*** Keywords ***

Configure SPI0 Loopback 8 Bit
    Execute Command    include @${CURDIR}/spi_unit_tests.resc
    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPCPSR} 0x2
    # DSS=7 (8-bit frames), SCR=0
    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPCR0} 0x7
    # LBM | SSE
    Execute Command    sysbus.spi0 WriteDoubleWord ${SSPCR1} 0x3

SPI0 Should Be Idle
    ${sr}=    Execute Command    sysbus.spi0 ReadDoubleWord ${SSPSR}
    ${busy}=    Evaluate    (int(${sr.strip()}) >> 4) & 1
    Should Be Equal As Integers    ${busy}    0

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
