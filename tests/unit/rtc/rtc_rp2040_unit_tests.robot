*** Settings ***
Resource        ../../common.resource
Library         OperatingSystem
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Rtc
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

# RTC of RP2040. The rig has no RP2040, so every expected value comes from datasheet 4.8 (DS) or from hardware_rtc of
# the SDK (SDK). ASSUMED marks what both leave open.
# Most tests run clk_rtc at 46875 Hz, as the SDK, and a short second of 46 periods (981 us).

*** Variables ***
${RTC}              0x4005c000
${SET}              0x2000
${CLEAR}            0x3000
${CLKDIV_M1}        0x00
${SETUP_0}          0x04
${SETUP_1}          0x08
${CTRL}             0x0c
${IRQ_SETUP_0}      0x10
${IRQ_SETUP_1}      0x14
${RTC_1}            0x18
${RTC_0}            0x1c
${INTR}             0x20
${INTE}             0x24
${INTF}             0x28
${INTS}             0x2c

${ENABLE}           0x1
${LOAD}             0x10
${NOT_LEAP}         0x100
${MATCH_ENA}        0x10000000
${MATCH_ACTIVE}     0x20000000
${SEC_ENA}          0x10000000
${MIN_ENA}          0x20000000
${HOUR_ENA}         0x40000000
${DOTW_ENA}         0x80000000
${DAY_ENA}          0x1000000
${MONTH_ENA}        0x2000000
${YEAR_ENA}         0x4000000

*** Keywords ***
Prepare Rtc
    Execute Command    include @${CURDIR}/rtc_rp2040_unit_tests.resc
    # XOSC / 256 = 46875 Hz
    Execute Command    sysbus WriteDoubleWord 0x40024000 0xfabaa0
    Execute Command    sysbus WriteDoubleWord 0x40008070 0x10000
    Execute Command    sysbus WriteDoubleWord 0x4000806c 0x860

Read Rtc
    [Arguments]    ${offset}
    ${address}=    Evaluate    hex(${RTC} + ${offset})
    ${value}=      Execute Command    sysbus ReadDoubleWord ${address}
    ${value}=      Convert To Integer    ${value.strip()}
    RETURN         ${value}

Write Rtc
    [Arguments]    ${offset}    ${value}    ${alias}=0
    ${address}=    Evaluate    hex(${RTC} + ${alias} + ${offset})
    ${data}=       Evaluate    hex(${value})
    Execute Command    sysbus WriteDoubleWord ${address} ${data}

Rtc Should Be
    [Arguments]    ${offset}    ${expected}
    ${value}=      Read Rtc    ${offset}
    ${expected}=   Evaluate    int(eval(str($expected)))
    Should Be Equal As Integers    ${value}    ${expected}

Run For
    [Arguments]    ${seconds}
    Execute Command    emulation RunFor "${seconds}"

# Date as year-month-day, time as h:m:s
Date And Time
    [Arguments]    ${date}    ${dotw}    ${time}
    ${date_word}=     Evaluate    (lambda y, m, d: y << 12 | m << 8 | d)(*map(int, "${date}".split("-")))
    ${time_word}=     Evaluate    (lambda h, m, s: ${dotw} << 24 | h << 16 | m << 8 | s)(*map(int, "${time}".split(":")))
    RETURN         ${date_word}    ${time_word}

# As rtc_set_datetime of the SDK. Ends when the RTC runs, 2 periods of clk_rtc later
Start Rtc
    [Arguments]    ${date}    ${dotw}    ${time}    ${divider}=45    ${flags}=0
    ${date_word}    ${time_word}=    Date And Time    ${date}    ${dotw}    ${time}
    Write Rtc      ${CLKDIV_M1}    ${divider}
    Write Rtc      ${SETUP_0}    ${date_word}
    Write Rtc      ${SETUP_1}    ${time_word}
    Write Rtc      ${CTRL}    ${LOAD} | ${flags}
    Write Rtc      ${CTRL}    ${ENABLE} | ${flags}
    Run For        0.00005

Time Should Be
    [Arguments]    ${date}    ${dotw}    ${time}
    ${date_word}    ${time_word}=    Date And Time    ${date}    ${dotw}    ${time}
    Rtc Should Be    ${RTC_0}    ${time_word}
    Rtc Should Be    ${RTC_1}    ${date_word}

