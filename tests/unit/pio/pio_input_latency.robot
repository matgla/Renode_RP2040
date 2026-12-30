*** Comments ***
After how many cycles a program sees a pin that it has set itself. The expected values were measured on RP2350 with
tests/hardware/pio_questions: 4 cycles, 2 when the input synchronizer is bypassed.

*** Settings ***
Resource        pio.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Create PIO Machine
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Keywords ***
Write Register
    [Arguments]                 ${address}  ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

Read Own Pin After
    [Documentation]             GPIO2 is set to the level and read after the distance in cycles
    [Arguments]                 ${level}  ${bypass}  ${distance}
    ${opposite}=                Evaluate  0xff00 | (1 - ${level})
    ${set}=                     Evaluate  0xe000 | ${level}
    # set pins, opposite [31] / set pins, level / nop... / in pins, 1 / push / jmp to itself
    @{program}=                 Evaluate  [${opposite}, ${set}] + [0xa042] * (${distance} - 1) + [0x4001, 0x8020, ${distance} + 3]
    Write Register              0x50200000  0
    FOR  ${index}  ${instruction}  IN ENUMERATE  @{program}
        ${address}=             Evaluate  0x50200048 + 4 * ${index}
        Write Register          ${address}  ${instruction}
    END
    Write Register              0x50200038  ${bypass}
    Write Register              0x502000d8  0             # jmp 0
    Write Register              0x50200000  0x111         # start with a restarted clock divider
    Execute Command             emulation RunFor "0.00001"
    ${text}=                    Execute Command  sysbus ReadDoubleWord 0x50200020
    ${read}=                    Evaluate  int("${text.strip()}", 16) & 1
    RETURN                      ${read}

Own Pin Is Visible After
    [Arguments]                 ${cycles}  ${bypass}
    Execute Command             sysbus.pio0 Frequency 125000000
    Write Register              0x40014014  6             # GPIO2 is driven by PIO0
    Write Register              0x502000c8  0x00010000    # clock divider 1
    Write Register              0x502000d0  0             # IN shifts left
    Write Register              0x502000dc  0x04010040    # one SET pin and IN base, GPIO2
    Write Register              0x502000d8  0xe081        # set pindirs, 1
    FOR  ${level}  IN  1  0
        FOR  ${distance}  IN RANGE  1  7
            ${expected}=        Evaluate  ${level} if ${distance} >= ${cycles} else 1 - ${level}
            ${read}=            Read Own Pin After  ${level}  ${bypass}  ${distance}
            Should Be Equal As Integers  ${read}  ${expected}  level ${level} after ${distance} cycles
        END
    END

*** Test Cases ***
Own Pin Is Visible After 4 Cycles
    Own Pin Is Visible After    4  0

Own Pin Is Visible After 2 Cycles Without The Synchronizer
    Own Pin Is Visible After    2  4
