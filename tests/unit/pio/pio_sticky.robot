*** Comments ***
OUT_STICKY of EXECCTRL. The expected values were measured on RP2350 with tests/hardware/pio_sticky_questions, RP2040 is assumed to be
the same. MOV to the directions of pins exists only on RP2350.

*** Settings ***
Resource        ../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Execute Command  Clear
Test Timeout    60 seconds
Test Template   Should Be Measured On Both Chips

*** Keywords ***
Should Be Measured On Both Chips
    [Arguments]                 ${command}  ${expected}  ${expected_rp2040}=${expected}
    Result Should Be            pio_rp2350.resc  ${command}  ${expected}
    Execute Command             Clear
    Result Should Be            managed_pio_unit_tests.resc  ${command}  ${expected_rp2040}

Result Should Be
    [Arguments]                 ${setup}  ${command}  ${expected}
    Execute Command             include @${CURDIR}/${setup}
    Execute Command             include @${CURDIR}/pio_sticky.py
    ${result}=                  Execute Command  ${command}
    Should Be Equal             ${result.strip()}  ${expected}  ${setup}

*** Test Cases ***
Write Is Held In Every State Of The State Machine
    [Documentation]             Stopped, running, stalled, divider 1000, without OUT_STICKY
    sticky_states  5 5 5 5 a

OUT SET And MOV Are Held But Not Side-Set
    [Documentation]             Levels, then directions
    sticky_instructions  5 5 5 a 5 5 5 a  5 5 5 a 5 a 5 a

Only The Last Write Is Held
    [Documentation]             One for levels and directions together
    sticky_last_write  a 3 5 c 30 3 5

Write That Is Not Enabled Ends It
    [Documentation]             INLINE_OUT_EN
    sticky_inline  5 5 9 5 9 5 9  5 5 9 5 9 a 9

Registers Change What Is Held
    sticky_registers  a a a 505 500 a 5 5

Highest State Machine Wins
    sticky_priority  a a a

Write Of Another State Machine Lasts One Cycle
    [Documentation]             Bit n: the value n was seen
    sticky_cycles  400 420 2 3 2 3
