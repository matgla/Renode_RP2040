*** Settings ***
Resource        ../../common.resource
Library         OperatingSystem
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Powman
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

# Always-on timer in POWMAN of RP2350. Expected values come from tests/hardware/aon_questions, the question is in the
# tags, or from datasheet 12.10 (DS).

*** Variables ***
${POWMAN}           0x40100000
${XOR}              0x1000
${SET}              0x2000
${CLEAR}            0x3000
${BADPASSWD}        0x00
${WDSEL}            0x30
${EXT_TIME_REF}     0x4c
${LPOSC_INT}        0x50
${LPOSC_FRAC}       0x54
${XOSC_INT}         0x58
${XOSC_FRAC}        0x5c
${SET_TIME_63}      0x60
${SET_TIME_15}      0x6c
${READ_UPPER}       0x70
${READ_LOWER}       0x74
${ALARM_TIME_63}    0x78
${ALARM_TIME_15}    0x84
${TIMER}            0x88
${INTR}             0xe0
${INTE}             0xe4
${INTF}             0xe8
${INTS}             0xec

# Bits of TIMER
${RUN}              0x2
${CLEAR_TIME}       0x4
${ALARM_ENAB}       0x10
${ALARM}            0x40
${USE_LPOSC}        0x100
${USE_XOSC}         0x200
${USE_1KHZ}         0x400
${USE_1HZ}          0x2000

*** Keywords ***
Prepare Powman
    Execute Command    include @${CURDIR}/powman_rp2350_unit_tests.resc
    Use Crystal For Reference Clock

Use Crystal For Reference Clock
    Execute Command    sysbus WriteDoubleWord 0x40048000 0xfabaa0
    Execute Command    sysbus WriteDoubleWord 0x40010030 2

Read Powman
    [Arguments]    ${offset}
    ${address}=    Evaluate    hex(${POWMAN} + ${offset})
    ${value}=      Execute Command    sysbus ReadDoubleWord ${address}
    ${value}=      Convert To Integer    ${value.strip()}
    RETURN         ${value}

# Value is a Python expression, the password is added
Write Powman
    [Arguments]    ${offset}    ${value}    ${alias}=0
    ${address}=    Evaluate    hex(${POWMAN} + ${alias} + ${offset})
    ${data}=       Evaluate    hex(0x5afe0000 | (${value}))
    Execute Command    sysbus WriteDoubleWord ${address} ${data}

# INTE and INTF have no password
Write Powman Without Password
    [Arguments]    ${offset}    ${value}
    ${address}=    Evaluate    hex(${POWMAN} + ${offset})
    Execute Command    sysbus WriteDoubleWord ${address} ${value}

Powman Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=      Read Powman    ${offset}
    ${expected}=   Evaluate    ${expected}
    Should Be Equal As Integers    ${value}    ${expected}

Write Time
    [Arguments]    ${first}    ${time}
    FOR    ${i}    IN RANGE    4
        ${offset}=    Evaluate    ${first} + 4 * ${i}
        Write Powman    ${offset}    ((${time}) >> (48 - 16 * ${i})) & 0xffff
    END

Time Should Be
    [Arguments]    ${expected}
    ${upper}=      Read Powman    ${READ_UPPER}
    ${lower}=      Read Powman    ${READ_LOWER}
    ${time}=       Evaluate    (${upper} << 32) | ${lower}
    ${expected}=   Evaluate    ${expected}
    Should Be Equal As Integers    ${time}    ${expected}

Start Timer
    [Arguments]    ${time}    ${source}=${USE_XOSC}    ${flags}=0
    Write Time     ${SET_TIME_63}    ${time}
    Write Powman    ${TIMER}    ${RUN} | ${source} | ${flags}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

Irq Should Be
    [Arguments]    ${expected}
    ${state}=      Execute Command    sysbus.powman TimerIRQ IsSet
    Should Be Equal As Strings    ${state.strip()}    ${expected}

# IRQ 45 is bit 13 of the second word
Pending Should Be
    [Arguments]    ${core}    ${expected}
    ${pending}=    Execute Command    sysbus ReadDoubleWord 0xe000e204 sysbus.cpu${core}
    ${bit}=        Evaluate    (int("${pending.strip()}", 0) >> 13) & 1
    Should Be Equal As Integers    ${bit}    ${expected}    core ${core}

Reboot By Watchdog
    [Arguments]    ${level}
    Execute Command    sysbus WriteDoubleWord 0x40018008 0x01ffffff
    Write Powman    ${WDSEL}    ${level}
    Execute Command    sysbus WriteDoubleWord 0x40108034 12
    Execute Command    sysbus WriteDoubleWord 0x40108030 1
    Execute Command    sysbus WriteDoubleWord 0x400d8000 0x80000000
    Run For        0.0001
    Execute Command    cpu0 IsHalted true
    Execute Command    cpu1 IsHalted true