Set Alarm
    [Arguments]    ${date_word}    ${time_word}
    Write Rtc      ${IRQ_SETUP_0}    ${date_word}
    Write Rtc      ${IRQ_SETUP_1}    ${time_word}
    Write Rtc      ${INTE}    1
    Write Rtc      ${IRQ_SETUP_0}    ${MATCH_ENA}    ${SET}
    Run For        0.00005

# As the interrupt handler of the SDK for an alarm that repeats
Restart Alarm
    Write Rtc      ${IRQ_SETUP_0}    ${MATCH_ENA}    ${CLEAR}
    Run For        0.00005
    Rtc Should Be    ${INTR}    0
    Write Rtc      ${IRQ_SETUP_0}    ${MATCH_ENA}    ${SET}
    Run For        0.00005

Irq Should Be
    [Arguments]    ${expected}
    ${state}=      Execute Command    sysbus.rtc IRQ IsSet
    Should Be Equal As Strings    ${state.strip()}    ${expected}

Pending Should Be
    [Arguments]    ${core}    ${expected}
    ${pending}=    Execute Command    sysbus ReadDoubleWord 0xe000e200 sysbus.cpu${core}
    ${bit}=        Evaluate    (int("${pending.strip()}", 0) >> 25) & 1
    Should Be Equal As Integers    ${bit}    ${expected}    core ${core}

*** Test Cases ***
Clock Of The RTC
    [Documentation]    The SDK sets the same clock up before main
    [Tags]    R6    SDK
    ${frequency}=    Execute Command    sysbus.clocks RtcClockFrequency
    Should Be Equal As Integers    ${frequency.strip()}    46875

Registers After Reset
    [Tags]    DS
    FOR    ${offset}    IN RANGE    0    0x30    4
        Rtc Should Be    ${offset}    0
    END
    Run For        0.01
    Time Should Be    0-0-0    0    0:0:0

Registers Keep Only Their Bits
    [Tags]    DS
    FOR    ${offset}    ${mask}    IN
    ...    ${CLKDIV_M1}    0xffff    ${SETUP_0}    0xffff1f    ${SETUP_1}    0x71f3f3f
    ...    ${IRQ_SETUP_1}    0xf71f3f3f    ${INTE}    1    ${INTF}    1
        Write Rtc    ${offset}    0xffffffff
        Rtc Should Be    ${offset}    ${mask}
    END
    Write Rtc      ${IRQ_SETUP_0}    0xefffffff
    Rtc Should Be    ${IRQ_SETUP_0}    0x7ffff1f
    # LOAD clears itself
    Write Rtc      ${CTRL}    0xfffffffe
    Rtc Should Be    ${CTRL}    ${NOT_LEAP}

RTC Counts Seconds
    [Tags]    R1    DS
    Start Rtc      2020-6-5    5    15:45:0    divider=46874
    Time Should Be    2020-6-5    5    15:45:0
    Run For        0.9999
    Time Should Be    2020-6-5    5    15:45:0
    Run For        0.0002
    Time Should Be    2020-6-5    5    15:45:1
    Run For        1
    Time Should Be    2020-6-5    5    15:45:2

RTC Write Waits Two Clock Periods
    [Tags]    R1    DS
    Write Rtc      ${SETUP_1}    7
    Write Rtc      ${CTRL}    ${ENABLE} | ${LOAD}
    # 2 / 46875 Hz = 42.7 us
    Run For        0.00004
    Rtc Should Be    ${CTRL}    ${ENABLE}
    Rtc Should Be    ${RTC_0}    0
    Run For        0.00001
    Rtc Should Be    ${CTRL}    ${ENABLE} | 2
    Rtc Should Be    ${RTC_0}    7
    Write Rtc      ${CTRL}    0
    Rtc Should Be    ${CTRL}    2
    Run For        0.00005
    Rtc Should Be    ${CTRL}    0
    Write Rtc      ${IRQ_SETUP_0}    ${MATCH_ENA}
    Rtc Should Be    ${IRQ_SETUP_0}    ${MATCH_ENA}
    Run For        0.00005
    Rtc Should Be    ${IRQ_SETUP_0}    ${MATCH_ENA} | ${MATCH_ACTIVE}

