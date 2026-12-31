*** Settings ***

Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    120 seconds

*** Variables ***

# Channel 0 registers, channel 1 is at +0x40
${READ_ADDR}            0x00
${WRITE_ADDR}           0x04
${TRANS_COUNT}          0x08
${CTRL_TRIG}            0x0C
${AL1_CTRL}             0x10
${AL1_COUNT_TRIG}       0x1C
${CH1}                  0x40

${INTR}                 0x400
${MULTI_CHAN_TRIGGER}   0x430
${CHAN_ABORT}           0x444

# EN, 32-bit transfers, increment both addresses, TREQ_SEL = 24 (PWM_WRAP0, not driven by any model here)
${DREQ}                 24
${CTRL_CH0}             0x000C0039
${CTRL_CH1}             0x000C0839
# Channel 0 chained to channel 1
${CTRL_CH0_CHAIN}       0x000C0839
# The same, but writes wrap at 8 bytes
${CTRL_CH0_RING}        0x000C04F9
${BUSY}                 0x01000000

${SOURCE}               0x20010000
${DESTINATION}          0x20011000

*** Keywords ***

Prepare Channel
    [Arguments]    ${channel}    ${count}
    Execute Command    include @${CURDIR}/dma_unit_tests.resc
    FOR    ${i}    IN RANGE    8
        ${from}=           Evaluate    hex(${SOURCE} + 4 * ${i})
        ${to}=             Evaluate    hex(${DESTINATION} + 4 * ${i})
        ${value}=          Evaluate    ${i} + 1
        Execute Command    sysbus WriteDoubleWord ${from} ${value}
        Execute Command    sysbus WriteDoubleWord ${to} 0
    END
    Write DMA Register    ${channel} + ${READ_ADDR}      ${SOURCE}
    Write DMA Register    ${channel} + ${WRITE_ADDR}     ${DESTINATION}
    Write DMA Register    ${channel} + ${TRANS_COUNT}    ${count}

Write DMA Register
    [Arguments]    ${offset}    ${value}
    ${address}=    Evaluate    hex(${offset})
    Execute Command    sysbus.dma WriteDoubleWord ${address} ${value}

Send DREQ
    [Arguments]    ${count}
    Repeat Keyword    ${count} times    Execute Command    sysbus.dma OnGPIO ${DREQ} true

Destination Should Be
    [Arguments]    @{expected}
    FOR    ${i}    ${value}    IN ENUMERATE    @{expected}
        ${address}=    Evaluate    hex(${DESTINATION} + 4 * ${i})
        ${actual}=     Execute Command    sysbus ReadDoubleWord ${address}
        Should Be Equal As Integers    ${actual.strip()}    ${value}
    END

Channel Should Be Busy
    [Arguments]    ${channel}    ${expected}
    ${address}=    Evaluate    hex(${channel} + ${AL1_CTRL})
    ${ctrl}=       Execute Command    sysbus.dma ReadDoubleWord ${address}
    ${busy}=       Evaluate    bool(${ctrl.strip()} & ${BUSY})
    Should Be Equal    ${busy}    ${expected}

*** Test Cases ***

DREQ Does Not Start A Channel
    [Documentation]    A request paces a running channel, only a trigger starts it
    Prepare Channel            0    2
    Write DMA Register         ${AL1_CTRL}    ${CTRL_CH0}
    Send DREQ                  2
    Channel Should Be Busy     0    ${False}
    Destination Should Be      0    0

    Write DMA Register         ${AL1_COUNT_TRIG}    2
    Channel Should Be Busy     0    ${True}
    Send DREQ                  2
    Channel Should Be Busy     0    ${False}
    Destination Should Be      1    2    0

Paced Transfer Advances The Addresses
    [Documentation]    A channel started again without new addresses goes on from where it stopped
    Prepare Channel            0    2
    Write DMA Register         ${CTRL_TRIG}    ${CTRL_CH0}
    Send DREQ                  2
    Destination Should Be      1    2    0

    Write DMA Register         ${AL1_COUNT_TRIG}    1
    Send DREQ                  1
    Destination Should Be      1    2    3    0

