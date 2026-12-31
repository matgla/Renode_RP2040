*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    100 seconds

*** Test Cases ***
Run successfully 'hello_resus' example on RP2350
    Execute Command             include @${CURDIR}/hello_resus.resc


    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart           Hello resus           timeout=1
    Wait For Line On Uart           Resus event fired     timeout=1
 
