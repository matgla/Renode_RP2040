*** Variables ***

# Timer registers shared by RP2040 and RP2350. The interrupt block is
# chip-specific and is defined in the two suite files.
${ALARM0}           0x10
${ALARM1}           0x14
${ALARM2}           0x18
${ALARM3}           0x1c
${ARMED}            0x20
${TIMEHW}           0x00
${TIMELW}           0x04
${TIMEHR}           0x08
${TIMELR}           0x0c
${TIMERAWH}         0x24
${TIMERAWL}         0x28

*** Keywords ***

# Shared helpers for the timer suites. Each suite defines ${SETUP},
# ${TIMER_BASE}, ${TIMER}, ${XOSC_BASE}, ${CLOCKS_BASE}, ${REF_CTRL} and
# ${INTR}/${INTE}/${INTF}/${INTS}. Configure Timer Tick is chip-specific.
# Local result variables use actual_ so they cannot overwrite register names
# (Robot variable names are case-insensitive).

Prepare Timer
    Execute Command    include @${CURDIR}/${SETUP}
    # Use the 12 MHz crystal as clk_ref and make the timer tick 1 MHz.
    Write Register    ${XOSC_BASE}    0x00    0xfabaa0
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Configure Timer Tick
    Execute Command    sysbus.${TIMER} Reset

Read Register
    [Arguments]    ${base}    ${offset}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    ${value}=    Execute Command    sysbus ReadDoubleWord ${address}
    RETURN    ${value.strip()}

Write Register
    [Arguments]    ${base}    ${offset}    ${value}
    ${address}=    Evaluate    hex(int("${base}", 0) + int("${offset}", 0))
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Timer Register Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=    Read Register    ${TIMER_BASE}    ${offset}
    Should Be Equal As Integers    ${value}    ${expected}

Timer Irq Should Be
    [Arguments]    ${irq}    ${expected}
    ${state}=    Execute Command    sysbus.${TIMER} IRQ${irq} IsSet
    Should Be Equal As Strings    ${state.strip()}    ${expected}    IRQ ${irq}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

Arm Alarm Relative
    [Arguments]    ${alarm}    ${delta}
    ${actual_now}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    ${actual_target}=    Evaluate    (int("${actual_now}", 0) + ${delta}) & 0xffffffff
    Write Register    ${TIMER_BASE}    ${alarm}    ${actual_target}

# --- Reproductions from PLAN_timer.txt section 4.1 ---
# Expected values are the datasheet/Q1-Q4 defaults, not values of the old model.

R1 Armed Readback
    Arm Alarm Relative    ${ALARM0}    1000
    Arm Alarm Relative    ${ALARM1}    2000
    ${actual_armed_initial}=    Read Register    ${TIMER_BASE}    ${ARMED}
    Write Register    ${TIMER_BASE}    ${ARMED}    0x1
    ${actual_armed_after}=    Read Register    ${TIMER_BASE}    ${ARMED}
    Log    R1 initial ARMED=${actual_armed_initial}; expected 0x3
    Log    R1 after cancelling alarm 0 ARMED=${actual_armed_after}; expected 0x2
    Should Be Equal As Integers    ${actual_armed_initial}    0x3
    Should Be Equal As Integers    ${actual_armed_after}    0x2

R2 Cancelled Alarm Does Not Fire Again
    Write Register    ${TIMER_BASE}    ${INTE}    0x1
    Arm Alarm Relative    ${ALARM0}    100
    Run For    0.0002
    Arm Alarm Relative    ${ALARM1}    10000
    Write Register    ${TIMER_BASE}    ${ARMED}    0x2
    Run For    0.0002
    ${actual_intr}=    Read Register    ${TIMER_BASE}    ${INTR}
    ${actual_irq}=    Execute Command    sysbus.${TIMER} IRQ0 IsSet
    Log    R2 INTR=${actual_intr}, IRQ0=${actual_irq.strip()}; expected INTR=0 and IRQ0=False
    Timer Register Should Be    ${INTR}    0
    Timer Irq Should Be    0    False

