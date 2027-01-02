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
${DBGPAUSE}         0x2c
${PAUSE}            0x30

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
    RETURN    ${actual_target}

# --- Reproductions from PLAN_timer.txt section 4.1 ---
# Expected values come from tests/hardware/timer_questions (RP2350) and the datasheet.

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
    # Alarm 0 really fires first. Clear its interrupt, so IRQ0 can only come
    # back if cancelling alarm 1 arms alarm 0 again (T1).
    Write Register    ${TIMER_BASE}    ${INTE}    0x1
    Arm Alarm Relative    ${ALARM0}    100
    Run For    0.0002
    Write Register    ${TIMER_BASE}    ${INTR}    0x1
    Timer Irq Should Be    0    False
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
    # Q4, measured on RP2350: the alarm stays armed until the next match.
    Timer Register Should Be    ${ARMED}    0x1

# --- Additional register, alias and low-word tests from PLAN_timer.txt ---

Set Quantum
    [Arguments]    ${seconds}
    Execute Command    emulation SetGlobalQuantum "${seconds}"

Reset Timer
    Execute Command    sysbus.${TIMER} Reset

Set Counter
    [Arguments]    ${high}    ${low}
    Write Register    ${TIMER_BASE}    ${TIMELW}    ${low}
    Write Register    ${TIMER_BASE}    ${TIMEHW}    ${high}

Arm All Far
    ${now}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    ${target}=    Evaluate    (int("${now}", 0) + 0x100000) & 0xffffffff
    Write Register    ${TIMER_BASE}    ${ALARM0}    ${target}
    Write Register    ${TIMER_BASE}    ${ALARM1}    ${target}
    Write Register    ${TIMER_BASE}    ${ALARM2}    ${target}
    Write Register    ${TIMER_BASE}    ${ALARM3}    ${target}

Fire All
    # Leave INTR = 0xf with both masking and forcing disabled.
    Reset Timer
    Set Quantum    0.000001
    ${now}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    ${target}=    Evaluate    (int("${now}", 0) + 1) & 0xffffffff
    Write Register    ${TIMER_BASE}    ${ALARM0}    ${target}
    Write Register    ${TIMER_BASE}    ${ALARM1}    ${target}
    Write Register    ${TIMER_BASE}    ${ALARM2}    ${target}
    Write Register    ${TIMER_BASE}    ${ALARM3}    ${target}
    Run For    0.000003

Aliases Should Follow Register Types
    # ARMED: plain zero changes nothing; a plain write and all three aliases
    # disarm the named alarms, also SET (Q1, measured on RP2350).
    FOR    ${alias}    ${write}    ${expected}    IN
    ...    0x0000    0x0    0xf
    ...    0x0000    0x5    0xa
    ...    0x2000    0x5    0xa
    ...    0x1000    0x5    0xa
    ...    0x3000    0x5    0xa
        Reset Timer
        Arm All Far
        ${offset}=    Evaluate    hex(${ARMED} + ${alias})
        Write Register    ${TIMER_BASE}    ${offset}    ${write}
        Timer Register Should Be    ${ARMED}    ${expected}
    END

    # INTR: XOR and CLEAR clear the named bits, SET clears nothing (Q3, measured
    # on RP2350).
    FOR    ${alias}    ${write}    ${expected}    IN
    ...    0x0000    0x0    0xf
    ...    0x0000    0x5    0xa
    ...    0x2000    0x5    0xf
    ...    0x1000    0x5    0xa
    ...    0x3000    0x5    0xa
        Fire All
        ${offset}=    Evaluate    hex(${INTR} + ${alias})
        Write Register    ${TIMER_BASE}    ${offset}    ${write}
        Timer Register Should Be    ${INTR}    ${expected}
    END

    Rw Aliases Should Work    ${INTE}
    Rw Aliases Should Work    ${INTF}

    # INTS is read-only, including through its aliases.
    Reset Timer
    Write Register    ${TIMER_BASE}    ${INTE}    0x5
    Write Register    ${TIMER_BASE}    ${INTF}    0xa
    FOR    ${alias}    IN    0x0    0x1000    0x2000    0x3000
        ${offset}=    Evaluate    hex(${INTS} + ${alias})
        Write Register    ${TIMER_BASE}    ${offset}    0xf
        Timer Register Should Be    ${INTS}    0xa
    END

