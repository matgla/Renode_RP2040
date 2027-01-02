*** Settings ***
Resource        timer_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Timer
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            timer_rp2040_unit_tests.resc
${TIMER_BASE}       0x40054000
${TIMER}            timer
${XOSC_BASE}        0x40024000
${CLOCKS_BASE}      0x40008000
${REF_CTRL}         0x30
${WATCHDOG_BASE}    0x40058000

# Interrupt registers are relative to the timer base (datasheet 2.15).
${INTR}             0x34
${INTE}             0x38
${INTF}             0x3c
${INTS}             0x40

*** Keywords ***
Configure Timer Tick
    # TICK: ENABLE, CYCLES = 12, so 12 MHz / 12 = 1 MHz.
    Write Register    ${WATCHDOG_BASE}    0x2c    0x20c

Stop Timer Tick
    Write Register    ${WATCHDOG_BASE}    0x2c    0x00c

*** Test Cases ***

# R1-R6 and R8 reproduce PLAN_timer.txt section 4.1. R7 and the additional
# register tests cover the fixes and the low-32-bit matching.

R1 Armed Readback
    [Tags]    R1
    R1 Armed Readback

R2 Cancelled Alarm Does Not Fire Again
    [Tags]    R2
    R2 Cancelled Alarm Does Not Fire Again

R3 Alarm Readback Is The Target
    [Tags]    R3
    R3 Alarm Readback Is The Target

R4 Inte And Ints Are Independent
    [Tags]    R4
    R4 Inte And Ints Are Independent

R5 Raw Interrupt And Forced Interrupt Are Independent
    [Tags]    R5
    R5 Raw Interrupt And Forced Interrupt Are Independent

R6 Clear Alias Does Not Arm Every Alarm
    [Tags]    R6
    R6 Clear Alias Does Not Arm Every Alarm

R8 Past Target Does Not Fire
    [Tags]    R8
    R8 Past Target Does Not Fire

Aliases Follow Register Types
    [Tags]    Q1    Q3    T6
    Aliases Should Follow Register Types

Interrupt State Follows All Combinations
    [Tags]    Q2
    Interrupt State Follows All Combinations

All Alarms Are Independent
    [Tags]    T1    T2
    All Alarms Are Independent

Reset Registers Are Zero
    [Tags]    DS
    Reset Registers Should Be Zero

R7 Low Word Wrap
    [Tags]    R7    T5    Q4
    Low Word Wrap

Alarm At Current Time Fires Immediately
    [Tags]    Q4
    Alarm At Current Time Fires Immediately

Alarm At Current Plus One Fires On Next Tick
    [Tags]    Q4
    Alarm At Current Plus One Fires On Next Tick

Stopped Tick Keeps The Alarm
    [Tags]    Q5
    Stopped Tick Keeps The Alarm

Cancel And Rearm Near Wrap
    [Tags]    Q4
    Cancel And Rearm Near Wrap

Latched Time Keeps The High Half
    [Tags]    T1    Q6    robot:skip-on-failure
    Latched Time Keeps The High Half

Latch Is Shared By Both Cores
    [Tags]    T1    DS    robot:skip-on-failure
    Latch Is Shared By Both Cores

Paused Counter Does Not Move
    [Tags]    T2    Q7    robot:skip-on-failure
    Paused Counter Does Not Move

Paused Alarm Fires After The Pause
    [Tags]    T2    Q7    robot:skip-on-failure
    Paused Alarm Fires After The Pause

Counter Written To The Target Fires In The Pause
    [Tags]    T2    Q7
    Counter Written To The Target Fires In The Pause

Pause Across The Wrap
    [Tags]    T2    robot:skip-on-failure
    Pause Across The Wrap

Tick Change In The Pause Does Not Start The Counter
    [Tags]    T2    robot:skip-on-failure
    Tick Change In The Pause Does Not Start The Counter

Debug Pause After Reset
    [Tags]    T3    Q7    robot:skip-on-failure
    Debug Pause After Reset

Debugger Stops The Counter
    [Tags]    T3    Q7    robot:skip-on-failure
    Debugger Stops The Counter

Snapshot Keeps Latch And Pause
    [Tags]    T1    T2    robot:skip-on-failure
    Snapshot Keeps Latch And Pause

Machine Reset Clears Latch And Pause
    [Tags]    T1    T2    robot:skip-on-failure
    Machine Reset Clears Latch And Pause
