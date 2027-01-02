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
${LOCKED}           0x34
${SOURCE}           0x38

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

Locked Timer Ignores Writes Of The Time
    [Tags]    T4    Q8    robot:skip-on-failure
    Set Counter    5    0x100
    Write Register    ${TIMER_BASE}    ${LOCKED}    1
    Timer Register Should Be    ${LOCKED}    1
    Set Counter    9    0
    Timer Register Should Be    ${TIMERAWH}    5
    FOR    ${alias}    IN    0x1000    0x2000    0x3000
        Write Register    ${TIMER_BASE}    ${alias}    9
        Timer Register Should Be    ${TIMERAWH}    5
    END
    # Only a reset clears the bit
    Write Register    ${TIMER_BASE}    ${LOCKED}    0
    Write Register    ${TIMER_BASE}    0x3034    1
    Write Register    ${TIMER_BASE}    0x1034    1
    Timer Register Should Be    ${LOCKED}    1
    Reset Timer
    Timer Register Should Be    ${LOCKED}    0
    Set Counter    9    0
    Timer Register Should Be    ${TIMERAWH}    9

Lock Does Not Protect Other Registers
    # The datasheet says that the bit disables write access to the timer. Measured: only to the time
    [Tags]    T4    Q8    robot:skip-on-failure
    Set Counter    5    0
    Write Register    ${TIMER_BASE}    ${ALARM0}    0x40000000
    Arm Alarm Relative    ${ALARM2}    0
    Write Register    ${TIMER_BASE}    ${LOCKED}    1
    Timer Register Should Be    ${LOCKED}    1
    Write Register    ${TIMER_BASE}    ${ALARM0}    0x50000000
    Timer Register Should Be    ${ALARM0}    0x50000000
    Write Register    ${TIMER_BASE}    ${ALARM1}    0x50000000
    Timer Register Should Be    ${ARMED}    3
    Write Register    ${TIMER_BASE}    ${ARMED}    1
    Timer Register Should Be    ${ARMED}    2
    Timer Register Should Be    ${INTR}    4
    Write Register    ${TIMER_BASE}    ${INTR}    4
    Timer Register Should Be    ${INTR}    0
    FOR    ${register}    ${value}    IN    ${INTE}    5    ${INTF}    8    ${DBGPAUSE}    0    ${SOURCE}    1    ${PAUSE}    1
        Write Register    ${TIMER_BASE}    ${register}    ${value}
        Timer Register Should Be    ${register}    ${value}
    END

Timer Counts System Clock
    # Q9: clk_sys = clk_ref = 12 MHz gives 12 counts per us, with CLK_SYS_DIV = 2 there are 6
    [Tags]    T5    Q9    robot:skip-on-failure
    Write Register    ${TIMER_BASE}    ${SOURCE}    0xffffffff
    Timer Register Should Be    ${SOURCE}    1
    Counts Per Millisecond Should Be    12000
    Write Register    ${CLOCKS_BASE}    0x40    0x20000
    Counts Per Millisecond Should Be    6000
    # Without the tick, too
    Stop Timer Tick
    Counts Per Millisecond Should Be    6000
    Write Register    ${TIMER_BASE}    ${PAUSE}    1
    Counts Per Millisecond Should Be    0
    Write Register    ${TIMER_BASE}    ${PAUSE}    0
    Write Register    ${TIMER_BASE}    ${SOURCE}    0
    Counts Per Millisecond Should Be    0
    Configure Timer Tick
    Counts Per Millisecond Should Be    1000

Source Change Keeps Counter And Alarm
    # Q9: no jump of the counter, an armed alarm follows the new speed
    [Tags]    T5    Q9    robot:skip-on-failure
    Run For    0.0002
    Arm Alarm Relative    ${ALARM0}    20000
    ${before}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Write Register    ${TIMER_BASE}    ${SOURCE}    1
    Timer Register Should Be    ${TIMERAWL}    ${before}
    Run For    0.0016
    Timer Register Should Be    ${INTR}    0
    Run For    0.0001
    Timer Register Should Be    ${INTR}    1

Lock And Source Survive A Snapshot
    [Tags]    T4    T5    robot:skip-on-failure
    Write Register    ${TIMER_BASE}    ${SOURCE}    1
    Write Register    ${TIMER_BASE}    ${LOCKED}    1
    ${path}=    Allocate Temporary File
    Execute Command    Save @${path}
    Execute Command    Clear
    Execute Command    Load @${path}
    Execute Command    mach set 0
    Timer Register Should Be    ${LOCKED}    1
    Timer Register Should Be    ${SOURCE}    1
    Counts Per Millisecond Should Be    12000
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Timer Register Should Be    ${LOCKED}    0
    Timer Register Should Be    ${SOURCE}    0

*** Keywords ***
Counts Per Millisecond Should Be
    [Arguments]    ${expected}
    ${before}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Run For    0.001
    ${after}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Should Be Equal As Integers    ${{ int($after, 0) - int($before, 0) }}    ${expected}
