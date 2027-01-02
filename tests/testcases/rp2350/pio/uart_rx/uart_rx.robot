*** Settings ***
Suite Setup                   Setup
Suite Teardown                Teardown
Test Teardown                 Test Teardown
Test Timeout                  90 seconds

*** Test Cases ***
Run successfully 'uart_rx' example
    Execute Command             include @${CURDIR}/uart_rx.resc
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       Starting PIO UART RX example    timeout=2
    # UART1 sends it on GPIO4, the PIO receives it on GPIO3
    Wait For Line On Uart       Hello, world from PIO! (Plus 2 UARTs and 2 cores, for complex reasons)    timeout=2
