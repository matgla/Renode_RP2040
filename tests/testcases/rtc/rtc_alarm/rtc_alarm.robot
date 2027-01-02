*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    300 seconds

*** Test Cases ***
Run successfully 'rtc_alarm' example
    Execute Command             include @${CURDIR}/rtc_alarm.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       RTC Alarm!    timeout=5
    Wait For Line On Uart       Alarm Fired At Wednesday 13 January 11:20:05 2020    timeout=5.1