Rw Aliases Should Work
    [Arguments]    ${register}
    # INTE and INTF are ordinary RW registers.
    FOR    ${alias}    ${expected}    IN
    ...    0x0000    0xa
    ...    0x2000    0xf
    ...    0x1000    0xf
    ...    0x3000    0x5
        Reset Timer
        Write Register    ${TIMER_BASE}    ${register}    0x5
        ${offset}=    Evaluate    hex(${register} + ${alias})
        Write Register    ${TIMER_BASE}    ${offset}    0xa
        Timer Register Should Be    ${register}    ${expected}
    END

Interrupt Combination Should Be
    [Arguments]    ${alarm}    ${raw}    ${enable}    ${force}
    Reset Timer
    Set Quantum    0.000001
    ${bit}=    Evaluate    hex(1 << ${alarm})
    ${alarm_offset}=    Evaluate    hex(0x10 + 4 * ${alarm})
    IF    ${raw}
        Arm Alarm Relative    ${alarm_offset}    1
        Run For    0.000003
    END
    IF    ${enable}
        Write Register    ${TIMER_BASE}    ${INTE}    ${bit}
    ELSE
        Write Register    ${TIMER_BASE}    ${INTE}    0
    END
    IF    ${force}
        Write Register    ${TIMER_BASE}    ${INTF}    ${bit}
    ELSE
        Write Register    ${TIMER_BASE}    ${INTF}    0
    END
    ${raw_expected}=    Evaluate    ${raw} << ${alarm}
    ${expected}=    Evaluate    ((${raw} & ${enable}) | ${force}) << ${alarm}
    ${irq_expected}=    Evaluate    str(bool(((${raw} & ${enable}) | ${force})))
    Timer Register Should Be    ${INTR}    ${raw_expected}
    Timer Register Should Be    ${INTS}    ${expected}
    Timer Irq Should Be    ${alarm}    ${irq_expected}

Interrupt State Follows All Combinations
    # Eight raw/enable/forced combinations for each of the four alarms (Q2).
    FOR    ${alarm}    IN RANGE    4
        FOR    ${bits}    IN RANGE    8
            ${raw}=    Evaluate    (${bits} >> 2) & 1
            ${enable}=    Evaluate    (${bits} >> 1) & 1
            ${force}=    Evaluate    ${bits} & 1
            Interrupt Combination Should Be    ${alarm}    ${raw}    ${enable}    ${force}
        END
    END

All Alarms Are Independent
    Reset Timer
    Set Quantum    0.000001
    ${now}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    ${target}=    Evaluate    (int("${now}", 0) + 100) & 0xffffffff
    Write Register    ${TIMER_BASE}    ${ALARM0}    ${target}
    Write Register    ${TIMER_BASE}    ${ALARM1}    ${target}
    Write Register    ${TIMER_BASE}    ${ALARM2}    ${target}
    Write Register    ${TIMER_BASE}    ${ALARM3}    ${target}
    Run For    0.0002
    Timer Register Should Be    ${INTR}    0xf
    Timer Register Should Be    ${ARMED}    0
    FOR    ${alarm}    IN    ${ALARM0}    ${ALARM1}    ${ALARM2}    ${ALARM3}
        Timer Register Should Be    ${alarm}    ${target}
    END

    # Cancel alarm 1 without reviving alarm 0, then re-arm alarm 1.
    Write Register    ${TIMER_BASE}    ${INTR}    0xf
    Arm Alarm Relative    ${ALARM0}    1000
    ${target1}=    Arm Alarm Relative    ${ALARM1}    2000
    Write Register    ${TIMER_BASE}    ${ARMED}    0x2
    Timer Register Should Be    ${ARMED}    0x1
    # A cancelled alarm keeps its target (Q4).
    Timer Register Should Be    ${ALARM1}    ${target1}
    Run For    0.0015
    Timer Register Should Be    ${INTR}    0x1
    Timer Register Should Be    ${ARMED}    0
    Write Register    ${TIMER_BASE}    ${INTR}    0x1
    Arm Alarm Relative    ${ALARM1}    1000
    Run For    0.0012
    Timer Register Should Be    ${INTR}    0x2
    Timer Register Should Be    ${ARMED}    0

