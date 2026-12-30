*** Comments ***
After how many cycles an instruction sees a pin that the program has changed itself. The values were measured on RP2040 (Pico H)
by OyasanBa2, those of IN also on RP2350 with tests/hardware/pio_questions.

*** Settings ***
Resource        pio.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Setup      Create Machine
Test Teardown   Test Teardown
Test Timeout    60 seconds
Test Template   Pin Should Be Visible After

*** Keywords ***
Create Machine
    Create PIO Machine
    Execute Command             include @${CURDIR}/pio_input_latency.py

Pin Should Be Visible After
    [Documentation]             The same for a rising and for a falling edge
    [Arguments]                 ${instruction}  ${synchronized}  ${bypassed}  ${divider}=1
    ${cycles}=                  Execute Command  pin_visible_after "${instruction}" 0 ${divider}
    Should Be Equal             ${cycles.strip()}  ${synchronized} ${synchronized}
    ${cycles}=                  Execute Command  pin_visible_after "${instruction}" 1 ${divider}
    Should Be Equal             ${cycles.strip()}  ${bypassed} ${bypassed}

*** Test Cases ***              INSTRUCTION     SYNCHRONIZED    BYPASSED    DIVIDER
IN PINS                         in              4               2
MOV From PINS                   mov             4               2
WAIT PIN                        wait_pin        4               2
JMP PIN                         jmp_pin         3               1
WAIT GPIO                       wait_gpio       3               1
# The delay is counted in cycles of the system clock
IN PINS With Divider 3          in              2               1           3
JMP PIN With Divider 3          jmp_pin         1               1           3
WAIT PIN With Divider 3         wait_pin        2               1           3
WAIT GPIO With Divider 3        wait_gpio       1               1           3
