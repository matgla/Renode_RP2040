*** Comments ***
Pins driven by a PIO go through the output controls of the GPIO block, like the pins of any other peripheral.

*** Settings ***
Resource        pio.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Create Machine
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Variables ***
${CTRL5}                        0x4001402c
${PAD5}                         0x4001c018

*** Keywords ***
Create Machine
    Create PIO Machine
    Write Register              0x502000dc  0x040000a0    # one SET pin, GPIO5
    Write Register              ${CTRL5}  6

Write Register
    [Arguments]                 ${address}  ${value}
    Execute Command             sysbus WriteDoubleWord ${address} ${value}

Execute Instruction
    [Arguments]                 ${instruction}
    Write Register              0x502000d8  ${instruction}
    Execute Command             emulation RunFor "0.00001"

Pin Should Be
    [Arguments]                 ${expected}
    ${levels}=                  Execute Command  sysbus ReadDoubleWord 0xd0000004
    ${level}=                   Evaluate  int("${levels.strip()}", 16) >> 5 & 1
    Should Be Equal As Integers  ${level}  ${expected}

*** Test Cases ***
PIO Does Not Change A Pin Of Another Function
    Write Register              0x50200048  0xe001        # set pins, 1
    Write Register              0x5020004c  0xe000        # set pins, 0
    Write Register              0x502000cc  0x00001000    # wrap 1 -> 0
    Execute Instruction         0xe081                    # set pindirs, 1
    Write Register              0xd0000024  0x20          # GPIO_OE_SET
    Write Register              0xd0000014  0x20          # GPIO_OUT_SET
    Write Register              0x50200000  1
    Write Register              ${CTRL5}  5
    Pin Should Be               1
    FOR  ${i}  IN RANGE  5
        Execute Command             emulation RunFor "0.0000011"
        Pin Should Be               1
    END

Output Override Applies
    Execute Instruction         0xe081                    # set pindirs, 1
    Execute Instruction         0xe001                    # set pins, 1
    Pin Should Be               1
    Write Register              ${CTRL5}  0x106           # inverted
    Pin Should Be               0
    Execute Instruction         0xe000                    # set pins, 0
    Pin Should Be               1
    Write Register              ${CTRL5}  0x206           # low
    Execute Instruction         0xe001
    Pin Should Be               0
    Write Register              ${CTRL5}  0x306           # high
    Execute Instruction         0xe000
    Pin Should Be               1
    Write Register              ${CTRL5}  6
    Pin Should Be               0

Output Enable Override Applies
    Write Register              ${PAD5}  0x5a             # pull up
    Execute Instruction         0xe081                    # set pindirs, 1
    Execute Instruction         0xe000                    # set pins, 0
    Pin Should Be               0
    Write Register              ${CTRL5}  0x1006          # inverted, used for open drain
    Pin Should Be               1
    Execute Instruction         0xe080                    # set pindirs, 0
    Pin Should Be               0
    Execute Instruction         0xe081
    Pin Should Be               1
    Write Register              ${CTRL5}  0x3006          # always enabled
    Pin Should Be               0
    Execute Instruction         0xe080
    Pin Should Be               0
    Write Register              ${CTRL5}  0x2006          # always disabled
    Execute Instruction         0xe081
    Pin Should Be               1

Released Pin Follows Its Pull
    Write Register              ${PAD5}  0x5a             # pull up
    Execute Instruction         0xe081
    Execute Instruction         0xe000
    Pin Should Be               0
    Execute Instruction         0xe080
    Pin Should Be               1

Output Disabled In The Pad Applies
    Write Register              ${PAD5}  0x5a             # pull up
    Execute Instruction         0xe081
    Execute Instruction         0xe000
    Pin Should Be               0
    Write Register              ${PAD5}  0xda             # OD
    Pin Should Be               1
    Execute Instruction         0xe000
    Pin Should Be               1
    Write Register              ${PAD5}  0x5a
    Pin Should Be               0

Pin Switched To The NULL Function Follows Its Pull
    [Documentation]             Nothing drives the pin anymore. Measured on RP2040 (Pico H) by OyasanBa2 with the pull down
    Execute Instruction         0xe081                    # set pindirs, 1
    Execute Instruction         0xe001                    # set pins, 1
    Pin Should Be               1
    Write Register              ${CTRL5}  0x1f
    Pin Should Be               0
    Write Register              ${CTRL5}  6
    Pin Should Be               1
    Write Register              ${PAD5}  0x5a             # pull up
    Execute Instruction         0xe000                    # set pins, 0
    Pin Should Be               0
    Write Register              ${CTRL5}  0x1f
    Pin Should Be               1

Pin Of SIO Switched To The NULL Function Follows Its Pull
    Write Register              ${CTRL5}  5
    Write Register              0xd0000024  0x20          # GPIO_OE_SET
    Write Register              0xd0000014  0x20          # GPIO_OUT_SET
    Pin Should Be               1
    Write Register              ${CTRL5}  0x1f
    Pin Should Be               0

Pin Switched To A Function With A Disabled Output Follows Its Pull
    Write Register              0xd0000024  0x20          # GPIO_OE_SET
    Write Register              0xd0000014  0x20          # GPIO_OUT_SET
    # The output of PIO0 is off
    Write Register              ${CTRL5}  5
    Pin Should Be               1
    Write Register              ${CTRL5}  6
    Pin Should Be               0
    # The output of SIO is off
    Write Register              0xd0000028  0x20          # GPIO_OE_CLR
    Execute Instruction         0xe081
    Execute Instruction         0xe001
    Pin Should Be               1
    Write Register              ${CTRL5}  5
    Pin Should Be               0

Output Enable Override Applies To The NULL Function
    [Documentation]             Its output enable and level are 0
    Write Register              ${PAD5}  0x5a             # pull up
    Write Register              ${CTRL5}  0x101f          # inverted
    Pin Should Be               0
    Write Register              ${CTRL5}  0x1f
    Pin Should Be               1
    Write Register              ${CTRL5}  0x301f          # always enabled
    Pin Should Be               0

Pin Driven From Outside Keeps Its Level When The Function Changes
    Execute Command             sysbus.gpio OnGPIO 5 true
    Write Register              ${CTRL5}  0x1f
    Pin Should Be               1
    Write Register              ${CTRL5}  5
    Pin Should Be               1