Reset Registers Should Be Zero
    Fire All
    Write Register    ${TIMER_BASE}    ${INTE}    0xf
    Write Register    ${TIMER_BASE}    ${INTF}    0xf
    Reset Timer
    FOR    ${register}    IN    ${ARMED}    ${INTR}    ${INTE}    ${INTF}    ${INTS}    ${ALARM0}    ${ALARM1}    ${ALARM2}    ${ALARM3}
        Timer Register Should Be    ${register}    0
    END
    FOR    ${irq}    IN RANGE    4
        Timer Irq Should Be    ${irq}    False
    END

Low Word Wrap
    Set Quantum    0.000001
    Set Counter    0    0xfffffff0
    Write Register    ${TIMER_BASE}    ${ALARM0}    0x10
    Run For    0.000016
    Timer Register Should Be    ${INTR}    0
    Timer Register Should Be    ${ARMED}    0x1
    Run For    0.000016
    Timer Register Should Be    ${INTR}    0x1
    Timer Register Should Be    ${ARMED}    0
    Timer Register Should Be    ${ALARM0}    0x10

Alarm At Current Time Fires Immediately
    # Q4, measured on RP2350: a target equal to the counter fires at the write,
    # also with the timer paused.
    Set Quantum    0.000001
    Set Counter    0    0x2000
    ${now}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Write Register    ${TIMER_BASE}    ${ALARM0}    ${now}
    Timer Register Should Be    ${ALARM0}    ${now}
    Timer Register Should Be    ${ARMED}    0
    Timer Register Should Be    ${INTR}    0x1

Alarm At Current Plus One Fires On Next Tick
    Set Quantum    0.000001
    Set Counter    0    0x2000
    Write Register    ${TIMER_BASE}    ${ALARM0}    0x2001
    Timer Register Should Be    ${ARMED}    0x1
    Timer Register Should Be    ${INTR}    0
    Run For    0.000001
    Timer Register Should Be    ${ARMED}    0
    Timer Register Should Be    ${INTR}    0x1

Stopped Tick Keeps The Alarm
    # Q5, measured on RP2350: without the tick the counter stops and the alarm
    # stays armed; after a restart it counts on and fires.
    Arm Alarm Relative    ${ALARM0}    1000
    Stop Timer Tick
    ${actual_before}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Run For    0.002
    Timer Register Should Be    ${TIMERAWL}    ${actual_before}
    Timer Register Should Be    ${ARMED}    0x1
    Timer Register Should Be    ${INTR}    0
    Configure Timer Tick
    Run For    0.0011
    Timer Register Should Be    ${ARMED}    0
    Timer Register Should Be    ${INTR}    0x1

Cancel And Rearm Near Wrap
    Set Quantum    0.000001
    Set Counter    0    0xfffffff0
    Arm Alarm Relative    ${ALARM0}    16
    Write Register    ${TIMER_BASE}    ${ARMED}    0x1
    Run For    0.000020
    Timer Register Should Be    ${INTR}    0
    Timer Register Should Be    ${ARMED}    0
    Arm Alarm Relative    ${ALARM0}    10
    Run For    0.000020
    Timer Register Should Be    ${INTR}    0x1
    Timer Register Should Be    ${ARMED}    0

# --- PLAN_unique_id_timer_latch.txt ---
# Expected values were measured on RP2350 with tests/hardware/id_questions.