Slow Clock From A Pin
    [Documentation]    1 Hz as from a GPS: clk_rtc and the divider of the RTC are 1, writes take 2 s
    [Tags]    DS
    Execute Command    emulation SetGlobalQuantum "0.001"
    # GPIO20 is CLOCK GPIN0 with function 8
    Execute Command    sysbus WriteDoubleWord 0x400140a4 8
    Execute Command    sysbus.clocks Gpin0Frequency 1
    Execute Command    sysbus WriteDoubleWord 0x4000806c 0
    Execute Command    sysbus WriteDoubleWord 0x40008070 0x100
    Execute Command    sysbus WriteDoubleWord 0x4000806c 0x880
    Write Rtc      ${CTRL}    ${ENABLE}
    Run For        1.9
    Rtc Should Be    ${CTRL}    ${ENABLE}
    Run For        0.2
    Rtc Should Be    ${CTRL}    ${ENABLE} | 2
    Run For        3
    Rtc Should Be    ${RTC_0}    3

Stopped Clock Stops The RTC
    [Tags]    DS
    Start Rtc      2020-6-5    5    0:0:0
    Run For        0.005
    Time Should Be    2020-6-5    5    0:0:5
    Execute Command    sysbus WriteDoubleWord 0x4000806c 0x060
    Run For        0.01
    Time Should Be    2020-6-5    5    0:0:5
    Write Rtc      ${CTRL}    0
    Run For        0.01
    Rtc Should Be    ${CTRL}    2
    Execute Command    sysbus WriteDoubleWord 0x4000806c 0x860
    Run For        0.00005
    Rtc Should Be    ${CTRL}    0

Load While Running
    [Tags]    DS
    Start Rtc      2020-6-5    5    0:0:0
    Run For        0.0025
    ${date_word}    ${time_word}=    Date And Time    2021-7-8    4    9:10:11
    Write Rtc      ${SETUP_0}    ${date_word}
    Write Rtc      ${SETUP_1}    ${time_word}
    Write Rtc      ${CTRL}    ${LOAD}    ${SET}
    Run For        0.00005
    Time Should Be    2021-7-8    4    9:10:11
    Rtc Should Be    ${CTRL}    ${ENABLE} | 2
    Run For        0.001
    Time Should Be    2021-7-8    4    9:10:12

Read Of RTC_0 Latches RTC_1
    [Tags]    DS
    Start Rtc      2020-12-31    4    23:59:59
    Rtc Should Be    ${RTC_0}    0x4173b3b
    Run For        0.001
    Rtc Should Be    ${RTC_1}    (2020 << 12) | (12 << 8) | 31
    Time Should Be    2021-1-1    5    0:0:0

Calendar
    [Tags]    R1    DS
    [Template]    Next Second Should Be
    2023-4-30     0    2023-5-1     1
    2023-1-31     2    2023-2-1     3
    2023-2-28     2    2023-3-1     3
    2023-6-3      6    2023-6-4     0
    # No calendar: the day of the week is only incremented
    2023-6-3      2    2023-6-4     3
    2023-12-31    0    2024-1-1     1
    4095-12-31    0    0-1-1        1
    2024-2-29     4    2024-3-1     5

Leap Year
    [Tags]    R1    DS
    [Template]    Next Second Should Be
    2024-2-28    3    2024-2-29    4
    # Every 4 years, software has to know that 2100 is no leap year
    2100-2-28    0    2100-2-29    1
    2100-2-28    0    2100-3-1     1    ${NOT_LEAP}

Clock Divider Changed While Running
    [Tags]    DS    ASSUMED
    Start Rtc      2020-6-5    5    0:0:0
    Write Rtc      ${CLKDIV_M1}    91
    Run For        0.001
    Time Should Be    2020-6-5    5    0:0:1
    Run For        0.00155
    Time Should Be    2020-6-5    5    0:0:1
    Run For        0.0005
    Time Should Be    2020-6-5    5    0:0:2

