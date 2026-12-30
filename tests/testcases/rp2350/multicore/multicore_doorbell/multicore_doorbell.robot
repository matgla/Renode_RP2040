*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    90 seconds

*** Test Cases ***
Run successfully 'multicore_doorbell' example on RP2350
    Execute Command             include @${CURDIR}/multicore_doorbell.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       core1 is exiting    timeout=4
    Wait For Line On Uart       Final doorbell irq count \\d+/1000 \\(\\d+%\\)    timeout=1    treatAsRegex=true
