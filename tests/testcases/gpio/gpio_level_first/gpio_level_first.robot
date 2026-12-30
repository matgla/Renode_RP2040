*** Settings ***

Suite Setup     Setup
Suite Teardown  Teardown
Test Teardown   Test Teardown
Test Timeout    90 seconds

*** Test Cases ***
Run successfully 'gpio_level_first' example
    Execute Command             include @${CURDIR}/gpio_level_first.resc

    Create Terminal Tester      sysbus.uart0

    Wait For Line On Uart       Hello, gpio_level_first!    timeout=4
    Wait For Line On Uart       gpio_level_first level written before dir: PASS    timeout=4
    Wait For Line On Uart       gpio_level_first zero written while input: PASS    timeout=4
    Wait For Line On Uart       gpio_level_first one written while input: PASS    timeout=4
    Wait For Line On Uart       gpio_level_first done    timeout=4
