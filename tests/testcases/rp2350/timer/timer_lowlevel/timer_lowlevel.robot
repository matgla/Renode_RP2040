*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    300 seconds

*** Test Cases ***
Run successfully 'timer_lowlevel' example on RP2350
    Execute Command             include @${CURDIR}/timer_lowlevel.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Timer lowlevel!    timeout=5
    # The latched time (TIMELR, TIMEHR) after each alarm, which is set in 200 ms
    ${previous}=    Time After Alarm
    FOR    ${_}    IN RANGE    3
        ${time}=    Time After Alarm
        Should Be True    200000 <= ${time} - ${previous} < 201000
        ${previous}=    Set Variable    ${time}
    END

*** Keywords ***
Time After Alarm
    Wait For Line On Uart       Alarm IRQ fired  timeout=5
    ${line}=    Wait For Line On Uart       Time: (\\d+) us    timeout=5    treatAsRegex=true
    RETURN    ${line.Groups[0]}
