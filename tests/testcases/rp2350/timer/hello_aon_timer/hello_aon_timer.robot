*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    300 seconds

*** Test Cases ***
Run successfully 'hello_aon_timer' example on RP2350
    Execute Command             include @${CURDIR}/hello_aon_timer.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello AON timer!    timeout=5
    Wait For Line On Uart       Running before start: 0    timeout=1
    Wait For Line On Uart       Running after start: 1    timeout=1
    Wait For Line On Uart       Started: 2024-02-28 23:59:58    timeout=1
    Wait For Line On Uart       After 2.1 s: 2024-02-29 00:00:00    timeout=3
    Wait For Line On Uart       Alarm after 2900 ms    timeout=4
    Wait For Line On Uart       Alarm: 2024-02-29 00:00:03    timeout=1
    Wait For Line On Uart       Running after stop: 0    timeout=3