R3 Alarm Readback Is The Target
    Run For    0.0002
    Write Register    ${TIMER_BASE}    ${ALARM2}    0x12345678
    ${actual_alarm}=    Read Register    ${TIMER_BASE}    ${ALARM2}
    ${actual_now}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Log    R3 ALARM2=${actual_alarm}, TIMERAWL=${actual_now}; expected ALARM2=0x12345678
    Timer Register Should Be    ${ALARM2}    0x12345678

R4 Inte And Ints Are Independent
    Write Register    ${TIMER_BASE}    ${INTE}    0xf
    Write Register    ${TIMER_BASE}    ${INTE}    0x1
    Arm Alarm Relative    ${ALARM0}    100
    Arm Alarm Relative    ${ALARM1}    200
    Run For    0.0005
    ${actual_ints}=    Read Register    ${TIMER_BASE}    ${INTS}
    Log    R4 INTS=${actual_ints}; expected 0x1
    Timer Register Should Be    ${INTS}    0x1

R5 Raw Interrupt And Forced Interrupt Are Independent
    # INTE is zero after the timer reset. Do not write zero here: the old
    # callback enables every alarm on any INTE write.
    Arm Alarm Relative    ${ALARM0}    100
    Run For    0.0002
    ${actual_intr_before}=    Read Register    ${TIMER_BASE}    ${INTR}
    ${actual_irq_before}=    Execute Command    sysbus.${TIMER} IRQ0 IsSet
    Write Register    ${TIMER_BASE}    ${INTE}    0x1
    ${actual_irq_enabled}=    Execute Command    sysbus.${TIMER} IRQ0 IsSet
    Write Register    ${TIMER_BASE}    ${INTF}    0x1
    Write Register    ${TIMER_BASE}    ${INTR}    0x1
    ${actual_ints}=    Read Register    ${TIMER_BASE}    ${INTS}
    ${actual_irq_after}=    Execute Command    sysbus.${TIMER} IRQ0 IsSet
    Log    R5 before: INTR=${actual_intr_before}, IRQ0=${actual_irq_before.strip()}; after INTE: IRQ0=${actual_irq_enabled.strip()}; final: INTS=${actual_ints}, IRQ0=${actual_irq_after.strip()}
    Should Be Equal As Integers    ${actual_intr_before}    0x1
    Should Be Equal As Strings    ${actual_irq_before.strip()}    False
    Should Be Equal As Strings    ${actual_irq_enabled.strip()}    True
    Timer Register Should Be    ${INTS}    0x1
    Timer Irq Should Be    0    True

R6 Clear Alias Does Not Arm Every Alarm
    Arm Alarm Relative    ${ALARM0}    1000
    Arm Alarm Relative    ${ALARM1}    2000
    ${actual_clear_offset}=    Evaluate    hex(0x3000 + int("${ARMED}", 0))
    Write Register    ${TIMER_BASE}    ${actual_clear_offset}    0x1
    ${actual_armed}=    Read Register    ${TIMER_BASE}    ${ARMED}
    Log    R6 ARMED after CLEAR alias=${actual_armed}; expected 0x2
    Timer Register Should Be    ${ARMED}    0x2

R8 Past Target Does Not Fire
    # The old INTR register is write-only. Enable INTE so the same past-target
    # bug is also observable on IRQ0; hardware must leave both INTR and IRQ0 clear.
    Write Register    ${TIMER_BASE}    ${INTE}    0x1
    Run For    0.0002
    ${actual_now}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    ${actual_target}=    Evaluate    (int("${actual_now}", 0) - 100) & 0xffffffff
    Write Register    ${TIMER_BASE}    ${ALARM0}    ${actual_target}
    Run For    0.001
    ${actual_intr}=    Read Register    ${TIMER_BASE}    ${INTR}
    ${actual_irq}=    Execute Command    sysbus.${TIMER} IRQ0 IsSet
    Log    R8 target=${actual_target}, INTR=${actual_intr}, IRQ0=${actual_irq.strip()}; expected INTR=0 and IRQ0=False
    Timer Register Should Be    ${INTR}    0
    Timer Irq Should Be    0    False