*** Test Cases ***
Registers After Reset
    [Tags]    Q1
    Powman Should Be    ${TIMER}         0
    Powman Should Be    ${LPOSC_INT}     32
    Powman Should Be    ${LPOSC_FRAC}    0xc49c
    Powman Should Be    ${XOSC_INT}      12000
    Powman Should Be    ${XOSC_FRAC}     0
    Run For        0.1
    Time Should Be    0

AON Timer Counts Milliseconds
    [Tags]    R3    Q2
    Start Timer    1000
    Time Should Be    1000
    Powman Should Be    ${TIMER}    0x10002
    Run For        0.1005
    Time Should Be    1100
    Run For        1
    Time Should Be    2100

LPOSC Is The First Source
    [Tags]    R5    Q2
    Write Time     ${SET_TIME_63}    1000
    Powman Should Be    ${TIMER}    0
    Write Powman    ${TIMER}    ${RUN}
    Powman Should Be    ${TIMER}    0x20002
    Run For        1.0005
    Time Should Be    2000

LPOSC Frequency Can Be Changed
    [Tags]    R5
    Start Timer    0    ${USE_LPOSC}
    # 16.384 kHz with the divider of 32.768 kHz
    Execute Command    sysbus.powman LposcFrequency 16384
    Run For        0.101
    Time Should Be    50

SET_TIME Is Loaded Only By A Start
    [Tags]    Q2    Q3
    Write Time     ${SET_TIME_63}    1000
    Time Should Be    0
    Write Powman    ${TIMER}    ${RUN} | ${USE_XOSC}
    Run For        0.0025
    Write Powman    ${SET_TIME_15}    0x5000
    Powman Should Be    ${SET_TIME_15}    0x5000
    Time Should Be    1002
    Write Powman    ${TIMER}    ${RUN}
    Time Should Be    1002
    Write Powman    ${TIMER}    0
    Run For        0.005
    Time Should Be    1002
    Powman Should Be    ${TIMER}    0x10000
    Write Powman    ${TIMER}    ${RUN}
    Time Should Be    0x5000

CLEAR Works At Any Time
    [Tags]    Q3
    Start Timer    10000
    Run For        0.0025
    Write Powman    ${TIMER}    ${RUN} | ${CLEAR_TIME}
    Powman Should Be    ${TIMER}    0x10002
    Time Should Be    0
    Powman Should Be    ${SET_TIME_15}    10000
    Run For        0.0055
    Time Should Be    6
    Write Powman    ${TIMER}    0
    Write Powman    ${TIMER}    ${CLEAR_TIME}
    Time Should Be    0
    # The load of a start wins
    Write Powman    ${TIMER}    ${RUN} | ${CLEAR_TIME}
    Time Should Be    10000

Divider Is Not Restarted
    [Documentation]    Stopped 0.3 ms after a tick and started 0.1 ms later: the next tick comes after 0.6 ms
    [Tags]    Q2
    Start Timer    1000
    Run For        0.0103
    Write Powman    ${TIMER}    0
    Run For        0.0001
    Write Powman    ${TIMER}    ${RUN}
    Run For        0.00055
    Time Should Be    1000
    Run For        0.0001
    Time Should Be    1001

Source Can Be Changed
    [Tags]    Q2
    Start Timer    1000
    Write Powman    ${TIMER}    ${RUN} | ${USE_LPOSC}
    Powman Should Be    ${TIMER}    0x20002
    Write Powman    ${TIMER}    0
    Write Powman    ${TIMER}    ${USE_XOSC}
    Powman Should Be    ${TIMER}    0x10000
    Write Powman    ${TIMER}    ${USE_LPOSC}    ${SET}
    Powman Should Be    ${TIMER}    0x20000
    Write Powman    ${TIMER}    ${RUN}    ${SET}
    Powman Should Be    ${TIMER}    0x20002

Changes Of The Source Keep The Time
    [Tags]    DS
    Start Timer    0
    FOR    ${i}    IN RANGE    10
        Run For        0.0105
        Write Powman    ${TIMER}    ${RUN} | ${USE_LPOSC}
        Run For        0.0105
        Write Powman    ${TIMER}    ${RUN} | ${USE_XOSC}
    END
    Run For        0.0005
    Time Should Be    210

XOSC Divider
    [Tags]    Q2
    Write Powman    ${XOSC_INT}    6000
    Start Timer    0
    Run For        0.05025
    Time Should Be    100
    # Works at once while the timer runs
    Write Powman    ${XOSC_INT}    12000
    Run For        0.05
    Time Should Be    150
    # 12.5 cycles of 12 MHz
    Write Powman    ${XOSC_INT}    12
    Write Powman    ${XOSC_FRAC}    0x8000
    Write Powman    ${TIMER}    ${RUN} | ${CLEAR_TIME}
    Run For        0.01
    ${time}=       Read Powman    ${READ_LOWER}
    Should Be True    9599 <= ${time} <= 9601    ${time}

