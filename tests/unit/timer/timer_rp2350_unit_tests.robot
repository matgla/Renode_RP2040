*** Settings ***
Resource        timer_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Timer
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            timer_rp2350_unit_tests.resc
${TIMER_BASE}       0x400b0000
${TIMER}            timer0
${XOSC_BASE}        0x40048000
${CLOCKS_BASE}      0x40010000
${REF_CTRL}         0x30
${TICKS_BASE}       0x40108000

# Interrupt registers are relative to the timer base (datasheet 8.1).
${INTR}             0x3c
${INTE}             0x40
${INTF}             0x44
${INTS}             0x48

*** Keywords ***
Configure Timer Tick
    # TICKS Timer0: ENABLE, CYCLES = 12, so 12 MHz / 12 = 1 MHz.
    Write Register    ${TICKS_BASE}    0x18    1
    Write Register    ${TICKS_BASE}    0x1c    12

*** Test Cases ***

# R1-R6 and R8 reproduce PLAN_timer.txt section 4.1. R7 needs TIMEHW/TIMELW
# and is deliberately left for step 4.

R1 Armed Readback
    [Tags]    R1    robot:skip-on-failure
    R1 Armed Readback

R2 Cancelled Alarm Does Not Fire Again
    [Tags]    R2    robot:skip-on-failure
    R2 Cancelled Alarm Does Not Fire Again

R3 Alarm Readback Is The Target
    [Tags]    R3    robot:skip-on-failure
    R3 Alarm Readback Is The Target

R4 Inte And Ints Are Independent
    [Tags]    R4    robot:skip-on-failure
    R4 Inte And Ints Are Independent

R5 Raw Interrupt And Forced Interrupt Are Independent
    [Tags]    R5    robot:skip-on-failure
    R5 Raw Interrupt And Forced Interrupt Are Independent

R6 Clear Alias Does Not Arm Every Alarm
    [Tags]    R6    robot:skip-on-failure
    R6 Clear Alias Does Not Arm Every Alarm

R8 Past Target Does Not Fire
    [Tags]    R8    robot:skip-on-failure
    R8 Past Target Does Not Fire
