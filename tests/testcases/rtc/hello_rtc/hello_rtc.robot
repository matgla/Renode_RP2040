*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    300 seconds

*** Test Cases ***
Run successfully 'hello_rtc' example
    Execute Command             include @${CURDIR}/hello_rtc.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello RTC!    timeout=5
    # The example returns to the start of the line, it never ends it
    Wait For Prompt On Uart     Friday 5 June 15:45:00 2020    timeout=1
    Wait For Prompt On Uart     Friday 5 June 15:45:01 2020    timeout=1.1
    Wait For Prompt On Uart     Friday 5 June 15:45:02 2020    timeout=1.1