Latched Time Keeps The High Half
    # Q6: TIMELR keeps the high half for TIMEHR, also over a wrap and a write of the counter
    Set Counter    5    0xfffffff0
    Timer Register Should Be    ${TIMEHR}    0
    Timer Register Should Be    ${TIMELR}    0xfffffff0
    Run For    0.0002
    Timer Register Should Be    ${TIMERAWH}    6
    Timer Register Should Be    ${TIMEHR}    5
    Timer Register Should Be    ${TIMEHR}    5
    Read Register    ${TIMER_BASE}    ${TIMELR}
    Timer Register Should Be    ${TIMEHR}    6
    Set Counter    9    0
    Timer Register Should Be    ${TIMEHR}    6
    Reset Timer
    Timer Register Should Be    ${TIMEHR}    0

Latch Is Shared By Both Cores
    # There is one latch: TIMELR on core 1 replaces the value that core 0 has latched
    Set Counter    5    0xfffffff0
    Execute Command    sysbus ReadDoubleWord ${{ hex(int($TIMER_BASE, 0) + 0x0c) }} sysbus.cpu0
    Run For    0.0002
    Execute Command    sysbus ReadDoubleWord ${{ hex(int($TIMER_BASE, 0) + 0x0c) }} sysbus.cpu1
    ${high}=    Execute Command    sysbus ReadDoubleWord ${{ hex(int($TIMER_BASE, 0) + 0x08) }} sysbus.cpu0
    Should Be Equal As Integers    ${high.strip()}    6

Paused Counter Does Not Move
    # Q7: PAUSE has one bit. TIMELR and TIMERAWL stop, INTF works
    Run For    0.0002
    Write Register    ${TIMER_BASE}    ${PAUSE}    0xffffffff
    Timer Register Should Be    ${PAUSE}    1
    ${before}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Run For    0.0005
    Timer Register Should Be    ${TIMERAWL}    ${before}
    Timer Register Should Be    ${TIMELR}    ${before}
    Write Register    ${TIMER_BASE}    ${INTF}    2
    Timer Register Should Be    ${INTS}    2
    Timer Irq Should Be    1    True
    Write Register    ${TIMER_BASE}    ${PAUSE}    0
    Run For    0.0005
    Timer Register Should Be    ${TIMERAWL}    ${{ int($before, 0) + 500 }}

Paused Alarm Fires After The Pause
    # Q7: an alarm armed before the pause, and one armed in the pause
    Arm Alarm Relative    ${ALARM0}    50
    Write Register    ${TIMER_BASE}    ${PAUSE}    1
    Arm Alarm Relative    ${ALARM1}    100
    Run For    0.0005
    Timer Register Should Be    ${INTR}    0
    Timer Register Should Be    ${ARMED}    3
    Write Register    ${TIMER_BASE}    ${PAUSE}    0
    Run For    0.00007
    Timer Register Should Be    ${INTR}    1
    Timer Register Should Be    ${ARMED}    2
    Run For    0.00005
    Timer Register Should Be    ${INTR}    3
    Timer Register Should Be    ${ARMED}    0

Counter Written To The Target Fires In The Pause
    # Q7
    Write Register    ${TIMER_BASE}    ${PAUSE}    1
    Write Register    ${TIMER_BASE}    ${ALARM0}    0x5000
    Timer Register Should Be    ${INTR}    0
    Set Counter    0    0x5000
    Timer Register Should Be    ${INTR}    1

Pause Across The Wrap
    Set Counter    5    0xfffffff0
    Write Register    ${TIMER_BASE}    ${ALARM0}    0x20
    Write Register    ${TIMER_BASE}    ${PAUSE}    1
    Run For    0.0005
    Timer Register Should Be    ${TIMERAWH}    5
    Timer Register Should Be    ${INTR}    0
    Write Register    ${TIMER_BASE}    ${PAUSE}    0
    Run For    0.00003
    Timer Register Should Be    ${TIMERAWH}    6
    Timer Register Should Be    ${INTR}    0
    Run For    0.00003
    Timer Register Should Be    ${INTR}    1

