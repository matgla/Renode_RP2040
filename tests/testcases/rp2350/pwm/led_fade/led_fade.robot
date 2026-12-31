*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    270 seconds

*** Test Cases ***
Run successfully 'led_fade' example on RP2350
    # GPIO25 is the LED. The interrupt handler raises the duty cycle from 0
    # to 100% and back, one step per wrap of a 2.1 ms period
    Execute Command             include @${CURDIR}/led_fade.resc
    Execute Command             record_pwm_drives
    Execute Command             emulation RunFor "0.25"
    ${duty1}=    Execute Command    pwm_pin_duty 25
    Execute Command             clear_pwm_drives
    Execute Command             emulation RunFor "0.25"
    ${duty2}=    Execute Command    pwm_pin_duty 25
    Execute Command             clear_pwm_drives
    Execute Command             emulation RunFor "0.25"
    ${duty3}=    Execute Command    pwm_pin_duty 25
    Execute Command             clear_pwm_drives
    Execute Command             emulation RunFor "0.25"
    ${duty4}=    Execute Command    pwm_pin_duty 25
    Execute Command             stop_pwm_drives

    # clk_sys is 150 MHz here, so the fade peaks in the second window
    Should Be True    float(${duty1.strip()}) < 0.2    first 0.25 s duty: ${duty1}
    Should Be True    float(${duty2.strip()}) > 0.5    second 0.25 s duty: ${duty2}
    Should Be True    float(${duty3.strip()}) < 0.5    third 0.25 s duty: ${duty3}
    Should Be True    float(${duty4.strip()}) < 0.2    fourth 0.25 s duty: ${duty4}
