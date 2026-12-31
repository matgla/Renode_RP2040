*** Settings ***
Resource        pwm_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare PWM
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            pwm_rp2040_unit_tests.resc
${SLICES}           8
${PWM_IRQ}          4
${PWM_BASE}         0x40050000
${XOSC_BASE}        0x40024000
${CLOCKS_BASE}      0x40008000
${GPIO_BASE}        0x40014000
${SYS_DIV_TWO}      0x200

${EN}               0xa0
${INTR}             0xa4
${INTE}             0xa8
${INTF}             0xac
${INTS}             0xb0
@{GLOBALS}          ${INTE}    ${INTF}

*** Test Cases ***

# Px are the gaps of the plan. The B input (P5) and the DMA requests (P4) are not modelled yet.

Registers Keep Written Values And Reset
    [Tags]    P1
    Registers Should Keep Written Values And Reset

Global Registers Have One Bit Per Slice
    [Tags]    P1
    Global Registers Should Have One Bit Per Slice    @{GLOBALS}

EN Aliases CSR
    [Tags]    P1
    En Should Alias Csr

Aliases Work
    [Tags]    P1
    Aliases Should Work

Narrow Writes Are Replicated
    [Tags]    P1
    Narrow Writes Should Be Replicated

Counter Follows Divider
    [Tags]    P2
    Counter Should Follow Divider

Counter Wraps After TOP
    [Tags]    P2
    Counter Should Wrap After Top

Phase Correct Counts Down
    [Tags]    P2
    Phase Correct Should Count Down

Phase Correct Stays At Both Ends
    [Tags]    P2
    Phase Correct Should Stay At Both Ends

Phase Correct Period Is Exact
    [Tags]    P2
    Phase Correct Period Should Be Exact    0.00001

Phase Correct Period Is Exact With A Long Quantum
    [Tags]    P2
    Phase Correct Period Should Be Exact    0.0001

Phase Correct Works With TOP Zero
    [Tags]    P2
    Phase Correct Should Work With Top Zero

First Count Comes At Once
    [Tags]    P2
    First Count Should Come At Once

Counter Follows Clk Sys
    [Tags]    P2
    Counter Should Follow Clk Sys

Disabled Slice Keeps Counter And Pins
    [Tags]    P2
    Disabled Slice Should Keep Counter And Pins

Outputs Follow Compare Levels
    [Tags]    P2
    Outputs Should Follow Compare Levels    0x01    True    True

Outputs Can Be Inverted One By One
    [Tags]    P2
    Outputs Should Follow Compare Levels    0x05    False    True
    Write PWM    ${CSR}    0
    Write PWM    ${CTR}    0
    Outputs Should Follow Compare Levels    0x09    True    False

Pin Follows A Running Slice After Function Change
    [Tags]    P2
    Pin Should Follow A Running Slice After Function Change

Zero And Full Duty Have No Edges
    [Tags]    P2
    Zero And Full Duty Should Have No Edges

Every Edge Reaches The Pin
    [Tags]    P2
    Every Edge Should Reach The Pin    0.00001

Every Edge Reaches The Pin With A Long Quantum
    [Tags]    P2
    Every Edge Should Reach The Pin    0.0001

Compare And TOP Change At The Wrap
    [Tags]    P2
    Compare And Top Should Change At The Wrap

Stopped Slice Takes TOP But Not Compare
    [Tags]    P2
    Stopped Slice Should Take Top But Not Compare

Compare Is Taken By A Start From Zero
    [Tags]    P2
    Compare After A Start    0    True

Compare Is Not Taken By A Start From Another Count
    [Tags]    P2
    Compare After A Start    5    False

Counter Above TOP Counts On
    [Tags]    P2
    Counter Above Top Should Count On

Disabled Output Follows Inversion Only
    [Tags]    P2
    Disabled Output Should Follow Inversion Only

Phase Bits Move The Counter By One
    [Tags]    P2
    Phase Bits Should Move The Counter By One

Phase Advance Moves A Disabled Slice
    [Tags]    P2
    Phase Advance Should Move A Disabled Slice

Phase Retard Waits For A Running Slice
    [Tags]    P2
    Phase Retard Should Wait For A Running Slice

INTR Is Cleared By Writing One
    [Tags]    P3
    Intr Should Be Cleared By Writing One

Interrupt Follows All Combinations
    [Tags]    P3
    Interrupt Should Follow All Combinations    ${PWM_IRQ}    ${INTE}    ${INTF}    ${INTS}

Wrap Raises The Interrupt
    [Tags]    P3
    Wrap Should Raise The Interrupt    0    ${PWM_IRQ}    ${INTE}

Every Wrap Raises The Interrupt
    [Tags]    P3
    Every Wrap Should Raise The Interrupt    IRQ    ${INTE}

Level Mode Counts While B Is High
    [Tags]    P5    robot:skip-on-failure
    Level Mode Should Count While B Is High

Rise Mode Counts Rising Edges
    [Tags]    P5    robot:skip-on-failure
    Edge Mode Should Count Edges Of B    0x21    1

Fall Mode Counts Falling Edges
    [Tags]    P5    robot:skip-on-failure
    Edge Mode Should Count Edges Of B    0x31    0

B Input Is The Or Of Its Pins
    [Tags]    P5    robot:skip-on-failure
    B Input Should Be The Or Of Its Pins

Slice Measures Duty Cycle Of Another Slice
    [Tags]    P5    robot:skip-on-failure
    Slice Should Measure Another Slice    0x11    3000    0.0001

Slice Measures Frequency Of Another Slice
    [Tags]    P5    robot:skip-on-failure
    Slice Should Measure Another Slice    0x21    120    0.0001

DREQ Paces The DMA Once Per Wrap
    [Tags]    P4    robot:skip-on-failure
    # 10 periods in a quantum. EN, 32 bits, INCR_WRITE, TREQ_SEL = 24 (PWM_WRAP0), 40 words
    Set Quantum    0.0001
    Execute Command    sysbus WriteDoubleWord 0x20010000 0xa5
    Execute Command    sysbus.dma WriteDoubleWord 0x00 0x20010000
    Execute Command    sysbus.dma WriteDoubleWord 0x04 0x20011000
    Execute Command    sysbus.dma WriteDoubleWord 0x08 40
    Execute Command    sysbus.dma WriteDoubleWord 0x0c 0xc0029
    Write PWM    ${TOP}    119
    Write PWM    ${CSR}    1
    Run For    0.0003
    ${count}=    Set Variable    0
    FOR    ${word}    IN RANGE    40
        ${address}=    Evaluate    hex(0x20011000 + 4 * ${word})
        ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
        ${count}=    Evaluate    ${count} + (${value.strip()} == 0xa5)
    END
    Should Be True    29 <= ${count} <= 31    ${count} transfers, expected 30
