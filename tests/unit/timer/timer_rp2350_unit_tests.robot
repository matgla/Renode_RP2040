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
${TIMER1_BASE}      0x400b8000
${TIMER1}           timer1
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
    # TICKS Timer0 and Timer1: ENABLE, CYCLES = 12, so 12 MHz / 12 = 1 MHz.
    Write Register    ${TICKS_BASE}    0x18    1
    Write Register    ${TICKS_BASE}    0x1c    12
    Write Register    ${TICKS_BASE}    0x24    1
    Write Register    ${TICKS_BASE}    0x28    12
    Execute Command    sysbus.timer1 Reset

Stop Timer Tick
    Write Register    ${TICKS_BASE}    0x18    0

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

Timer0 And Timer1 Are Independent
    [Tags]    DS
    Write Register    ${TIMER_BASE}    ${INTE}    0x1
    Write Register    ${TIMER1_BASE}    ${INTE}    0x1
    Arm Alarm Relative    ${ALARM0}    100
    ${now1}=    Read Register    ${TIMER1_BASE}    ${TIMERAWL}
    ${target1}=    Evaluate    (int("${now1}", 0) + 1000) & 0xffffffff
    Write Register    ${TIMER1_BASE}    ${ALARM0}    ${target1}
    Run For    0.0002
    Timer Register Should Be    ${INTR}    0x1
    ${value}=    Read Register    ${TIMER1_BASE}    ${INTR}
    Should Be Equal As Integers    ${value}    0
    Timer Irq Should Be    0    True
    ${state}=    Execute Command    sysbus.${TIMER1} IRQ0 IsSet
    Should Be Equal As Strings    ${state.strip()}    False
    Run For    0.001
    ${value}=    Read Register    ${TIMER1_BASE}    ${INTR}
    Should Be Equal As Integers    ${value}    0x1
    ${state}=    Execute Command    sysbus.${TIMER1} IRQ0 IsSet
    Should Be Equal As Strings    ${state.strip()}    True

Timer1 Irqs Reach Nvic
    [Tags]    DS
    # Clear pending bits 4-7 before forcing all four timer1 alarm IRQs.
    Execute Command    sysbus WriteDoubleWord 0xe000e280 0xf0 sysbus.cpu0
    Write Register    ${TIMER1_BASE}    ${INTF}    0xf
    ${pending}=    Execute Command    sysbus ReadDoubleWord 0xe000e200 sysbus.cpu0
    FOR    ${irq}    IN RANGE    4
        ${bit}=    Evaluate    (int("${pending.strip()}", 0) >> (4 + ${irq})) & 1
        Should Be Equal As Integers    ${bit}    1    timer1 IRQ ${irq} reaches NVIC ${4 + ${irq}}
    END
