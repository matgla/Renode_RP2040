*** Settings ***
Resource        watchdog_common.resource
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Prepare Watchdog
Test Teardown   Execute Command    Clear
Test Timeout    120 seconds

*** Variables ***
${SETUP}            watchdog_rp2350_unit_tests.resc
${WATCHDOG_BASE}    0x400d8000
${WATCHDOG}         watchdog
${PSM_BASE}         0x40018000
${XOSC_BASE}        0x40048000
${CLOCKS_BASE}      0x40010000
${REF_CTRL}         0x30
${COUNTS_PER_MS}    1000
${TICKS_BASE}       0x40108000
${PSM_WDSEL_OF_SDK}  0x01fffff3

*** Keywords ***
Configure Watchdog Tick
    # clk_ref from the 12 MHz crystal, TICKS.WATCHDOG ENABLE and CYCLES = 12.
    Write Register    ${XOSC_BASE}    0x00    0xfabaa0
    Write Register    ${CLOCKS_BASE}    ${REF_CTRL}    2
    Write Register    ${TICKS_BASE}    0x30    1
    Write Register    ${TICKS_BASE}    0x34    12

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

Load Xor Alias
    [Tags]    W5    Q1
    Write Watchdog    ${LOAD}    0x123456
    Write Watchdog Alias    ${XOR}    ${LOAD}    0x000f000
    Watchdog Should Be    ${LOAD}    0
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    0x000f000

Load Set And Clear Alias Fault
    [Tags]    W5    Q1
    Write Watchdog    ${LOAD}    0x123456
    Load Alias Should Fault    ${SET}
    Watchdog Should Be    ${LOAD}    0
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    0x123456
    Reset Watchdog
    Write Watchdog    ${LOAD}    0x123456
    Load Alias Should Fault    ${CLEAR}
    Watchdog Should Be    ${LOAD}    0
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    0x123456

Enable Without Load Does Not Reboot
    [Tags]    Q2
    Write Register    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Write Watchdog    ${CTRL}    ${ENABLE}
    Run For    0.001
    Watchdog Should Be    ${REASON}    0
    Watchdog Should Be    ${CTRL}    ${ENABLE}

Trigger Without Tick Halts Cores
    [Tags]    W3
    Write Register    ${TICKS_BASE}    0x30    0
    Write Register    ${TICKS_BASE}    0x34    0
    Write Register    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Write Register    0x20010000    0x0    0xe7fee7fe
    Execute Command    cpu0 PC 0x20010000
    Execute Command    cpu1 PC 0x20010000
    Execute Command    cpu0 IsHalted false
    Execute Command    cpu1 IsHalted false
    Write Watchdog    ${CTRL}    ${TRIGGER}
    Core Is Halted    0    True
    Core Is Halted    1    True
    Watchdog Should Be    ${REASON}    0
    Execute Command    machine Reset
    Core Is Halted    0    False
    Core Is Halted    1    False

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

Counter Stops When A Core Halts Later
    [Tags]    W2    Q5
    # No access to the watchdog between the halt and the check
    Run Cores In A Loop
    Write Watchdog    ${LOAD}    0x00ffff00
    Write Watchdog    ${CTRL}    0x42000000
    Run For    0.002
    ${before}=    Watchdog Time
    Stop Core Like Gdb    0
    Run For    0.005
    ${after}=    Watchdog Time
    ${lost}=    Evaluate    ${before} - ${after}
    Should Be True    0 <= ${lost} <= 4
    Continue Core Like Gdb    0
    Run For    0.005
    ${resumed}=    Watchdog Time
    ${counted}=    Evaluate    (${after} - ${resumed}) / ${COUNTS_PER_MS}
    Should Be True    4.8 <= ${counted} <= 5

Halt Longer Than The Timeout Keeps The Rest
    [Tags]    W2    Q5
    Run Cores In A Loop
    Write Register    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    ${ten_ms}=    Evaluate    10 * ${COUNTS_PER_MS}
    Write Watchdog    ${LOAD}    ${ten_ms}
    Write Watchdog    ${CTRL}    0x42000000
    Run For    0.002
    Stop Core Like Gdb    0
    Run For    0.020
    Watchdog Should Be    ${REASON}    0
    Continue Core Like Gdb    0
    # 8 ms are left
    Run For    0.007
    Watchdog Should Be    ${REASON}    0
    Run For    0.0015
    Watchdog Should Be    ${REASON}    1

Core Stopped By Gdb Stops Time
    [Tags]    W2    Q5
    Run Cores In A Loop
    Write Watchdog    ${LOAD}    0x00ffff00
    Write Watchdog    ${CTRL}    0x42000000
    Run For    0.002
    Stop Core Like Gdb    0
    ${before}=    Watchdog Time
    Run For    0.005
    ${after}=    Watchdog Time
    Should Be Equal As Integers    ${before}    ${after}
    Continue Core Like Gdb    0
    Run For    0.001
    ${resumed}=    Watchdog Time
    Should Be True    ${resumed} < ${after}

Core Without Its Pause Bit Does Not Stop Time
    [Tags]    W2    Q5
    Write Watchdog    ${LOAD}    0x00ffff00
    Write Watchdog    ${CTRL}    0x44000000
    Set Debug State    0    True    True
    ${before}=    Watchdog Time
    Run For    0.001
    ${after}=    Watchdog Time
    Should Be Equal As Integers    ${{ ${before} - ${after} }}    ${COUNTS_PER_MS}

Trigger Reboots While Time Is Paused
    [Tags]    W2    Q5b
    Write Register    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Set Debug State    0    True    True
    Write Watchdog    ${LOAD}    0x00ffff00
    Write Watchdog    ${CTRL}    0x42000000
    Run For    0.001
    Write Watchdog    ${CTRL}    0x82000000
    Run For    0.0001
    Watchdog Should Be    ${REASON}    2

Trigger Right After The Debugger Is Not Lost
    [Tags]    W2    Q5b
    Write Register    ${PSM_BASE}    0x08    ${PSM_WDSEL_OF_SDK}
    Set Debug State    0    True    True
    Write Watchdog    ${LOAD}    0x00ffff00
    Write Watchdog    ${CTRL}    0x42000000
    Watchdog Time
    Run For    0.001
    Set Debug State    0    False    False
    Write Watchdog    ${CTRL}    ${TRIGGER}
    Run For    0.0001
    Watchdog Should Be    ${REASON}    2

Trigger With Enable Without Selection
    [Tags]    W4    Q4b
    Write Register    ${PSM_BASE}    0x08    0
    Write Watchdog    ${LOAD}    0xfffff0
    Write Watchdog    ${CTRL}    0xc0000000
    Run For    0.001
    Watchdog Should Be    ${REASON}    2
    Watchdog Should Be    ${CTRL}    ${ENABLE}
    # LOAD starts the counter again
    Write Watchdog    ${LOAD}    0x00ffff00
    Run For    0.001
    Watchdog Bits Should Be    ${CTRL}    ${TIME_MASK}    ${{ 0xffff00 - ${COUNTS_PER_MS} }}

Trigger Without Tick And Selection Runs On
    [Tags]    W4    Q4c
    Write Register    ${TICKS_BASE}    0x30    0
    Write Register    ${PSM_BASE}    0x08    0
    Execute Command    cpu0 IsHalted false
    Write Watchdog    ${LOAD}    0xfffff0
    Write Watchdog    ${CTRL}    ${TRIGGER}
    Core Is Halted    0    False
    Watchdog Should Be    ${REASON}    2
    Watchdog Should Be    ${CTRL}    0xfffff0
