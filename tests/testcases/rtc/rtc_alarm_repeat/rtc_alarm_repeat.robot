*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    300 seconds

*** Test Cases ***
Run successfully 'rtc_alarm_repeat' example
    Execute Command             include @${CURDIR}/rtc_alarm_repeat.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       RTC Alarm Repeat!    timeout=5
    # The alarm is set after 11:20:00 has started, so the first one comes a minute later
    Wait For Line On Uart       Alarm Fired At Wednesday 13 January 11:21:00 2020    timeout=60.1
    # Once a minute, not for the whole second
    Wait For Line On Uart       Alarm Fired At Wednesday 13 January 11:22:00 2020    timeout=60.1    matchNextLine=true
