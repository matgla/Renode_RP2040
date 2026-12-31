*** Settings ***
Resource        ../../../../common.resource
Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    120 seconds

*** Test Cases ***
Run successfully 'spi_flash' example
    Execute Command             include @${CURDIR}/spi_flash.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       SPI flash example    timeout=10
    Wait For Line On Uart       After erase:    timeout=30
    ${line}=    Wait For Next Line On Uart    timeout=10
    Should Contain    ${line['Line']}    ff ff ff ff
    Wait For Line On Uart       After program:    timeout=30
    ${line}=    Wait For Next Line On Uart    timeout=10
    Should Contain    ${line['Line']}    00 01 02 03
    Wait For Line On Uart       Erase again:    timeout=30
    ${line}=    Wait For Next Line On Uart    timeout=10
    Should Contain    ${line['Line']}    ff ff ff ff