RTC Alarm Interrupt
    [Tags]    R2    DS    SDK
    Start Rtc      2020-1-13    3    11:20:0
    ${date_word}    ${time_word}=    Date And Time    2020-1-13    3    11:20:5
    Set Alarm      ${date_word} | ${YEAR_ENA} | ${MONTH_ENA} | ${DAY_ENA}    ${time_word} | ${DOTW_ENA} | ${HOUR_ENA} | ${MIN_ENA} | ${SEC_ENA}
    Run For        0.0046
    Irq Should Be    False
    Run For        0.0004
    Irq Should Be    True
    Pending Should Be    0    1
    Pending Should Be    1    1
    Rtc Should Be    ${INTR}    1
    Rtc Should Be    ${INTS}    1
    # INTR is read only, MATCH_ENA clears it
    Write Rtc      ${INTR}    1
    Rtc Should Be    ${INTR}    1
    Write Rtc      ${IRQ_SETUP_0}    ${MATCH_ENA}    ${CLEAR}
    Irq Should Be    True
    Run For        0.00005
    Irq Should Be    False

Each Field Of The Alarm
    [Tags]    DS
    [Template]    Alarm Should Match Only
    2020-1-13    3    11:20:6    0              ${SEC_ENA}
    2020-1-13    3    11:20:6    0              ${SEC_ENA} | ${MIN_ENA}
    2020-1-13    3    11:20:6    0              ${SEC_ENA} | ${HOUR_ENA}
    2020-1-13    3    11:20:6    0              ${SEC_ENA} | ${DOTW_ENA}
    2020-1-13    3    11:20:6    ${DAY_ENA}      ${SEC_ENA}
    2020-1-13    3    11:20:6    ${MONTH_ENA}    ${SEC_ENA}
    2020-1-13    3    11:20:6    ${YEAR_ENA}     ${SEC_ENA}

A Different Field Keeps The Alarm Off
    [Tags]    DS
    [Template]    Alarm Should Not Match
    2020-1-13    3    11:21:2    0              ${SEC_ENA} | ${MIN_ENA}
    2020-1-13    3    12:20:2    0              ${SEC_ENA} | ${HOUR_ENA}
    2020-1-13    4    11:20:2    0              ${SEC_ENA} | ${DOTW_ENA}
    2020-1-14    3    11:20:2    ${DAY_ENA}      ${SEC_ENA}
    2020-2-13    3    11:20:2    ${MONTH_ENA}    ${SEC_ENA}
    2021-1-13    3    11:20:2    ${YEAR_ENA}     ${SEC_ENA}

Repeating Alarm
    [Documentation]    Once a minute, over the end of an hour and of a month
    [Tags]    SDK    ASSUMED
    Start Rtc      2020-1-31    5    23:58:30
    # Not in the second in which it is enabled
    Set Alarm      0    ${SEC_ENA} | 30
    Irq Should Be    False
    FOR    ${date}    ${dotw}    ${time}    IN
    ...    2020-1-31    5    23:59:30
    ...    2020-2-1     6    0:0:30
    ...    2020-2-1     6    0:1:30
        # 60 seconds of 46 periods of clk_rtc are 58.88 ms, the first one started 0.1 ms ago
        Run For        0.0585
        Irq Should Be    False
        Run For        0.0004
        Irq Should Be    True
        Time Should Be    ${date}    ${dotw}    ${time}
        # The same second does not match again
        Restart Alarm
        Irq Should Be    False
    END

Repeating Alarm Ends With Its Second
    [Documentation]    "it can keep firing for that second", comment in hardware_rtc
    [Tags]    SDK
    Start Rtc      2020-1-31    5    23:58:30
    Set Alarm      0    ${SEC_ENA} | 31
    Run For        0.0011
    Rtc Should Be    ${INTR}    1
    Run For        0.001
    Rtc Should Be    ${INTR}    0

Forced Interrupt
    [Tags]    DS
    Write Rtc      ${INTF}    1
    Rtc Should Be    ${INTS}    1
    Rtc Should Be    ${INTR}    0
    Irq Should Be    True
    Write Rtc      ${INTF}    0
    Irq Should Be    False

