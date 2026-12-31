*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    60 seconds

*** Test Cases ***
Run successfully 'hello_reset' example on RP2350
    Execute Command             include @${CURDIR}/hello_reset.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello, reset!    timeout=1
