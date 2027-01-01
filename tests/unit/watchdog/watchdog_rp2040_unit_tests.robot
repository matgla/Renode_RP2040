*** Settings ***
Resource        watchdog_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Watchdog
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            watchdog_rp2040_unit_tests.resc
${WATCHDOG_BASE}    0x40058000
${WATCHDOG}         watchdog
${PSM_BASE}         0x40010000
${XOSC_BASE}        0x40024000
${CLOCKS_BASE}      0x40008000
${REF_CTRL}         0x30
${PSM_WDSEL_OF_SDK}  0x0001fff3

*** Keywords ***
Configure Watchdog Tick
    # clk_ref from the 12 MHz crystal, TICK ENABLE and CYCLES = 12: 1 MHz.
    Write Register    ${XOSC_BASE}    0x00    0xfabaa0
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${WATCHDOG_BASE}    ${TICK}    0x20c

*** Test Cases ***
Reset Ctrl Pause Bits
    [Tags]    W1
    Watchdog Should Be    ${CTRL}    0x07000000

Load Is Write Only
    [Tags]    W5    Q1
    Write Watchdog    ${LOAD}    0x1234
    Watchdog Should Be    ${LOAD}    0
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    0x1234

Load While Disabled Is Visible In Time
    [Tags]    Q3
    Write Watchdog    ${LOAD}    0x654321
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    0x654321

Load Set Xor And Clear Aliases
    [Tags]    W5    Q1
    Write Watchdog    ${LOAD}    0x123456
    Write Watchdog Alias    ${SET}    ${LOAD}    0x000f000
    Watchdog Should Be    ${LOAD}    0
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    0x000f000
    Reset Watchdog
    Write Watchdog    ${LOAD}    0x123456
    Write Watchdog Alias    ${XOR}    ${LOAD}    0x000f000
    Watchdog Should Be    ${LOAD}    0
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    0x000f000
    Reset Watchdog
    Write Watchdog    ${LOAD}    0x123456
    Write Watchdog Alias    ${CLEAR}    ${LOAD}    0x000f000
    Watchdog Should Be    ${LOAD}    0
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    0

Enable Without Load Reboots On Next Tick
    [Tags]    Q2
    # RP2040 was not measured; this is the documented default.
    Write Register    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Write Watchdog    ${CTRL}    ${ENABLE}
    Run For    0.001
    Watchdog Should Be    ${REASON}    1

Trigger Without Selection Sets Reason Without Reset
    [Tags]    W4    Q4
    Write Register    ${PSM_BASE}    0x08    0
    Write Watchdog    ${LOAD}    1000
    Write Watchdog    ${CTRL}    ${TRIGGER}
    Run For    0.001
    Watchdog Should Be    ${REASON}    2
    Watchdog Should Be    ${CTRL}    0

Timeout Without Selection Sets Reason Without Reset
    [Tags]    W4    Q4
    Write Register    ${PSM_BASE}    0x08    0
    Write Watchdog    ${LOAD}    1000
    Write Watchdog    ${CTRL}    ${ENABLE}
    Run For    0.002
    Watchdog Should Be    ${REASON}    1
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    0
    Watchdog Bits Should Be    ${CTRL}    ${ENABLE}    ${ENABLE}

Debug Pause Control Runs
    [Tags]    Q5
    Set Debug State    0    True    False
    Set Debug State    1    True    False
    Write Watchdog    ${LOAD}    0x00ffff00
    Write Watchdog    ${CTRL}    ${ENABLE}
    ${before}=    Watchdog Time
    Run For    0.001
    ${after}=    Watchdog Time
    Should Not Be Equal As Integers    ${before}    ${after}

Debug Pause Core 0 Stops Time
    [Tags]    Q5
    Set Debug State    0    True    True
    Set Debug State    1    True    False
    Write Watchdog    ${LOAD}    0x00ffff00
    Write Watchdog    ${CTRL}    0x42000000
    ${before}=    Watchdog Time
    Run For    0.001
    ${after}=    Watchdog Time
    Should Be Equal As Integers    ${before}    ${after}

Debug Pause Core 1 Stops Time
    [Tags]    Q5
    Set Debug State    0    True    False
    Set Debug State    1    True    True
    Write Watchdog    ${LOAD}    0x00ffff00
    Write Watchdog    ${CTRL}    0x44000000
    ${before}=    Watchdog Time
    Run For    0.001
    ${after}=    Watchdog Time
    Should Be Equal As Integers    ${before}    ${after}

Debugger Disconnect Resumes And Reboots
    [Tags]    W2    Q5
    Write Register    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Set Debug State    0    True    True
    Set Debug State    1    True    False
    Write Watchdog    ${LOAD}    10
    Write Watchdog    ${CTRL}    0x42000000
    ${before}=    Watchdog Time
    Run For    0.001
    ${during}=    Watchdog Time
    Should Be Equal As Integers    ${before}    ${during}
    Watchdog Should Be    ${REASON}    0
    Set Debug State    0    False    False
    Run For    0.01
    Watchdog Should Be    ${REASON}    1
