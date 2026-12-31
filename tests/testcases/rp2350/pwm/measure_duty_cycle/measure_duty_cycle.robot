*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    270 seconds

*** Keywords ***
Measured Duty Should Match
    [Arguments]    ${expected}
    ${line}=    Wait For Line On Uart    Output duty cycle    timeout=10
    ${text}=    Set Variable    ${line['Line']}
    ${output}=    Evaluate    float(re.findall(r"[-+]?[0-9]+(?:\\.[0-9]+)?", $text)[0])    re
    ${measured}=    Evaluate    float(re.findall(r"[-+]?[0-9]+(?:\\.[0-9]+)?", $text)[1])    re
    Should Be True    abs(${output} - ${expected}) < 0.05    output duty in line: ${text}
    Should Be True    abs(${measured} - ${expected}) < 2.0    measured duty in line: ${text}

*** Test Cases ***
Run successfully 'measure_duty_cycle' example on RP2350
    # GPIO2 drives GPIO5 through the platform: slice 1 output to slice 2 B input
    Execute Command             include @${CURDIR}/measure_duty_cycle.resc

    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       PWM duty cycle measurement example    timeout=10
    Measured Duty Should Match    0.0
    Measured Duty Should Match    10.0
    Measured Duty Should Match    50.0
    Measured Duty Should Match    90.0
    Measured Duty Should Match    100.0
