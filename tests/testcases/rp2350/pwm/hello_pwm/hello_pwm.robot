*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    270 seconds

*** Test Cases ***
Run successfully 'hello_pwm' example on RP2350
    # GPIO0 is PWM0 A, high for 1 cycle in 4; GPIO1 is PWM0 B, high for 3 in 4.
    # The PWM starts after about 5 ms on RP2040. 75000 edges are 1 ms of a 150 MHz clock
    Execute Command             include @${CURDIR}/hello_pwm.resc
    Execute Command             emulation RunFor "0.01"
    Execute Command             record_pwm_drives
    Execute Command             emulation RunFor "0.001"
    Execute Command             stop_pwm_drives

    ${edges0}=    Execute Command    pwm_pin_edge_count 0
    Should Be True    abs(${edges0.strip()} - 75000) < 100    GPIO0 edges: ${edges0}
    ${periods0}=    Execute Command    pwm_pin_periods 0
    Should Be Equal    ${periods0.strip()}    4    GPIO0 periods: ${periods0}
    ${duty0}=    Execute Command    pwm_pin_duty 0
    Should Be True    abs(float(${duty0.strip()}) - 0.25) < 0.01    GPIO0 duty: ${duty0}

    ${edges1}=    Execute Command    pwm_pin_edge_count 1
    Should Be True    abs(${edges1.strip()} - 75000) < 100    GPIO1 edges: ${edges1}
    ${periods1}=    Execute Command    pwm_pin_periods 1
    Should Be Equal    ${periods1.strip()}    4    GPIO1 periods: ${periods1}
    ${duty1}=    Execute Command    pwm_pin_duty 1
    Should Be True    abs(float(${duty1.strip()}) - 0.75) < 0.01    GPIO1 duty: ${duty1}
