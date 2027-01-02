*** Settings ***
Resource        pwm_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare PWM
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            pwm_rp2350_unit_tests.resc
${SLICES}           12
${PWM_IRQ}          8
${PWM_BASE}         0x400a8000
${XOSC_BASE}        0x40048000
${CLOCKS_BASE}      0x40010000
${GPIO_BASE}        0x40028000
${PADS_BASE}        0x40038000
${SYS_DIV_TWO}      0x20000

# DREQ_PWM_WRAP0 and the position of TREQ_SEL in the CTRL of a DMA channel
${DREQ_WRAP}        32
${TREQ_SHIFT}       17

${EN}               0xf0
${INTR}             0xf4
# IRQ0
${INTE}             0xf8
${INTF}             0xfc
${INTS}             0x100
${IRQ1_INTE}        0x104
${IRQ1_INTF}        0x108
${IRQ1_INTS}        0x10c
@{GLOBALS}          ${INTE}    ${INTF}    ${IRQ1_INTE}    ${IRQ1_INTF}

*** Test Cases ***

# Px are the gaps of the plan.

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
    Every Wrap Should Raise The Interrupt    IRQ0    ${INTE}

Level Mode Counts While B Is High
    [Tags]    P5
    Level Mode Should Count While B Is High

Rise Mode Counts Rising Edges
    [Tags]    P5
    Edge Mode Should Count Edges Of B    0x21    1

Fall Mode Counts Falling Edges
    [Tags]    P5
    Edge Mode Should Count Edges Of B    0x31    0

B Input Is The Or Of Its Pins
    [Tags]    P5
    B Input Should Be The Or Of Its Pins

B Input Follows Inover
    [Tags]    P5
    B Input Follows Inover

Slice Measures Duty Cycle Of Another Slice
    [Tags]    P5
    Slice Should Measure Another Slice    0x11    3000    0.0001

Slice Measures Frequency Of Another Slice
    [Tags]    P5
    Slice Should Measure Another Slice    0x21    120    0.0001

Interrupt 1 Follows All Combinations
    [Tags]    P3
    Interrupt Should Follow All Combinations    9    ${IRQ1_INTE}    ${IRQ1_INTF}    ${IRQ1_INTS}

Slices Without Pins Raise Interrupts
    [Tags]    P6
    Wrap Should Raise The Interrupt    8    8    ${INTE}
    Wrap Should Raise The Interrupt    11    9    ${IRQ1_INTE}

Interrupts Are Independent
    [Tags]    P3
    Latch Wrap    0
    Write PWM    ${INTE}    1
    Interrupt Should Be Pending    8    1
    Interrupt Should Be Pending    9    0
    PWM Should Be    ${IRQ1_INTS}    0
    Write PWM    ${INTE}    0
    Clear Pending Interrupt    8
    Write PWM    ${IRQ1_INTE}    1
    Interrupt Should Be Pending    8    0
    Interrupt Should Be Pending    9    1
    PWM Should Be    ${INTS}    0

DREQ Paces The DMA Once Per Wrap
    [Tags]    P4
    FOR    ${slice}    IN RANGE    ${SLICES}
        DREQ Should Pace The DMA    ${slice}
    END

Edge Modes Use The Divider
    [Tags]    P5
    [Template]    Edge Mode Should Use The Divider
    0x21    0x20    0x5555
    0x21    0x11    0xffff
    0x21    0x18    0x6db7
    0x21    0x1f    0x5557
    0x21    0x28    0x5295
    0x21    0x34    0x1249
    0x31    0x28    0x5295

Slice Measures A Slice With A Higher Number
    [Tags]    P5
    Slice Should Measure Another Slice    0x11    3000    0.0001    4

Slice Measures The Or Of Two Slices
    [Tags]    P5
    Slice Should Measure The Or Of Two Slices    0x11    6000

Edges In The Same Cycle Are Not A Pulse
    [Tags]    P5
    Slice Should Measure The Or Of Two Slices    0x21    120

Level Mode Raises The Interrupt At Every Wrap
    [Tags]    P5
    Level Mode Should Raise The Interrupt At Every Wrap    IRQ0    ${INTE}

DMA Writes Do Not Disturb A Measurement
    [Tags]    P4    P5
    Slice Should Measure Another Slice Updated By DMA    0.0001

Top Follows The DMA With A Short Quantum
    [Tags]    P4
    Top Should Follow The DMA    0.000001

Top Follows The DMA With A Long Quantum
    [Tags]    P4
    Top Should Follow The DMA    0.0001

Every Slice Drives Its Pins
    [Tags]    P2
    Every Slice Should Drive Its Pins

Every Slice Wraps
    [Tags]    P3
    Every Slice Should Wrap

Waveforms Do Not Depend On The Quantum
    [Tags]    P2    P5
    Waveforms Should Not Depend On The Quantum
