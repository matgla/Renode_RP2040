*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    120 seconds

*** Test Cases ***
Run successfully 'hello_dma' example on RP2350
    Execute Command             include @${CURDIR}/hello_dma.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello, world! (from DMA)    timeout=4