XOSC Comes Through The Reference Clock
    [Tags]    Q2
    Start Timer    0
    # clk_ref / 2
    Execute Command    sysbus WriteDoubleWord 0x40010034 0x20000
    Run For        0.101
    Time Should Be    50

External Tick
    [Tags]    Q2    DS
    Start Timer    1000    ${USE_1KHZ}
    Powman Should Be    ${TIMER}    0x40002
    Run For        0.01
    Time Should Be    1000
    Execute Command    sysbus.powman ExternalTickFrequency 2000
    Run For        0.01025
    Time Should Be    1020

External Clock Instead Of LPOSC
    [Tags]    DS
    Write Powman    ${EXT_TIME_REF}    0x10
    Start Timer    0    ${USE_LPOSC}
    Run For        0.01
    Time Should Be    0
    Execute Command    sysbus.powman ExternalTickFrequency 65536
    Run For        0.01025
    Time Should Be    20

Synchronisation To 1 Hz Is Only A Flag
    [Tags]    Q2
    Start Timer    900    ${USE_XOSC}    ${USE_1HZ}
    Powman Should Be    ${TIMER}    0x92002
    Run For        0.3005
    Time Should Be    1200

Lower Word Rolls Over
    [Tags]    Q6
    Start Timer    0xfffffffe
    Powman Should Be    ${READ_UPPER}    0
    Run For        0.0055
    Powman Should Be    ${READ_LOWER}    3
    Powman Should Be    ${READ_UPPER}    1
    Write Powman    ${TIMER}    0
    Start Timer    0xfffffffffffffffe
    Run For        0.005
    Powman Should Be    ${READ_UPPER}    0
    Powman Should Be    ${READ_LOWER}    3

AON Alarm Sets The Flag
    [Tags]    R3    Q4
    Write Time     ${ALARM_TIME_63}    1010
    Start Timer    1000    ${USE_XOSC}    ${ALARM_ENAB}
    Run For        0.0099
    Powman Should Be    ${TIMER}    0x10012
    Powman Should Be    ${INTR}     0
    Run For        0.0002
    Powman Should Be    ${TIMER}    0x10052
    Powman Should Be    ${INTR}     2
    Powman Should Be    ${INTS}     0
    Irq Should Be    False

AON Alarm Interrupt Reaches Both Cores
    [Tags]    R4    Q4
    Write Powman Without Password    ${INTE}    2
    Write Time     ${ALARM_TIME_63}    0x100000005
    Start Timer    0x100000000    ${USE_LPOSC}    ${ALARM_ENAB}
    Run For        0.004
    Irq Should Be    False
    Pending Should Be    0    0
    # No access to POWMAN, the event itself raises the interrupt
    Run For        0.002
    Irq Should Be    True
    Pending Should Be    0    1
    Pending Should Be    1    1
    Powman Should Be    ${INTS}    2

Alarm Can Not Be Cleared While It Matches
    [Tags]    Q4
    Write Powman Without Password    ${INTE}    2
    Write Time     ${ALARM_TIME_63}    500
    Start Timer    1000    ${USE_XOSC}    ${ALARM_ENAB}
    Irq Should Be    True
    # INTR is read only, a 0 in ALARM changes nothing
    Write Powman Without Password    ${INTR}    2
    Powman Should Be    ${INTR}     2
    Write Powman    ${TIMER}    ${RUN} | ${ALARM_ENAB}
    Powman Should Be    ${TIMER}    0x10052
    Write Powman    ${TIMER}    ${RUN} | ${ALARM_ENAB} | ${ALARM}
    Powman Should Be    ${TIMER}    0x10052
    Write Powman    ${TIMER}    ${RUN}
    Powman Should Be    ${TIMER}    0x10042
    Irq Should Be    True
    Write Powman    ${TIMER}    ${RUN} | ${ALARM}
    Powman Should Be    ${TIMER}    0x10002
    Powman Should Be    ${INTR}     0
    Irq Should Be    False

Aliases Of The Alarm Flag
    [Tags]    Q4
    FOR    ${alias}    ${expected}    IN    ${XOR}    0x10002    ${CLEAR}    0x10002    ${SET}    0x10042
        Write Time     ${ALARM_TIME_63}    0
        Start Timer    1000    ${USE_XOSC}    ${ALARM_ENAB}
        Write Powman    ${TIMER}    ${ALARM_ENAB}    ${CLEAR}
        Powman Should Be    ${TIMER}    0x10042
        Write Powman    ${TIMER}    ${ALARM}    ${alias}
        Powman Should Be    ${TIMER}    ${expected}
    END