Tick Change In The Pause Does Not Start The Counter
    Write Register    ${TIMER_BASE}    ${PAUSE}    1
    ${before}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Stop Timer Tick
    Configure Timer Tick
    Run For    0.0005
    Timer Register Should Be    ${TIMERAWL}    ${before}

Debug Pause After Reset
    # Q7: bit 0 has no function but is there, too
    Timer Register Should Be    ${DBGPAUSE}    0x7
    Write Register    ${TIMER_BASE}    ${DBGPAUSE}    0
    Timer Register Should Be    ${DBGPAUSE}    0
    Write Register    ${TIMER_BASE}    ${DBGPAUSE}    0xffffffff
    Timer Register Should Be    ${DBGPAUSE}    0x7

Debugger Stops The Counter
    # Q7: a core stopped by the debugger pauses the counter when its bit is set. DBG1 is the datasheet
    Run Cores In A Loop
    Run For    0.001
    Counter Should Move With A Stopped Core    0    0x7    False
    Counter Should Move With A Stopped Core    0    0x2    False
    Counter Should Move With A Stopped Core    0    0x5    True
    Counter Should Move With A Stopped Core    1    0x4    False
    Counter Should Move With A Stopped Core    1    0x3    True

Counter Should Move With A Stopped Core
    [Arguments]    ${core}    ${pause}    ${moves}
    Write Register    ${TIMER_BASE}    ${DBGPAUSE}    ${pause}
    Execute Command    emulation SingleStepBlocking false
    Execute Command    sysbus.cpu${core} DebuggerConnected True
    Execute Command    sysbus.cpu${core} ExecutionMode SingleStep
    Run For    0.001
    ${before}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Run For    0.001
    ${after}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Should Be Equal    ${{ $after != $before }}    ${{ $moves == "True" }}    core ${core}, DBGPAUSE ${pause}
    Execute Command    sysbus.cpu${core} ExecutionMode Continuous
    Execute Command    sysbus.cpu${core} DebuggerConnected False
    Run For    0.001
    ${before}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Run For    0.001
    ${after}=    Read Register    ${TIMER_BASE}    ${TIMERAWL}
    Should Be Equal As Integers    ${{ int($after, 0) - int($before, 0) }}    1000    core ${core} runs again

# Renode reports a stop by the debugger only for a core that runs
Run Cores In A Loop
    Execute Command    sysbus WriteDoubleWord 0x20010000 0xe7fee7fe
    FOR    ${core}    IN    0    1
        Execute Command    cpu${core} PC 0x20010000
        Execute Command    cpu${core} IsHalted false
    END

Snapshot Keeps Latch And Pause
    Set Counter    5    0x100
    Read Register    ${TIMER_BASE}    ${TIMELR}
    Write Register    ${TIMER_BASE}    ${PAUSE}    1
    Write Register    ${TIMER_BASE}    ${DBGPAUSE}    2
    Set Counter    6    0x200
    ${path}=    Allocate Temporary File
    Execute Command    Save @${path}
    Execute Command    Clear
    Execute Command    Load @${path}
    Execute Command    mach set 0
    Timer Register Should Be    ${TIMEHR}    5
    Timer Register Should Be    ${PAUSE}    1
    Timer Register Should Be    ${DBGPAUSE}    2
    Run For    0.0005
    Timer Register Should Be    ${TIMERAWL}    0x200
    Timer Register Should Be    ${TIMERAWH}    6
    Write Register    ${TIMER_BASE}    ${PAUSE}    0
    Run For    0.0001
    Timer Register Should Be    ${TIMERAWL}    ${{ 0x200 + 100 }}

Machine Reset Clears Latch And Pause
    Set Counter    5    0
    Read Register    ${TIMER_BASE}    ${TIMELR}
    Write Register    ${TIMER_BASE}    ${PAUSE}    1
    Write Register    ${TIMER_BASE}    ${DBGPAUSE}    0
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Timer Register Should Be    ${TIMEHR}    0
    Timer Register Should Be    ${PAUSE}    0
    Timer Register Should Be    ${DBGPAUSE}    0x7
