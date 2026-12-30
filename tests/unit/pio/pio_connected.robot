*** Comments ***
Two PIO blocks may read the pins of each other. Every change has to be visible in the right cycle, also when many cycles are
simulated at once.

*** Settings ***
Resource        pio.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Create Machine
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Keywords ***
Create Machine
    Create PIO Machine
    Execute Command             include @${CURDIR}/pio_connected.py
    Execute Command             emulation SetGlobalAdvanceImmediately true

*** Test Cases ***
Connected Blocks Work The Same With A Long Quantum
    ${result}=                  Execute Command  compare_connected_pio 1 100
    Should Contain              ${result}  100 programs
    Should Contain              ${result}  ${SPACE}0 different

Comparison Detects Blocks Executed One After Another
    ${result}=                  Execute Command  compare_connected_pio 1 20 0
    Should Contain              ${result}  20 programs
    Should Not Contain          ${result}  ${SPACE}0 different

Pin Changes Are The Same As Stored
    [Documentation]             The stored programs gave the same changes in the C# model and in the removed native library piosim, that had
    ...                         a separate implementation. After a deliberate change of the timing: write_pio_traces "file" 300
    ${result}=                  Execute Command  check_pio_traces "${CURDIR}/pio_connected_traces.txt"
    Should Contain              ${result}  300 programs, 0 different