Alarm Of A Stopped Timer
    [Tags]    Q4
    Start Timer    1000
    Write Powman    ${TIMER}    0
    Write Time     ${ALARM_TIME_63}    1001
    Write Powman    ${TIMER}    ${ALARM_ENAB}
    Run For        0.005
    Powman Should Be    ${TIMER}    0x10010
    Write Powman    ${ALARM_TIME_15}    1000
    Powman Should Be    ${TIMER}    0x10050

Alarm Moves While It Is Enabled
    [Tags]    Q4
    Write Time     ${ALARM_TIME_63}    2000
    Start Timer    1000    ${USE_XOSC}    ${ALARM_ENAB}
    Write Powman    ${ALARM_TIME_15}    1005
    Run For        0.0045
    Powman Should Be    ${INTR}    0
    Run For        0.001
    Powman Should Be    ${INTR}    2

Alarm Follows A Change Of The Clock
    [Tags]    DS
    Write Powman Without Password    ${INTE}    2
    Write Time     ${ALARM_TIME_63}    100
    Start Timer    0    ${USE_XOSC}    ${ALARM_ENAB}
    Run For        0.05
    # clk_ref / 2, the other half takes 100 ms
    Execute Command    sysbus WriteDoubleWord 0x40010034 0x20000
    Run For        0.0995
    Irq Should Be    False
    Run For        0.001
    Irq Should Be    True

Forced Interrupt
    [Tags]    Q4
    Write Powman Without Password    ${INTF}    2
    Powman Should Be    ${INTR}    0
    Powman Should Be    ${INTS}    2
    Irq Should Be    True
    Write Powman Without Password    ${INTF}    0
    Irq Should Be    False

Writes Need The Password
    [Tags]    Q5
    Write Powman    ${SET_TIME_15}    1000
    Write Powman Without Password    ${SET_TIME_15}    0x1234
    Powman Should Be    ${SET_TIME_15}    1000
    Powman Should Be    ${BADPASSWD}    1
    Write Powman Without Password    ${TIMER}    ${RUN}
    Powman Should Be    ${TIMER}    0

Watchdog Reboot Keeps The Timer
    [Documentation]    Without a level, RESET_PSM and RESET_SWCORE
    [Tags]    Q7
    FOR    ${level}    IN    0    0x1000    0x100
        Write Powman    ${TIMER}    0
        Write Powman Without Password    ${INTE}    2
        Write Time     ${ALARM_TIME_63}    0x12340018
        Start Timer    0x12340000    ${USE_LPOSC}    ${ALARM_ENAB}
        Run For        0.010
        Reboot By Watchdog    ${level}
        Powman Should Be    ${TIMER}    0x20012
        Powman Should Be    ${INTE}    2
        Irq Should Be    False
        Run For        0.0095
        # The divider is not restarted, so the first tick comes at any time
        ${lower}=      Read Powman    ${READ_LOWER}
        Should Be True    0x12340013 <= ${lower} <= 0x12340014    ${lower}
        Irq Should Be    False
        Run For        0.005
        Irq Should Be    True
        Pending Should Be    0    1
        # An active interrupt reaches the NVIC again after the reset
        Reboot By Watchdog    ${level}
        Irq Should Be    True
        Pending Should Be    0    1
        Write Powman    ${TIMER}    ${ALARM}
    END

Resets Of POWMAN Stop The Timer
    [Tags]    Q7    D3
    FOR    ${level}    IN    0x10    0x1    machine
        Write Powman Without Password    ${INTE}    2
        Write Time     ${ALARM_TIME_63}    0
        Start Timer    0x12340000    ${USE_LPOSC}    ${ALARM_ENAB}
        Irq Should Be    True
        IF    "${level}" == "machine"
            Execute Command    machine Reset
        ELSE
            Reboot By Watchdog    ${level}
        END
        Irq Should Be    False
        Powman Should Be    ${TIMER}    0
        Powman Should Be    ${INTE}     0
        Run For        0.01
        Time Should Be    0
    END

Snapshot Keeps The Timer
    [Tags]    DS
    ${path}=       Set Variable    ${TEMPDIR}/powman_${SUITE NAME.replace(" ", "_")}.save
    Write Powman Without Password    ${INTE}    2
    Write Time     ${ALARM_TIME_63}    1020
    Start Timer    1000    ${USE_XOSC}    ${ALARM_ENAB}
    Run For        0.0105
    Execute Command    Save @${path}
    Execute Command    Clear
    Execute Command    Load @${path}
    Execute Command    mach set 0
    Time Should Be    1010
    Run For        0.009
    Irq Should Be    False
    Run For        0.001
    Irq Should Be    True
    Time Should Be    1020
    [Teardown]     Run Keywords    Remove File    ${path}    AND    Execute Command    Clear