Reset Of The Block
    [Tags]    DS    SDK
    Start Rtc      2020-6-5    5    0:0:0
    # RTC is bit 15 of RESETS
    Execute Command    sysbus WriteDoubleWord 0x4000e000 0x8000
    Execute Command    sysbus WriteDoubleWord 0x4000f000 0x8000
    Rtc Should Be    ${CTRL}    0
    Run For        0.005
    Time Should Be    0-0-0    0    0:0:0
    # DONE waits for clk_rtc, as the SDK expects
    Execute Command    sysbus WriteDoubleWord 0x4000806c 0x060
    Execute Command    sysbus WriteDoubleWord 0x4000e000 0x8000
    Execute Command    sysbus WriteDoubleWord 0x4000f000 0x8000
    ${done}=       Execute Command    sysbus ReadDoubleWord 0x4000c008
    Should Be Equal As Integers    ${{ int($done.strip(), 0) >> 15 & 1 }}    0
    Execute Command    sysbus WriteDoubleWord 0x4000806c 0x860
    ${done}=       Execute Command    sysbus ReadDoubleWord 0x4000c008
    Should Be Equal As Integers    ${{ int($done.strip(), 0) >> 15 & 1 }}    1

Machine Reset Clears The Time
    [Tags]    DS
    Start Rtc      2020-6-5    5    0:0:0
    Execute Command    machine Reset
    Execute Command    sysbus.resets ReleaseAll
    Rtc Should Be    ${CTRL}    0
    Time Should Be    0-0-0    0    0:0:0

Time Can Be Set By A Command
    [Tags]    D5
    Execute Command    sysbus.rtc SetDateTime 2024 2 29 4 12 34 56
    Time Should Be    2024-2-29    4    12:34:56
    ${text}=       Execute Command    sysbus.rtc GetDateTime
    Should Be Equal    ${text.strip()}    2024-02-29 12:34:56
    Run Keyword And Expect Error    *Not a valid date*    Execute Command    sysbus.rtc SetDateTime 2023 2 29 4 12 34 56

Snapshot Keeps The RTC
    [Tags]    DS
    ${path}=       Set Variable    ${TEMPDIR}/rtc_rp2040_unit_tests.save
    Start Rtc      2020-6-5    5    0:0:0
    Set Alarm      0    ${SEC_ENA} | 5
    Run For        0.003
    Execute Command    Save @${path}
    Execute Command    Clear
    Execute Command    Load @${path}
    Execute Command    mach set 0
    Time Should Be    2020-6-5    5    0:0:3
    Irq Should Be    False
    Run For        0.002
    Irq Should Be    True
    Time Should Be    2020-6-5    5    0:0:5
    [Teardown]     Run Keywords    Remove File    ${path}    AND    Execute Command    Clear

*** Keywords ***
Next Second Should Be
    [Arguments]    ${date}    ${dotw}    ${next_date}    ${next_dotw}    ${flags}=0
    Write Rtc      ${CTRL}    0
    Run For        0.00005
    Start Rtc      ${date}    ${dotw}    23:59:59    flags=${flags}
    Time Should Be    ${date}    ${dotw}    23:59:59
    Run For        0.001
    Time Should Be    ${next_date}    ${next_dotw}    0:0:0

Prepare Alarm
    [Arguments]    ${date}    ${dotw}    ${time}    ${enable0}    ${enable1}
    Write Rtc      ${IRQ_SETUP_0}    0
    Write Rtc      ${CTRL}    0
    Run For        0.00005
    Start Rtc      2020-1-13    3    11:20:0
    ${date_word}    ${time_word}=    Date And Time    ${date}    ${dotw}    ${time}
    Set Alarm      ${date_word} | ${enable0}    ${time_word} | ${enable1}

Alarm Should Match Only
    [Arguments]    ${date}    ${dotw}    ${time}    ${enable0}    ${enable1}
    Prepare Alarm    ${date}    ${dotw}    ${time}    ${enable0}    ${enable1}
    Run For        0.0056
    Rtc Should Be    ${INTR}    0
    Run For        0.0004
    Rtc Should Be    ${INTR}    1

Alarm Should Not Match
    [Arguments]    ${date}    ${dotw}    ${time}    ${enable0}    ${enable1}
    Prepare Alarm    ${date}    ${dotw}    ${time}    ${enable0}    ${enable1}
    FOR    ${i}    IN RANGE    3
        Run For        0.001
        Rtc Should Be    ${INTR}    0
    END
