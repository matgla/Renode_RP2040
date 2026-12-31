*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    160 seconds

*** Test Cases ***
Run successfully 'hello_serial' example on RP2350
    Execute Command             include @${CURDIR}/hello_serial.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello, world!    timeout=4
    Wait For Line On Uart       Hello, world!    timeout=4
    Wait For Line On Uart       Hello, world!    timeout=4

Run 'hello_serial' example on RP2350 without the bootrom
    Execute Command             $boot_from_flash=true
    Execute Command             include @${CURDIR}/hello_serial.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello, world!    timeout=4
