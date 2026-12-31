*** Settings ***

Resource        ../../common.resource

*** Variables ***

# Channel n is at n * 0x40
${READ_ADDR}            0x00
${WRITE_ADDR}           0x04
${TRANS_COUNT}          0x08
${CTRL_TRIG}            0x0C
${AL1_CTRL}             0x10

${INTR}                 0x400
${INTE0}                0x404
${INTF0}                0x408
${INTS0}                0x40C

${SOURCE}               0x20010000
${DESTINATION}          0x20011000
# Memory that no transfer has reached
${UNTOUCHED}            0xEEEEEEEE

*** Keywords ***

Write DMA
    [Arguments]    ${offset}    ${value}
    ${address}=    Evaluate    hex(0x50000000 + ${offset})
    ${value}=      Evaluate    hex(${value})
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

DMA Should Be
    [Arguments]    ${offset}    ${expected}    ${mask}=0xFFFFFFFF
    ${address}=    Evaluate    hex(0x50000000 + ${offset})
    ${actual}=     Execute Command    sysbus ReadDoubleWord ${address}
    ${actual}=     Evaluate    hex(${actual.strip()} & ${mask})
    ${expected}=   Evaluate    hex(${expected})
    Should Be Equal    ${actual}    ${expected}

Fill Memory
    [Documentation]    Writes the words to the source, the destination gets a pattern
    [Arguments]    @{words}
    FOR    ${i}    ${word}    IN ENUMERATE    @{words}
        ${address}=    Evaluate    hex(${SOURCE} + 4 * ${i})
        Execute Command    sysbus WriteDoubleWord ${address} ${word}
    END
    FOR    ${i}    IN RANGE    8
        ${address}=    Evaluate    hex(${DESTINATION} + 4 * ${i})
        Execute Command    sysbus WriteDoubleWord ${address} ${UNTOUCHED}
    END

Destination Should Be
    [Arguments]    @{expected}
    FOR    ${i}    ${value}    IN ENUMERATE    @{expected}
        ${address}=    Evaluate    hex(${DESTINATION} + 4 * ${i})
        ${actual}=     Execute Command    sysbus ReadDoubleWord ${address}
        Should Be Equal As Integers    ${actual.strip()}    ${value}
    END

Set Channel
    [Documentation]    Writes the registers without a start
    [Arguments]    ${channel}    ${read}    ${write}    ${count}    ${ctrl}
    Write DMA      0x40 * ${channel} + ${READ_ADDR}      ${read}
    Write DMA      0x40 * ${channel} + ${WRITE_ADDR}     ${write}
    Write DMA      0x40 * ${channel} + ${TRANS_COUNT}    ${count}
    Write DMA      0x40 * ${channel} + ${AL1_CTRL}       ${ctrl}

Copy
    [Documentation]    Runs channel 0 to the end
    [Arguments]    ${count}    ${ctrl}    ${read}=${SOURCE}    ${write}=${DESTINATION}
    Set Channel    0    ${read}    ${write}    ${count}    ${ctrl}
    Write DMA      ${CTRL_TRIG}    ${ctrl}
    Execute Command    emulation RunFor "0.00002"

Checksum Should Be
    [Documentation]    Checksum of the 9 characters "123456789"
    [Arguments]    ${sniff_ctrl}    ${seed}    ${expected}    ${channel_ctrl}    ${common}
    Fill Memory    0x34333231    0x38373635    0x39
    Write DMA      ${common} + 4    ${sniff_ctrl}
    Write DMA      ${common} + 8    ${seed}
    Copy           9    ${channel_ctrl}
    DMA Should Be  ${common} + 8    ${expected}

Interrupt Should Be
    [Arguments]    ${line}    ${expected}
    ${state}=      Execute Command    python "print(self.Machine['sysbus.dma'].Connections[${line}].IsSet)"
    Should Be Equal As Strings    ${state.strip()}    ${expected}