Trigger Is Ignored While The Channel Is Running
    Prepare Channel            0    3
    Write DMA Register         ${CTRL_TRIG}    ${CTRL_CH0}
    Send DREQ                  1
    Write DMA Register         ${MULTI_CHAN_TRIGGER}    1
    Send DREQ                  2
    Channel Should Be Busy     0    ${False}
    Send DREQ                  1
    Destination Should Be      1    2    3    0

Paced Transfer Wraps At The Ring Size
    [Documentation]    The ring size is in bytes: with 8 bytes the third word goes over the first one
    Prepare Channel            0    3
    Write DMA Register         ${CTRL_TRIG}    ${CTRL_CH0_RING}
    Send DREQ                  3
    Channel Should Be Busy     0    ${False}
    Destination Should Be      3    2    0

Paced Transfer Wraps On The Ring Boundary
    [Documentation]    The ring is an aligned block, it doesn't start at the first address
    Prepare Channel            0    3
    ${second_word}=            Evaluate    hex(${DESTINATION} + 4)
    Write DMA Register         ${WRITE_ADDR}    ${second_word}
    Write DMA Register         ${CTRL_TRIG}    ${CTRL_CH0_RING}
    Send DREQ                  3
    Destination Should Be      2    3    0

Abort Stops A Channel Waiting For DREQ
    Prepare Channel            0    4
    Write DMA Register         ${CTRL_TRIG}    ${CTRL_CH0}
    Send DREQ                  1
    Channel Should Be Busy     0    ${True}
    Write DMA Register         ${CHAN_ABORT}    1
    Channel Should Be Busy     0    ${False}
    ${intr}=                   Execute Command    sysbus.dma ReadDoubleWord ${INTR}
    Should Be Equal As Integers    ${intr.strip()}    1
    Send DREQ                  1
    Destination Should Be      1    0

Abort Starts The Chained Channel
    [Documentation]    After at least one transfer an abort starts CHAIN_TO, measured on a Pico H and a Pico 2 H
    Prepare Channel            0    4
    Write DMA Register         ${CH1} + ${READ_ADDR}      ${SOURCE}
    Write DMA Register         ${CH1} + ${WRITE_ADDR}     ${DESTINATION}
    Write DMA Register         ${CH1} + ${TRANS_COUNT}    2
    Write DMA Register         ${CH1} + ${AL1_CTRL}       ${CTRL_CH1}
    Write DMA Register         ${CTRL_TRIG}    ${CTRL_CH0_CHAIN}
    Send DREQ                  1
    Channel Should Be Busy     ${CH1}    ${False}
    Write DMA Register         ${CHAN_ABORT}    1
    Channel Should Be Busy     0    ${False}
    Channel Should Be Busy     ${CH1}    ${True}
    Send DREQ                  2
    Channel Should Be Busy     ${CH1}    ${False}
    Destination Should Be      1    2    0

Abort Before The First Transfer Does Not Start The Chained Channel
    [Documentation]    Measured on a Pico H and a Pico 2 H
    Prepare Channel            0    4
    Write DMA Register         ${CH1} + ${READ_ADDR}      ${SOURCE}
    Write DMA Register         ${CH1} + ${WRITE_ADDR}     ${DESTINATION}
    Write DMA Register         ${CH1} + ${TRANS_COUNT}    2
    Write DMA Register         ${CH1} + ${AL1_CTRL}       ${CTRL_CH1}
    Write DMA Register         ${CTRL_TRIG}    ${CTRL_CH0_CHAIN}
    Write DMA Register         ${CHAN_ABORT}    1
    Channel Should Be Busy     0    ${False}
    Channel Should Be Busy     ${CH1}    ${False}

Multi Channel Trigger Starts Channel 1
    Prepare Channel            ${CH1}    2
    Write DMA Register         ${CH1} + ${AL1_CTRL}    ${CTRL_CH1}
    Write DMA Register         ${MULTI_CHAN_TRIGGER}    2
    Channel Should Be Busy     ${CH1}    ${True}
    Send DREQ                  2
    Channel Should Be Busy     ${CH1}    ${False}
    Destination Should Be      1    2    0
