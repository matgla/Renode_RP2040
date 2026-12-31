*** Settings ***

Resource        ${CURDIR}/../../../../common.resource

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    120 seconds

*** Test Cases ***
Run successfully 'dma_control_blocks' example on RP2350
    [Documentation]             One channel sends the text to UART, the other one writes its registers for every part of it
    Execute Command             include @${CURDIR}/control_blocks.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       DMA control block example:              timeout=1
    Wait For Line On Uart       Transferring one word at a time.        timeout=1
    Wait For Line On Uart       DMA finished.                           timeout=1
