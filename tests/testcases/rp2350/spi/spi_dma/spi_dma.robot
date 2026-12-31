*** Settings ***
Resource        ../../../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    120 seconds

*** Test Cases ***
Run successfully 'spi_dma' example
    Execute Command             include @${CURDIR}/spi_dma.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       SPI DMA example    timeout=10
    Wait For Line On Uart       All good    timeout=60
