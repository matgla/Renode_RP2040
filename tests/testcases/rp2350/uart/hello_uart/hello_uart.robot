*** Settings ***
Suite Setup                   Setup
Suite Teardown                Teardown
Test Teardown                 Test Teardown
Test Timeout                  90 seconds

*** Test Cases ***
Run successfully 'hello_uart' example
    Execute Command             include @${CURDIR}/hello_uart.resc
    Create Terminal Tester      sysbus.uart0
    Wait For Line On Uart       Hello, UART!    timeout=2
